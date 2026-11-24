# University Fees Catalog Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A filterable catalog of university programs and fees that staff maintain (screen + Excel import) and agents browse and download as a branded PDF.

**Architecture:** New `Program` entity next to `University`; logos as `StoredFile` references on `Agent` and `University`. Minimal-API endpoints in `Everest.Api/Programs/` (query, CRUD, import, PDF) sharing one filter type. React pages: portal catalog, staff programs page; logo fields on the agent form and the universities card.

**Tech Stack:** .NET 10, EF Core 10 + Npgsql, QuestPDF (Community licence), ClosedXML 0.105.x, React 19 + TanStack Query + i18next, Vitest, Playwright.

**Spec:** `docs/superpowers/specs/2026-11-22-university-fees-catalog-design.md`

## Global Constraints

- Logos: PNG, JPEG or WebP only, ≤ 1 MB (1,048,576 bytes). No SVG.
- Fees: one currency per program (USD/EUR/TRY); `annual_fee` > 0; `advance_payment_fee` ≤ `annual_fee`; unset fees render "N/A".
- Program identity: (university, lower(name), degree, language, thesis, distance, evening), unique in the DB.
- `thesis` is null unless degree is `Master`.
- List pages: 50 rows, sorted by university name, then major.
- PDF: ≤ 1,000 rows, else 400 with code `too_many_rows`; file name `everest-programs-YYYY-MM-DD.pdf`; QuestPDF `LicenseType.Community`.
- Import: xlsx ≤ 5 MB, ≤ 5,000 data rows; never deletes; skips error rows and reports them.
- Agents never receive `notes` (API or PDF).
- Fonts: IBM Plex Sans Arabic (OFL), TTF committed under `backend/src/Everest.Api/Assets/Fonts/` with its licence.
- Every user-visible string in Arabic (Levantine, gender-neutral), English and Turkish.
- Commits end with the session's Co-Authored-By and Claude-Session lines.

## Review Focus

- Program with **no optional fees** (only annual fee): list and PDF show "N/A" for the others, nothing crashes. → Task 5 test `Pdf_renders_programs_with_missing_fees`.
- **Excel cells typed differently** (fee as text "6,500", Yes/No in Arabic "نعم", blank lines between rows): parsed or reported as a row error, never a 500. → Task 4 test `Preview_accepts_text_numbers_localized_words_and_blank_rows`.
- **Same program twice in one file**: the second row is an error ("duplicate of row N"), not a unique-constraint 500 on apply. → Task 4 test `Duplicate_rows_in_one_file_are_reported`.
- **Price range without matching currency** or `from > to`: empty result / 400, never programs in other currencies. → Task 3 test `Price_range_only_matches_the_chosen_currency`.
- **Agent with no logo / deleted logo file**: PDF falls back to the Everest logo. → Task 5 test `Agent_pdf_falls_back_to_everest_logo`.

---

### Task 1: Data model — programs and logos

**Files:**
- Create: `backend/src/Everest.Domain/Universities/{Program.cs,Degree.cs,StudyLanguage.cs,ProgramStatus.cs}`
- Modify: `backend/src/Everest.Domain/Universities/University.cs`, `backend/src/Everest.Domain/Agents/Agent.cs`
- Create: `backend/src/Everest.Infrastructure/Persistence/Configurations/ProgramConfiguration.cs`; modify `UniversityConfiguration.cs`, `AgentConfiguration.cs`, `EverestDbContext.cs` (`DbSet<Program> Programs`)
- Migration: `AddProgramsAndLogos`
- Test: `backend/tests/Everest.Domain.Tests/ProgramTests.cs`, `backend/tests/Everest.Infrastructure.Tests/ProgramsSchemaTests.cs`

