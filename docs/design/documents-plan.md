# Documents page: implementation plan

**Goal:** One page for all company documents, with dates, versions, search and expiry warnings.

**Architecture:** New `documents` and `document_versions` tables. Agent papers stay in `agent_documents`. A PostgreSQL view, `document_index`, joins both sources; the list, search, sorting and paging read from it.

**Stack:** .NET 10, EF Core + Npgsql, PostgreSQL 17, React 19, TanStack Query, i18next, xUnit, Vitest.

**Spec:** [documents.md](documents.md) · **Screen:** [documents.html](../../design/mockups/documents.html)

## Constraints

- Employee contracts: `Policies.Hr` only. Everyone else gets 404 everywhere, and they never show in lists, counts or search.
- Nothing is deleted. Archive and restore are Admin only and archiving needs a reason.
- Status is calculated from `CompanyClock.Today`: ended / ends within 30 days / active / no end date.
- Agency contract dates come only from `Agent.ContractStartsOn/EndsOn`.
- Files: PDF, JPG, PNG, WEBP, HEIC up to 10 MB, with the first bytes checked.
- 24 items per page. Brand tokens only. Every text in `ar`, `en`, `tr`.
- No new packages. Commits carry the author's name only, no trailers.

## Review focus

1. `%` or `_` in search is a literal character (Task 4).
2. A document ending today is "ends today", not ended (Task 1).
3. Two people upload a new version at once: one succeeds, the other gets 409 and its file is removed (Task 5).
4. Someone moved out of HR loses employee contracts on the next request, including saved file links (Tasks 3, 4).
5. Uploading a version of an archived document, or editing it, is refused with 409 (Task 5).

## Before starting

- [ ] PR 12 merged, then `git fetch origin && git rebase origin/main`.
- [ ] `docker compose up -d`
- [ ] `cd backend && dotnet test` and `cd frontend && npm ci && npm test` pass before any change.

## Task 1: Domain

**Create:** `backend/src/Everest.Domain/Documents/{Document,DocumentVersion,DocumentCategory,DocumentState}.cs`
**Test:** `backend/tests/Everest.Domain.Tests/DocumentTests.cs`

**Produces:**
- `enum DocumentCategory { Agent, Employee, University, Company, Handover, CompanyInfo }` (`Agent` exists only in the index)
- `enum DocumentState { EndingSoon, Ended, Active, Open }`
- `Document.ForEmployee(string title, Employee e)`, `ForUniversity(string title, University u)`, `ForParty(DocumentCategory c, string title, string party)`, `ForCompany(string title)`
- `DocumentVersion AddVersion(DateOnly startsOn, DateOnly? endsOn, StoredFile file, Guid uploadedById)`; `DocumentVersion Current`
- `void Edit(string title, DateOnly startsOn, DateOnly? endsOn)`, `void Archive(Guid byId, string reason, DateTimeOffset at)`, `void Restore()`
- `static DocumentState DocumentStates.Of(DateOnly? endsOn, DateOnly today)`, `const int DocumentStates.WarningDays = 30`

- [ ] Failing tests: versions number 1, 2 and `Current` is 2; end before start throws; same-day start and end allowed; `ForParty` accepts only `Company` and `Handover`; archive without a reason throws; `AddVersion` and `Edit` on an archived document throw; state for today → `EndingSoon`, +30 → `EndingSoon`, +31 → `Active`, −1 → `Ended`, null → `Open`.
- [ ] `dotnet test tests/Everest.Domain.Tests`: fails, then implement, then passes.
- [ ] Commit: `Add document entities: versions, archive, expiry state`

## Task 2: Database

**Create:** `Persistence/Configurations/DocumentConfiguration.cs`, `Persistence/DocumentIndexRow.cs`, migration `AddDocuments`
**Modify:** `EverestDbContext.cs`, `AgentConfiguration.cs`, `AgentDocument.cs`, `AgentViews.UploadDocumentAsync` with its two callers, `DemoDataSeeder.cs`
**Test:** `backend/tests/Everest.Infrastructure.Tests/DocumentsSchemaTests.cs`

