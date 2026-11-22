# Data model

## Agents module

```
agents ─┬─< agent_documents >── stored_files
        │
        ├─< students ─< enrollments >── universities
        │                  │
        │                  ├─< installments ─< payment_receipts >── stored_files
        │                  │
        └──────────────────┴── commissions   (one per enrollment)
```

| Table | What it holds |
|---|---|
| `agents` | Agent contact details, status (`Active` / `Suspended`), contract start and end dates. |
| `agent_documents` | Official papers for an agent: agency contract, ID, commercial registration, bank details, payout receipts. |
| `universities` | Universities students are placed in. Names are unique. Optional logo (shown in the fees catalog and PDF). |
| `programs` | The fees catalog: a major at a university with degree, language, fees (per year, advance payment, prep school, deposit) in one currency, thesis / distance / evening and status (available or quota full). The same major in two languages is two programs; a unique index keeps each (university, major, degree, language, thesis, distance, evening) once. |
| `students` | Students. `agent_id` is the agent who brought them, or null if the student came directly. |
| `enrollments` | A student registered at a university (program, date). Installments and the commission belong to it. |
| `installments` | Tuition payments owed to the university: number (1, 2, 3…), amount, currency, due date. |
| `payment_receipts` | Bank receipts (ديكونت) the agent uploads for an installment: `Pending` → `Confirmed` or `Rejected` (with a reason). |
| `commissions` | What the company owes the agent for an enrollment: amount, currency, `Due` / `Paid` with paid date. |
| `stored_files` | Metadata for uploaded files (name, type, size ≤ 10 MB, storage key). The file itself is kept outside the database. |

### Installment status

The status isn't stored. It's worked out from the receipts and the date, so it never goes stale:

| Status | When |
|---|---|
| Confirmed (مؤكَّد) | Any receipt is confirmed |
| Pending review (بانتظار التأكيد) | The latest receipt is pending |
| Rejected (مرفوض) | The latest receipt was rejected; the agent uploads a new one |
| Awaiting receipt (ما انرفع) | Due date passed with no receipt |
| Upcoming (قادم) | Not due yet with no receipt |

### Rules enforced by the database

These hold even if application code has a bug or two requests race:

- An installment can have only one live receipt (pending or confirmed). Rejected receipts are kept as history.
- A rejected receipt must have a reason.
- A commission is `Paid` if and only if it has a paid date.
- One commission per enrollment, and installment numbers are unique within an enrollment.
- An agent, student or university that other records point to can't be deleted.
- A contract can't end before it starts.

### Money

Every amount is stored with its currency (`USD`, `EUR`, `TRY`) as `numeric(18,2)` plus a 3-letter code. Amounts in different currencies are never added together.

### Commission amounts

There is no fixed rule: the commission differs from case to case (by agent, university and student). Staff enter the amount for each enrollment, and it can be changed until it's paid.

## Documents

| Table | What it holds |
|---|---|
| `documents` | Company documents: category, title, and the other side (an employee, a university, or a name). Archived documents keep who, when and why. |
| `document_versions` | Every uploaded copy: number, start date, end date (null = doesn't expire), file, uploader. The highest number is the current one. |
| `document_index` (view) | One row per current document, joining `documents` with `agent_documents`. The documents page searches, sorts and pages over it. |

Agents' papers stay in `agent_documents` (`uploaded_by_id` is null for papers uploaded before it was recorded). An agency contract's dates live only on the agent. For each agent and type the newest paper is the current one, except payout receipts and "other" papers, which stand alone. Payout receipts show under handovers.

The state isn't stored: ended, ending within 30 days, active, or no end date, worked out from the end date.

Employee contracts, and their files, are only for admins and Human Resources. Everyone else gets 404, as if they didn't exist. Documents are never deleted; admins archive and restore them.

`everest_normalize(text)` makes Arabic spelling variants match in search (أ/إ/آ = ا, ة = ه, ى = ي, no diacritics).

Enforced by the database: the party matches the category, a version can't end before it starts, version numbers are unique within a document, a file belongs to one version, and an employee or university with documents can't be deleted.

## Users and roles

| Table | What it holds |
|---|---|
| `users` | Login accounts (ASP.NET Core Identity): name, email, password hash, active flag, preferred language, last sign-in. `agent_id` links an agent account to its agent, with at most one account per agent. |
| `roles`, `user_roles` | Each user has exactly one role: `Admin`, `Staff` or `Agent`. |
| `user_claims`, `user_logins`, `user_tokens`, `role_claims` | Standard Identity tables, unused for now. |

`payment_receipts.reviewed_by_id` records the staff user who confirmed or rejected a receipt. The database requires a reviewer and a review time on every non-pending receipt.

| Role | Who | Can do |
|---|---|---|
| Admin | Company management (CEO) | Everything, including creating and deactivating accounts |
| Staff | Employees | Work with agents, students, receipts and documents |
| Agent | External agents | Only their own students, installments, documents and commissions (agent portal) |