**Interfaces — Produces:**
- `enum Degree { Associate, Bachelor, Master, PhD }`, `enum StudyLanguage { Turkish, English, Arabic, German, French, Russian, TurkishEnglish }`, `enum ProgramStatus { Available, QuotaFull }` (stored as strings).
- `record ProgramFees(Currency Currency, decimal AnnualFee, decimal? AdvancePayment, decimal? PrepSchool, decimal? Deposit, string? Note)`.
- `Program(University university, string name, Degree degree, StudyLanguage language, ProgramFees fees)`; `void Update(University, string name, string? faculty, Degree, StudyLanguage, string? languageNote, ProgramFees, bool? thesis, bool distance, bool evening, ProgramStatus, decimal? durationYears, string? academicYear, string? notes)`; properties matching the spec table; `decimal EffectiveFee`.
- `University.SetLogo(StoredFile? file)`, `Guid? LogoFileId`; `Agent.SetLogo(StoredFile? file)`, `Guid? LogoFileId`.

- [ ] **Step 1: Write failing domain tests** in `ProgramTests.cs`:
  `Thesis_is_only_for_masters` (Bachelor + thesis:true → `DomainException`; Master + true OK),
  `Annual_fee_must_be_positive` (0 → throws),
  `Advance_payment_cannot_exceed_annual_fee` (6500 / 6600 → throws; 6500 / 5850 → `EffectiveFee == 5850`),
  `Effective_fee_is_annual_without_advance` (`EffectiveFee == 6500`),
  `Name_and_faculty_are_trimmed` ("  Computer Engineering " → "Computer Engineering").
- [ ] **Step 2: Run** `dotnet test backend/tests/Everest.Domain.Tests --filter ProgramTests` → FAIL (types missing).
- [ ] **Step 3: Implement** the entities. Fee amounts reuse `Money` rules (≥ 0, 2 decimals) via `new Money(x, currency)` for validation.
- [ ] **Step 4: Configure EF**: table `programs`; `name` ≤200, `faculty` ≤200, `language_note` ≤40, `fees_note` ≤300, `academic_year` ≤20, `notes` ≤2000; fee columns `numeric(12,2)`, `currency` `varchar(3)`; check constraints `ck_programs_annual_fee` (`annual_fee > 0`), `ck_programs_advance` (`advance_payment_fee IS NULL OR advance_payment_fee <= annual_fee`), `ck_programs_thesis` (`thesis IS NULL OR degree = 'Master'`); unique index `ux_programs_identity` on (`university_id`, `lower(name)`, `degree`, `language`, `coalesce(thesis::int,-1)`, `distance`, `evening`) via raw SQL in the migration (expression index); indexes on `degree`, `language`, `status`. `logo_file_id` FKs on `agents` and `universities` → `stored_files` (restrict).
- [ ] **Step 5: Add migration** `dotnet ef migrations add AddProgramsAndLogos -p backend/src/Everest.Infrastructure -s backend/src/Everest.Api`, then add the expression unique index with `migrationBuilder.Sql` (and drop it in `Down`).
- [ ] **Step 6: Schema tests** in `ProgramsSchemaTests.cs`: `Program_round_trips_with_all_fees`, `Same_program_twice_is_refused` (`PostgresException.ConstraintName == "ux_programs_identity"`, names differing only in case), `Same_major_in_two_languages_is_allowed`.
- [ ] **Step 7: Run** all three backend test projects → PASS.
- [ ] **Step 8: Commit** "Add programs and logos to the data model".

### Task 2: Logo upload and serving

**Files:**
- Modify: `backend/src/Everest.Api/Files/FileUploads.cs` (add `SaveImageAsync`)
- Create: `backend/src/Everest.Api/Programs/LogoEndpoints.cs`
- Modify: `Program.cs` (map), `Agents/AgentDtos.cs` + `AgentEndpoints.cs` (profile gets `Guid? LogoFileId`), `Students/StudentDtos.cs` + `StudentEndpoints.cs` (`UniversityRow` gets `bool HasLogo`)
- Test: `backend/tests/Everest.Api.Tests/LogoTests.cs`