**Produces:**
- `DbSet<Document> Documents`, `DbSet<DocumentVersion> DocumentVersions`, `DbSet<DocumentIndexRow> DocumentIndex` (keyless, `ToView`)
- `DocumentIndexRow(Source, Id, Category, Title, Party, StartsOn, EndsOn, FileId, UploadedAt, ArchivedAt, SearchText)`; `Source` is `"document"` or `"agent"`
- `AgentDocument(..., Guid? uploadedById)`, column `uploaded_by_id`
- SQL function `everest_normalize(text)`, immutable: lower case, strip U+064B–U+0652 and U+0640, map أإآ→ا, ة→ه, ى→ي; mapped as `EverestDbContext.Normalize(string)`

View rules: current version of each document; for agent papers the newest per agent and type, except `PayoutReceipt` and `Other`, where every paper is its own row. `PayoutReceipt` has category `Handover`, the rest `Agent`. Only `AgencyContract` has dates, from the agent.

Constraints: party matches category; `ends_on >= starts_on`; unique `(document_id, number)`; unique `file_id`; archived fields all set or all null; employee and university FKs `Restrict`; `Version` row version on `documents`.

- [ ] Failing tests: one per constraint (raw SQL insert, expect the named violation); agency contract appears once with the agent's dates after two uploads; two payout receipts appear twice; `everest_normalize('أحمدُ جامعة')` equals `'احمد جامعه'`.
- [ ] `dotnet ef migrations add AddDocuments --project src/Everest.Infrastructure --startup-project src/Everest.Api`, then add the function and view with `Sql()`, with `Down` dropping both.
- [ ] Tests pass; `dotnet ef migrations has-pending-model-changes ...` is clean.
- [ ] Commit: `Add documents tables, search function and index view`

## Task 3: Files

**Modify:** `Files/FileUploads.cs`, `Files/FileEndpoints.cs`
**Test:** `backend/tests/Everest.Api.Tests/DocumentFilesTests.cs`

**Produces:** `FileUploads.SaveAsync(IFormFile?, string folder, IFileStorage, bool checkContent = false)`

- [ ] Failing tests for `GET /api/files/{id}`: employee contract opens for Admin and HR staff, 404 for other staff and agents; works for HR staff, then 404 after their record moves to Sales; archived file opens for Admin only; receipts and agent papers behave as before.
- [ ] Failing test: a text file declared `application/pdf` is refused with `checkContent: true`. Accepted starts: `%PDF`, JPEG `FF D8 FF`, PNG `89 50 4E 47`, `RIFF....WEBP`, and `ftyp` at byte 4 with a `heic`, `heix`, `mif1` or `msf1` brand.
- [ ] Implement, pass, commit: `Restrict employee contract files to HR and check file contents`

## Task 4: Reading

**Create:** `Everest.Api/Documents/{DocumentDtos,DocumentQueries,DocumentEndpoints}.cs`
**Modify:** `Program.cs`
**Test:** `backend/tests/Everest.Api.Tests/DocumentsTests.cs`

**Produces:**
- `GET /api/documents?category&state&search&archived&page` → `DocumentPage(List<DocumentItem> Items, int Total, int Page, int PageSize)`; `archived=true` for Admin only
- `DocumentItem(string Source, Guid Id, DocumentCategory Category, string Title, string? Party, DateOnly? StartsOn, DateOnly? EndsOn, DocumentState State, int? DaysLeft)`
- `GET /api/documents/{id}` and `/agent/{id}` → `DocumentDetails(DocumentItem Item, FileDto File, string? UploadedBy, DateTimeOffset UploadedAt, List<DocumentVersionRow> OldVersions, bool Archived)`
- `GET /api/documents/parties?category` → `List<PartyOption(Guid Id, string Name)>` for Agent, University and Employee
- `DocumentQueries.VisibleTo(IQueryable<DocumentIndexRow>, bool isHr)`

- [ ] Failing tests: order is ending soon, ended, active, open, with the nearest end first; 25 documents give 24 then 1, `Total` 25; search `احمد` finds `أحمد`; `%` finds only a literal `%`; each filter; an employee contract is missing from list, total, search, details and parties for non-HR staff (404 on details); agents get 403 on the whole group; old agency contract listed under old versions.
- [ ] Implement, pass, commit: `Add documents list, details and search API`

## Task 5: Writing

**Modify:** `DocumentEndpoints.cs`, `DocumentDtos.cs`
**Test:** `DocumentsTests.cs`

**Produces:** `POST /api/documents` (form: category, title, partyId, partyName, agentDocumentType, startsOn, endsOn, file), `POST /{id}/versions`, `PUT /{id}`, `POST /{id}/archive` (`{ reason }`), `POST /{id}/restore`

- [ ] Failing tests: create in each category; `Category=Agent` with `AgencyContract` saves the paper and sets the agent's dates in one save; end before start, missing party and bad file give 400 and leave no stored file; a new version keeps the old one; two versions at once give one 201 and one 409 with one file left in storage; version or edit on an archived document gives 409; archive and restore are 403 for staff; archive without a reason is 400; non-HR staff get 404 on every write to an employee contract and cannot create one; the uploader is recorded, including on agent papers.
- [ ] Implement, pass, commit: `Add document upload, new versions, edit and archive`

## Task 6: Dashboard

**Modify:** `DashboardEndpoints.cs`, `frontend/src/pages/HomePage.tsx`, locales
**Test:** `DashboardTests.cs`, `home.test.tsx`

**Produces:** `DashboardDocuments(int Total, int EndingSoon)`; `ReminderKind.DocumentEnding` with `title`, `party`, `date`, `daysLeft`, link `/documents/{id}`

- [ ] Failing tests: total and ending-soon respect HR visibility; a company contract ending in 10 days gives one reminder; an agency contract still gives only `ContractEnding`, never both; archived documents don't count.
- [ ] Implement, pass, commit: `Show all documents and their expiry on the dashboard`

## Task 7: List screen

**Create:** `frontend/src/documents/{api,types}.ts`, `frontend/src/pages/documents/{DocumentsPage.tsx,DocumentsPage.module.css,documents.test.tsx}`
**Modify:** `router.tsx`, locales

**Produces:** `useDocuments(filters)`, `useDocument(source, id)`, `useParties(category)`, routes `/documents`, `/documents/:id`, `/documents/agent/:id`

- [ ] Failing tests: cards show title, party, dates and state; search and filters go into the request and reset to page 1; paging buttons; empty state clears filters; the employee filter is hidden without `isHr`; a title with HTML shows as text.
- [ ] Implement, pass `npm test`, `npm run lint`, `npm run build`; commit: `Add documents list screen`

## Task 8: Details and forms

**Create:** `frontend/src/pages/documents/{DocumentPage,DocumentFormDialog,ArchiveDialog}.tsx`
**Test:** `documents.test.tsx`

- [ ] Failing tests: dates, state, file, uploader ("unknown" when null) and old versions show; download link uses `?download=true`; the form needs title, party, start, and an end date or "no end date", and a valid file; agency contract shows date fields, other agent papers don't; a 409 shows its own message; archive shows for Admin only and needs a reason; agent papers have no edit or archive.
- [ ] Implement, pass, commit: `Add document details, upload and archive screens`

## Task 9: Finish

- [ ] Demo data: one document per category, one ending in 8 days, one ended, one with two versions. Update `DemoDataTests`.
- [ ] Update `docs/data-model.md`.
- [ ] `dotnet test`, `npm test`, lint, build, and `has-pending-model-changes` are clean.
- [ ] Run the app and check by hand as Admin, HR staff, other staff and agent: Arabic and English, desktop and 375 px, one real upload and download.
- [ ] Commit: `Add documents demo data and docs`. Push and open a PR only when asked.