**Interfaces — Produces:**
- `FileUploads.SaveImageAsync(IFormFile? upload, string folder, IFileStorage storage) : Task<Result>` — PNG/JPEG/WebP, ≤ 1,048,576 bytes.
- Endpoints: `PUT /api/agents/{id}/logo` (multipart `file`), `DELETE /api/agents/{id}/logo`, `GET /api/agents/{id}/logo` (Staff); `GET /api/portal/logo` (Agent, own); `PUT|DELETE /api/universities/{id}/logo` (Staff), `GET /api/universities/{id}/logo` (any signed-in user, `Cache-Control: private, max-age=3600`). GET returns 404 when there is no logo. Replacing or removing deletes the old stored file.
- `internal static class Logos { Task<byte[]?> ReadAsync(EverestDbContext, IFileStorage, Guid? fileId) }` for the PDF task.

- [ ] **Step 1: Failing API tests**: `Staff_set_replace_and_remove_an_agent_logo` (PUT png → GET 200 image/png; PUT jpg replaces; DELETE → GET 404), `Logo_must_be_a_small_image` (pdf → 400; 1 MB + 1 byte → 400; svg content type → 400), `Agents_read_university_logos_and_only_their_own_logo` (agent GET university logo 200; GET `/api/agents/{other}/logo` 403; `/api/portal/logo` 200).
- [ ] **Step 2: Run** `--filter LogoTests` → FAIL.
- [ ] **Step 3: Implement** per Interfaces.
- [ ] **Step 4: Run** → PASS; full API suite still PASS.
- [ ] **Step 5: Commit** "Add agent and university logos".

### Task 3: Programs API — list, filters, CRUD

**Files:**
- Create: `backend/src/Everest.Api/Programs/{ProgramDtos.cs,ProgramFilter.cs,ProgramQueries.cs,ProgramEndpoints.cs}`
- Test: `backend/tests/Everest.Api.Tests/ProgramsTests.cs`

**Interfaces — Produces:**
- `record ProgramFilter(Degree[]? Degree, StudyLanguage[]? Language, Guid[]? University, string[]? Major, string[]? Country, string[]? City, ProgramStatus[]? Status, Currency? Currency, decimal? PriceFrom, decimal? PriceTo, bool? Thesis, bool? Distance, bool? Evening, string? Search)` bound from the query string (repeated keys: `degree=Bachelor&degree=Master`). `[AsParameters]`.
- `ProgramQueries.Apply(IQueryable<Program>, ProgramFilter) : IQueryable<Program>`; price filters require `Currency` (else 400 `currency_required`), `PriceFrom > PriceTo` → 400; compare `EffectiveFee` (advance ?? annual) in SQL.
- `record ProgramRow(Guid Id, Guid UniversityId, string University, bool UniversityHasLogo, string Country, string? City, string Name, string? Faculty, Degree Degree, StudyLanguage Language, string? LanguageNote, Currency Currency, decimal AnnualFee, decimal? AdvancePayment, decimal? PrepSchool, decimal? Deposit, string? FeesNote, bool? Thesis, bool Distance, bool Evening, ProgramStatus Status, decimal? DurationYears, string? AcademicYear, string? Notes)` — `Notes` null for agents.
- `record ProgramPage(List<ProgramRow> Items, int Total, int Page, int PageSize)`.
- `record ProgramFilterOptions(List<NamedRef> Universities, List<string> Majors, List<string> Countries, List<string> Cities, List<Degree> Degrees, List<StudyLanguage> Languages)` — only values present in `programs`.
- Endpoints: `GET /api/programs?…&page=` and `GET /api/programs/filters` (Staff or Agent — new policy `Policies.StaffOrAgent`), `POST /api/programs`, `PUT /api/programs/{id}`, `DELETE /api/programs/{id}` (Staff). `SaveProgramRequest` mirrors `Update`'s parameters plus `UniversityId`. Duplicate identity → 409 `duplicate_program`.

- [ ] **Step 1: Failing tests**: `Staff_create_edit_and_delete_a_program`, `Duplicate_program_is_a_conflict`, `Filters_combine` (degree Bachelor + language English + city Istanbul returns exactly the seeded match), `Search_matches_major_and_university`, `Price_range_only_matches_the_chosen_currency` (USD 0–6000 excludes a 5,000 EUR program; no currency + priceFrom → 400 `currency_required`; from 7000 to 6000 → 400), `Price_range_uses_advance_payment_when_set`, `Paging_returns_50_and_the_total`, `Agents_see_programs_but_not_notes_and_cannot_edit` (GET 200 with `notes == null`; POST 403), `Filter_options_list_only_values_in_use`.
- [ ] **Step 2: Run** `--filter ProgramsTests` → FAIL.
- [ ] **Step 3: Implement**; title isn't sent (the client builds it).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** "Add programs API".

### Task 4: Excel template and import

**Files:**
- Modify: `backend/src/Everest.Api/Everest.Api.csproj` (ClosedXML 0.105.0)
- Create: `backend/src/Everest.Api/Programs/{ProgramSheet.cs,ImportEndpoints.cs}`
- Test: `backend/tests/Everest.Api.Tests/ProgramImportTests.cs`

**Interfaces — Produces:**
- `ProgramSheet.Columns` (ordered): University, Country, City, Faculty, Major, Degree, Language, Language note, Currency, Fees per year, Advance payment, Prep school fees, Deposit, Fees note, Thesis, Distance, Evening, Status, Duration (years), Academic year.
- `ProgramSheet.Template() : byte[]` (sheet "Programs" with headers + one example row; sheet "Allowed values").
- `ProgramSheet.Parse(Stream) : List<ParsedRow>`; `record ParsedRow(int RowNumber, SaveProgramInput? Value, string? UniversityName, string? Country, string? City, string? Error)`.
- Word maps (case-insensitive, trimmed): Degree — Associate/Önlisans/دبلوم, Bachelor/Lisans/بكالوريوس, Master/Yüksek Lisans/ماجستير, PhD/Doktora/دكتوراه; Language — English/İngilizce/إنكليزي/انجليزي, Turkish/Türkçe/تركي, Arabic/Arapça/عربي, German/Almanca/ألماني, French/Fransızca/فرنسي, Russian/Rusça/روسي, Mixed/TR-EN/Karma/مختلط → TurkishEnglish; Yes/Evet/نعم, No/Hayır/لا; Status Available/Açık/متاح, Quota full/Kontenjan dolu/المقاعد ممتلئة. Numbers accept "6,500", "6500.00", "$6500", empty and "N/A" (= null).
- `record ImportPreviewRow(int Row, string Action /* new|update|unchanged|error */, string? University, string? Program, List<string> Changes, string? Error)`; `record ImportPreview(List<ImportPreviewRow> Rows, int New, int Updated, int Unchanged, int Errors, List<string> NewUniversities)`; `record ImportResult(int Created, int Updated, int Skipped)`.
- Endpoints (Staff): `GET /api/programs/template.xlsx`, `POST /api/programs/import/preview`, `POST /api/programs/import` (multipart `file`). Non-xlsx, > 5 MB or > 5,000 rows → 400 with code `bad_file` / `too_big` / `too_many_rows`.

- [ ] **Step 1: Failing tests** (build workbooks in-test with ClosedXML): `Template_has_the_columns_in_order`, `Preview_marks_new_update_unchanged_and_errors`, `Preview_accepts_text_numbers_localized_words_and_blank_rows`, `Duplicate_rows_in_one_file_are_reported` (second row error "Same program as row 2"), `Import_creates_universities_and_programs_and_never_deletes` (existing program not in the file still exists), `Import_skips_error_rows_and_reports_counts`, `Non_excel_and_oversized_files_are_refused`.
- [ ] **Step 2: Run** `--filter ProgramImportTests` → FAIL.
- [ ] **Step 3: Implement**; apply runs in one transaction and matches by the program identity.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** "Import programs from Excel".

### Task 5: PDF export

**Files:**
- Modify: `Everest.Api.csproj` (QuestPDF 2026.9.2; copy `Assets/**` to output)
- Create: `backend/src/Everest.Api/Assets/Fonts/{IBMPlexSansArabic-Regular.ttf,IBMPlexSansArabic-SemiBold.ttf,OFL.txt}` (converted from `@ibm/plex-sans-arabic@1.1.0` WOFF with fontTools; one-off, not part of the build), `Assets/everest-logo.png`
- Create: `backend/src/Everest.Api/Programs/{ProgramsPdf.cs,PdfEndpoints.cs,ProgramText.cs}`
- Modify: `appsettings.json` (`Company:Name` "Everest Education", `Company:Email`, `Company:Phone` empty by default)
- Test: `backend/tests/Everest.Api.Tests/ProgramsPdfTests.cs`

**Interfaces — Consumes:** `ProgramQueries.Apply`, `ProgramFilter` (Task 3), `Logos.ReadAsync` (Task 2).
**Produces:**
- `ProgramText.Title(Degree, string major, StudyLanguage, string? languageNote, string lang) : string` — en "Bachelor in Computer Engineering (English)", ar "بكالوريوس هندسة الحاسوب (إنكليزي)", tr "Computer Engineering Lisans (İngilizce)"; plus `DegreeName`, `LanguageName`, `StatusName` per language.
- `record PdfBranding(byte[] Logo, string Name, string? Email, string? Phone)`.
- `ProgramsPdf.Render(IReadOnlyList<ProgramRow>, IReadOnlyDictionary<Guid, byte[]> universityLogos, PdfBranding, string filterSummary, DateOnly today, string lang) : byte[]` — A4 portrait, layout as the spec's PDF section; RTL when `lang == "ar"`.
- `GET /api/programs/pdf?…&lang=` (StaffOrAgent): branding = agent's logo (fallback Everest), name, phone, email for agents; Everest + `Company:*` for staff. > 1,000 rows → 400 `too_many_rows`.
- `QuestPDF.Settings.License = LicenseType.Community` set once at startup; fonts registered with `FontManager.RegisterFont`.

- [ ] **Step 1: Convert fonts** (scratch dir, not committed): `pip install fonttools brotli`; for Regular and SemiBold `python -c "from fontTools.ttLib import TTFont; f=TTFont('IBMPlexSansArabic-Regular.woff'); f.flavor=None; f.save('IBMPlexSansArabic-Regular.ttf')"`. Copy TTFs + licence into `Assets/Fonts/`.
- [ ] **Step 2: Failing tests**: `Pdf_is_a_pdf_with_attachment_name` (`%PDF` magic, `Content-Disposition` contains `everest-programs-2026-11-16.pdf`), `Pdf_renders_programs_with_missing_fees`, `Agent_pdf_shows_agent_name_and_phone` (extract text with `UglyToad.PdfPig` test-only package; contains agent name and phone, not `Company:Phone`), `Agent_pdf_falls_back_to_everest_logo` (agent without logo → 200), `Staff_pdf_shows_company_details`, `Pdf_never_contains_notes`, `Too_many_rows_is_refused` (1,001 programs → 400 `too_many_rows`), `Arabic_pdf_renders` (`lang=ar` → 200, text contains "بكالوريوس").
- [ ] **Step 3: Run** `--filter ProgramsPdfTests` → FAIL.
- [ ] **Step 4: Implement**.
- [ ] **Step 5: Run** → PASS; render one sample to `scratchpad/sample-ar.pdf` and look at it.
- [ ] **Step 6: Commit** "Download programs as a branded PDF".

### Task 6: Portal — university fees page

**Files:**
- Create: `frontend/src/programs/{api.ts,types.ts,text.ts}`, `frontend/src/programs/ProgramFilterDialog.tsx`, `frontend/src/programs/ProgramList.tsx`, `frontend/src/pages/portal/PortalProgramsPage.tsx`
- Modify: `frontend/src/router.tsx` (`/portal/programs`), `layouts/PortalLayout.tsx` (new item second; installments item renamed), locales ×3
- Test: `frontend/src/pages/portal/programs.test.tsx`

**Interfaces — Produces:**
- `usePrograms(filter: ProgramFilter, page: number)`, `useProgramFilterOptions()`, `programsQuery(filter): URLSearchParams`, `pdfUrl(filter, lang): string`.
- `programTitle(t, row)` mirrors `ProgramText.Title`.
- `<ProgramFilterDialog open value onApply onClose options />` — multi-selects (native `<select multiple>` styled as the existing fields) for degree, language, university, major, country, city, status; price from/to + currency; segmented Thesis / Non-thesis / Both, Distance Yes/No/Both, Evening Yes/No/Both; "Reset" and "Filter".
- `<ProgramList rows showNotes={false} actions? />` — one card-row per program with the same blocks as the PDF; "N/A" for unset fees; status pill (Available green / Quota full red).

- [ ] **Step 1: Failing tests**: `shows programs with fees, N/A and status`, `filters through the dialog and shows chips` (applying Bachelor + English calls `/api/programs?degree=Bachelor&language=English&page=1`), `removing a chip clears that filter`, `download link carries the filters and language` (`href` = `/api/programs/pdf?degree=Bachelor&lang=ar`), `too many rows shows the narrow-down message` (pdf 400 `too_many_rows`), `menu shows أقساط الجامعات and دفعات طلابي`.
- [ ] **Step 2: Run** `npx vitest run src/pages/portal/programs.test.tsx` → FAIL.
- [ ] **Step 3: Implement**. The download is a `fetch` → blob → object URL so a 400 can show the message.
- [ ] **Step 4: Run** all frontend tests, `npm run lint`, `npm run build` → PASS.
- [ ] **Step 5: Commit** "Add university fees page to the agent portal".

### Task 7: Staff — programs page, import, logos

**Files:**
- Create: `frontend/src/pages/programs/{ProgramsPage.tsx,ProgramFormDialog.tsx,ImportDialog.tsx}`, `frontend/src/components/LogoField.tsx`
- Modify: `router.tsx` (`/programs`), `layouts/AppLayout.tsx` (Management: "البرامج والأقساط" after Students), `pages/agents/AgentFormDialog.tsx` + `AgentProfilePage.tsx` (logo), `pages/SettingsPage.tsx` (university logo in its dialog and a thumbnail in the table), locales ×3
- Test: `frontend/src/pages/programs/programs.test.tsx`, additions to `pages/agents/agents.test.tsx` and `pages/settings.test.tsx`

**Interfaces — Consumes:** Task 6 hooks and components; Task 2/3/4 endpoints. **Produces:** `<LogoField currentUrl onUpload(file) onRemove />` (preview, 1 MB/PNG-JPEG-WebP client checks, same messages as server).

- [ ] **Step 1: Failing tests**: `staff see notes and can add, edit and delete a program` (POST body matches `SaveProgramRequest`), `thesis only shows for masters`, `import shows the preview and applies` (preview counts and error rows displayed; "Apply" POSTs the same file), `template link points to template.xlsx`, `agent form uploads and removes a logo`, `university dialog uploads a logo`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement**.
- [ ] **Step 4: Run** all frontend tests, lint, build → PASS.
- [ ] **Step 5: Commit** "Add programs management, Excel import and logos".

### Task 8: Demo data, docs, end-to-end check, PR

**Files:**
- Modify: `backend/src/Everest.Api/Startup/DemoDataSeeder.cs` (≈30 programs across the 4 demo universities plus 3 more from the sample PDF; mix of degrees, languages, a QuotaFull, a TurkishEnglish "70%TR-30%EN", one Master with thesis, one evening, missing fees), `README.md` (Programs API section; `Company:*` settings), `deploy/.env.example` + `deploy/docker-compose.yml` (`Company__Email`, `Company__Phone`), `docs/data-model.md`
- Test: extend `DemoDataTests` (`Demo_catalog_has_programs`)

- [ ] **Step 1:** Seed + test; full backend suite PASS.
- [ ] **Step 2:** Playwright (scratch script): agent logs in → "أقساط الجامعات" → filter Bachelor + English → download PDF (status 200, `%PDF`) → open it and look at page 1; staff downloads template, imports it back (preview "unchanged"), uploads an agent logo, agent PDF shows it; 375 px pages have no horizontal overflow.
- [ ] **Step 3:** Production stack smoke test still passes (`deploy/smoke-test.sh` in CI); fonts present in the Docker image.
- [ ] **Step 4: Commit**, push `feature/fees-catalog`, open PR, wait for CI.
