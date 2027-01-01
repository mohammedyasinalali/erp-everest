# Everest ERP

Internal management system for **Everest Education**, a student-services company that places students in universities and works with a network of agents.

## Stack

| Part | Tech | Folder |
|---|---|---|
| Backend | ASP.NET Core Web API (.NET 10), EF Core + Npgsql | [`backend/`](backend) |
| Frontend | React 19 + TypeScript + Vite, React Router, i18next | [`frontend/`](frontend) |
| Database | PostgreSQL 17 | [`docker-compose.yml`](docker-compose.yml) |
| Hosting | Hostinger VPS, Docker Compose + Caddy | [`deploy/`](deploy) |

Languages: Arabic (default, RTL), English and Turkish (LTR).

## Repository layout

```
backend/
  Everest.slnx
  src/
    Everest.Api/             HTTP endpoints, startup, configuration
    Everest.Domain/          Entities and business rules (no dependencies)
    Everest.Infrastructure/  EF Core DbContext, PostgreSQL, external services
  tests/
    Everest.Api.Tests/             HTTP tests (WebApplicationFactory)
    Everest.Domain.Tests/          Business-rule unit tests (no database)
    Everest.Infrastructure.Tests/  Schema and constraint tests against PostgreSQL
frontend/
  src/
    i18n/                    i18next setup + ar/en/tr translations
    layouts/                 App shell (sidebar, language switcher)
    pages/                   One component per screen
    lib/                     API client
    styles/                  Global styles and brand tokens
design/mockups/              Approved screen designs (open in a browser)
```

## Deploying

Production runs with Docker Compose (Caddy for HTTPS, API, PostgreSQL, daily backups) on one server. See **[deploy/README.md](deploy/README.md)**.

## Running locally

Requirements: .NET 10 SDK, Node.js 22, Docker (or any local PostgreSQL).

**1. Database**

```bash
docker compose up -d
```

This starts PostgreSQL on `localhost:5432` (db `everest`, user `everest`, password `everest_dev`). Those development-only credentials are already set in `backend/src/Everest.Api/appsettings.Development.json`.

**2. Backend** (runs on http://localhost:5080)

```bash
cd backend
dotnet run --project src/Everest.Api
```

- `GET /api/health`: the API is up.
- `GET /api/health/ready`: the API can reach the database.
- `GET /openapi/v1.json`: OpenAPI document (Development only).

On first start in Development, the API applies migrations and creates an admin account:

| Email | Password |
|---|---|
| `admin@everest.local` | `everest-dev-admin1` |

It also loads demo data matching the approved mockups (6 agents, students, installments, receipts and documents; 8 employees with leave; about 30 programs in the fees catalog), an agent login `ahmad@agent.local` / `agent-dev-pass1`, a staff login `sara@everest.local` / `staff-dev-pass1`, and an HR staff login `hiba@everest.local` / `hr-dev-pass1`. To start over, drop the `everest` database and restart the API.

These are development-only values from `appsettings.Development.json`. In production, set `Seed__Admin__Email`, `Seed__Admin__Password` and `Seed__Admin__FullName` as environment variables for the first start, then change the password after signing in.

**3. Frontend** (runs on http://localhost:5173 and proxies `/api` to the backend)

```bash
cd frontend
npm install
npm run dev
```

## Tests and checks

```bash
cd backend && dotnet test
```

`Everest.Infrastructure.Tests` and `Everest.Api.Tests` run against a real PostgreSQL. Start it first with `docker compose up -d`. The tests create and drop their own databases (`everest_test` and `everest_api_test`). To point them at another server, set `EVEREST_TEST_DATABASE`.

```bash
cd frontend && npm run lint && npm test && npm run build
```

CI runs the same checks on every push and pull request (`.github/workflows/ci.yml`).

## Authentication

- Cookie-based sign-in (ASP.NET Core Identity). The `everest.auth` cookie is `HttpOnly` and `SameSite=Strict`, and `Secure` outside Development. Sessions last 8 hours with sliding renewal, or 14 days with "keep me signed in".
- Roles: `Admin`, `Staff`, `Agent`. Every API endpoint requires a signed-in user unless it's explicitly public (health checks, login).
- Agents sign in to the agent portal (`/portal`); staff and admins use the main app.
- **Temporary passwords:** an account created or reset by an admin must choose its own password on first sign-in. Until it does, the API answers every request outside `/api/auth` with `403 password_change_required`. The first admin in production (from `Seed__Admin__*`) is treated the same way.
- At least one active admin must always remain. Admins can't change their own role, deactivate themselves, or reset their own password from the users screen.
- Protections: account lockout after 5 wrong passwords (15 minutes), at most 10 login attempts per minute per IP, and the same error for a wrong email and a wrong password (unknown emails lock the same way, so a lockout reveals nothing). Deactivating a user or suspending an agent blocks sign-in, and deactivating a user also ends their existing sessions within a minute.

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /api/auth/login` | anyone | Sign in |
| `POST /api/auth/logout` | anyone | Sign out |
| `GET /api/auth/me` | signed in | Current user |
| `POST /api/auth/change-password` | signed in | Change own password |
| `GET /api/users` | Admin | List accounts (role, linked agent, active, locked, must change password) |
| `GET /api/users/available-agents` | Admin | The agents and how many logins each has: one for each of its staff who uses the portal |
| `POST /api/users` | Admin | Create an account with a temporary password (agent accounts need `agentId`) |
| `PUT /api/users/{id}` | Admin | Edit name, email, language; switch Admin ↔ Staff |
| `POST /api/users/{id}/reset-password` | Admin | Set a new temporary password (ends sessions, clears lockout; written to the activity log) |
| `POST /api/users/{id}/unlock` | Admin | Clear a lockout (written to the activity log) |
| `POST /api/users/{id}/deactivate` · `/activate` | Admin | Block or unblock an account |

## Agents API (staff only)

| Endpoint | Purpose |
|---|---|
| `GET /api/agents?filter=All\|MissingReceipts\|Active\|Suspended&search=` | Agents list with student, missing-receipt and pending-review counts and due commissions |
| `GET /api/agents/summary` | Numbers for the cards above the list |
| `GET /api/agents/{id}` · `POST /api/agents` · `PUT /api/agents/{id}` | Profile, add, edit |
| `POST /api/agents/{id}/suspend` · `/activate` | Suspending blocks sign-in and ends the agent's open session |
| `POST /api/agents/{id}/contacts` · `PUT\|DELETE …/contacts/{contactId}` | The people who work for the agent (R03-01). The account, its students and its statement stay the agent's; a sub-agent (`parentId`) has its own |
| `GET /api/agents/{id}/installments` | Installments with receipt status, most urgent first |
| `POST /api/receipts/{id}/confirm` · `/reject` `{reason}` | Review a receipt (409 if it was already reviewed) |
| `GET /api/agents/{id}/documents` · `POST` (multipart) | Papers and missing required ones; upload PDF/images ≤ 10 MB |
| `GET /api/agents/{id}/commissions` · `POST …/commissions/request-payout` · `…/withdraw-payout` · `…/approve-payout` | The agent's shares. Accounting asks for the payout of what is owed, and can take the request back until it is approved; the CEO approves it and it is paid from the treasury, to the agent. `actualRecipient` names whoever took the money in hand when that was someone else |
| `GET /api/agents/{id}/report` | Totals and monthly activity (last 12 months) |
| `GET /api/files/{id}` | Opens a stored file. Staff can open any file; an agent only their own. |

A receipt counts as **missing** when the installment is due and has no pending or confirmed receipt. That covers both "never uploaded" and "rejected, waiting for a new one". Uploaded files are stored on disk under `Storage:Root`; every upload's first bytes must match its declared type. Each receipt keeps the agent the student was with when it was sent: after a student moves to another agent, each agent sees only the receipt files they sent (staff see all).

## Tasks API (staff only)

Any staff member can give a task to a colleague (or themselves), for a department, optionally about one student or agent. A task can need approval: when the assignee finishes it, it waits for the creator (or an admin) to approve it or send it back with a note.

| Endpoint | Purpose |
|---|---|
| `GET /api/tasks?view=Mine\|Created\|All&filter=Open\|Overdue\|Awaiting\|Done\|All&department=&search=` | Tasks, overdue first. Each row says what the signed-in user may do (`canEdit`, `canComplete`, `canApprove`). Overdue = still open after the due date. |
| `GET /api/tasks/summary` | For the home card: open, overdue, awaiting my approval, mine open, and per department done / total (open + finished in the last 30 days) |
| `GET /api/tasks/assignees` | Active admins and staff |
| `POST /api/tasks` · `PUT /api/tasks/{id}` · `DELETE /api/tasks/{id}` | Add; edit and delete (creator or admin) |
| `POST /api/tasks/{id}/complete` · `/approve` · `/return {note}` · `/reopen` | Finish (assignee, creator, admin); approve or send back (creator or admin, not the person who finished it unless they asked for it); reopen. A step someone else just took → 409 `task_changed`. |

Notifications: task given to you, finished and waiting for your approval, finished, approved, sent back.

## Quick search and menu counts (staff only)

| Endpoint | Purpose |
|---|---|
| `GET /api/search?q=` | Up to 5 students (name, passport, phone, email), agents, programs, universities and, for admins, employees. Fewer than 2 letters returns nothing. Opened with Ctrl+K / ⌘K. |
| `GET /api/exports/students.xlsx` · `/agents.xlsx` · `/applications.xlsx` `?filter=&stage=&search=&lang=` | The list on screen as an Excel file, for `data.export` only: the rows the user sees, stamped with who, when and the filter, without phones or passports, and written to the activity log |
| `GET /api/nav/counts` | Numbers next to the menu: receipts to review, students missing a receipt, pending leave requests (admins only, else null), attendance requests (null for whoever manages no employee) |

## Fees catalog API

Agents and staff browse the catalog and download it as a PDF; staff maintain it.

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/programs?degree=&language=&university=&major=&country=&city=&status=&currency=&priceFrom=&priceTo=&thesis=&distance=&evening=&search=&page=` | Staff, Agent | Programs, 50 per page. List filters repeat the key (`degree=Bachelor&degree=Master`). A price range needs `currency` and compares the advance-payment price when there is one. Agents never get `notes`. |
| `GET /api/programs/filters` | Staff, Agent | Values for the filter dropdowns (only values in use) |
| `GET /api/programs/pdf?<same filters>&lang=ar\|en\|tr` | Staff, Agent | The filtered list as a PDF (at most 1,000 programs, else 400 `too_many_rows`). An agent's PDF shows their logo (Everest's when they have none), name, phone and email; staff get the company's (`Company:Name`, `Company:Email`, `Company:Phone`). |
| `POST /api/programs` · `PUT /api/programs/{id}` · `DELETE /api/programs/{id}` | Staff | Add, edit, delete. The same program twice → 409 `duplicate_program`. |
| `GET /api/programs/template.xlsx` | Staff | The Excel template (with an "Allowed values" sheet) |
| `POST /api/programs/import/preview` · `POST /api/programs/import` (multipart `file`) | Staff | Preview what an Excel file would add, update or reject; then apply it. Never deletes. Unknown universities are created. ≤ 5 MB, ≤ 5,000 rows. |
| `PUT\|DELETE /api/agents/{id}/logo`, `PUT\|DELETE /api/universities/{id}/logo` | Staff | Logos: PNG, JPG or WebP up to 1 MB |
| `GET /api/agents/{id}/logo` (staff), `GET /api/portal/logo` (agent), `GET /api/universities/{id}/logo` (anyone signed in) | | The logo image, or 404 |

PDFs are made with [QuestPDF](https://www.questpdf.com/) under its Community licence (free for companies with under $1M yearly revenue) and the IBM Plex Sans Arabic font (OFL, in `backend/src/Everest.Api/Assets/Fonts`).

## Students API (staff only)

| Endpoint | Purpose |
|---|---|
| `GET /api/students?filter=All\|MissingReceipts\|PendingReview\|Direct&search=&agentId=` | Students with their universities, agent, missing / pending receipts and next due date |
| `GET /api/students/summary` | Totals for the cards (students, came directly, with missing receipts, receipts to review) |
| `GET /api/students/{id}` | Profile: details, agent, enrollments with installments, paid / total and commission |
| `POST /api/students` · `PUT /api/students/{id}` · `DELETE /api/students/{id}` | Add (with the passport number and its country, which tell whether the student is already on file), edit (including changing the agent), delete when there are no enrollments |
| `POST /api/students/{id}/enrollments` | Enter an old registration by hand, with an installment plan and optional agent commission: dated before the day the books opened (400 on `enrolledOn` from that day on). A new registration comes from an application |
| `PUT /api/enrollments/{id}` · `DELETE /api/enrollments/{id}` | Change university, program, date / delete while nothing is paid. A registration made from an application changes its university and program on the application (409 `from_application`); one entered by hand keeps a date before the books opened; and a cancelled one is kept as it was (409 `registration_cancelled`) |
| `POST /api/enrollments/{id}/cancel` `{reason}` | The deputy or the CEO cancels a registration entered by hand, with a reason: it is kept with its installments and receipts and counts nowhere from then on. A receipt under review is decided first (409 `receipt_pending`); one made from an application is cancelled on the application (409 `from_application`) |
| `PUT /api/enrollments/{id}/commission` `{amount}` | Set, change or (with `null`) remove the commission until it's paid |
| `POST /api/enrollments/{id}/installments` · `PUT /api/installments/{id}` · `DELETE /api/installments/{id}` | Add, change (no pending/confirmed receipt), remove (no receipts) |
| `POST /api/installments/{id}/payment` (multipart: `paidOn`, `amount`, `currency`, `file`) | Staff record a payment with its bank receipt; confirmed at once, the agent is notified |
| `GET /api/universities` · `POST` · `PUT /api/universities/{id}` | Universities (unique names) with student counts |

Installments are numbered by due date and renumbered after every change. A student who came directly has no agent and no commission. A registration's commission is for the agent it came through: the agent on its application, who a settled source dispute may have changed, or the student's agent when it was entered by hand. Commissions already recorded stay with the agent they were recorded for, even if the student's agent changes.

## Employees and leave API

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/employees?department=&status=Active\|Left&search=` | Admin | List with "away today", annual leave left, pending requests |
| `GET /api/employees/summary` | Admin | Employees, away today, pending requests, former |
| `GET /api/employees/{id}` · `POST /api/employees` · `PUT /api/employees/{id}` | Admin | Profile with balance and leave history; add; edit (incl. linking an Admin/Staff login) |
| `POST /api/employees/{id}/departure` · `POST /api/departures/{id}/decide` · `/complete` · `/cancel` | Admin | Leaving: open it, decide on the account (stop it, or a handover with named permissions until a set time), close it once devices, tasks, custody and what the employee owes the company are settled, or call it off |
| `POST /api/employees/{id}/reinstate` | Admin | Back at the company after leaving |
| `POST /api/employees/{id}/leave` | Admin | Record leave for someone (approved right away, past dates allowed) |
| `GET /api/leave-requests/pending` · `POST /api/leave-requests/{id}/approve` · `/reject` `{note}` · `/cancel` | Admin | Leave approvals |
| `GET /api/me/leave` · `POST /api/me/leave` · `POST /api/me/leave/{id}/cancel` | Admin, Staff | Your own balance and requests (needs your login linked to an employee record) |

A manager's or the CEO's departure is handled by the CEO alone, and nobody handles their own. During a handover the account is no longer the management or HR: it reads what it read before and changes only what was named for it, plus its own attendance, leave, notifications, tasks to finish and custody. Anything else answers `403 handover_scope`.

The settlement shows the money open in the treasury between the employee and the company, to whoever sees the treasury. What the employee owes holds the close (`409 not_settled`) until it is paid back, set against what the company owes them, or cancelled; what the company owes them holds nothing. With nothing else left, the CEO alone may close while it is still owed, with a written note: nothing is forgiven, and the debt stays open under their name.

Leave is counted in working days, using the company's **work calendar**: weekly days off (Saturday and Sunday by default) and public holidays. Each request keeps the day count it got when it was made, so changing the calendar later doesn't move past balances. Annual leave comes out of a yearly allowance (14 days by default, per employee). Two pending or approved leaves for the same person can't overlap; a PostgreSQL exclusion constraint enforces this too. Employee records also hold an optional monthly salary (admins only).

### Attendance (on trial)

| Endpoint | Who | What |
| --- | --- | --- |
| `GET /api/me/attendance?month=` · `POST …/check-in` · `/check-out` · `/break/start` · `/break/end` | Admin, Staff | Your own day and month |
| `POST /api/me/attendance/{day}/excuse` · `/correction` | Admin, Staff | Explain lateness, leaving early, an absence or overtime; ask to correct the times (up to 31 days back) |
| `GET /api/attendance/team` · `GET /api/attendance/employees/{id}?month=` | The employee's manager, the deputy, the CEO | Today, what waits for a decision, and one employee's month |
| `POST /api/attendance/employees/{id}/schedules` | Same | Shifts from a day on, today or later |
| `PUT /api/attendance/employees/{id}/days/{day}` · `POST …/decide` | Same | Times entered by hand with a reason; accept or refuse |

A schedule applies from its date, and each attendance day keeps the shift it was recorded against, so changing the shift never changes the past. Lateness, absence and leaving early only show for review until the manager decides, and nothing here changes pay.

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/calendar` | Admin, Staff | Weekly days off, public holidays (from last year on), and whether you may edit |
| `PUT /api/calendar/weekend` `{weekendDays}` | Admin, HR | Change the weekly days off (at least one working day) |
| `POST /api/calendar/holidays` · `DELETE /api/calendar/holidays/{id}` | Admin, HR | Add a holiday (one day or a few) / remove it |

**HR** means admins plus staff whose login is linked to an active employee record in the *Human Resources* department. There's no separate role: moving someone into or out of HR in their employee record changes what they can do.

## Agreements and Everest's commissions API

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/partners/faculties?universityIds=` | Agreements | The faculties an agreement's rules can name |
| `PUT /api/agreements/{id}` | Agreements | A draft's terms: one commission for everyone, or ordered rules by passport country, degree, faculty, language and semester, and on a company's agreement by university, so one company can pay a different commission at each (the first that fits decides; none means by hand); exclusivity |
| `PUT /api/applications/{id}/route` | CEO | The agreement an application goes by. Going around an exclusive partner needs a note |
| `POST /api/commissions/{id}/evidence` · `DELETE …/evidence/{condition}` | Finance | Prove a condition with its date and a file or a reference / take the proof off. No money is recorded |
| `POST /api/commissions/{id}/claims` · `POST /api/commissions/claims/{id}/files` | Finance | Open a review claim, on a commission already collected too / attach a paper to it |
| `POST /api/commissions/claims/{id}/decide` · `GET /api/commissions/claims` | Deputy, CEO | Decide a claim, with the loss and what the agent gives back (a debt in the treasury) / the log of every claim |

## Grants API

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/grants/origins?universityId=` | Grant entry | Partners a grant could come from, with their agreements that cover the university |
| `POST /api/grants` · `PUT /api/grants/{id}/terms` | Grant entry | Enter a grant with its agreement / correct its origin, coverage, validity and attempts allowed. The capital isn't touched. A grant received before the books opened, or entered while no safe or account is open, is opening stock: it comes in with `legacyRef`, its reference in the old records. The same reference twice → 409 `legacy_ref_used` |
| `POST /api/grants/{id}/attempts` · `POST …/attempts/{id}/answer` · `DELETE …/attempts/{id}` | Grant entry | Try a sold grant for a student, within what the agreement allows / the university's answer (accepted issues the grant) / take back one entered by mistake |

## Dashboard and notifications API

| Endpoint | Who | Purpose |
|---|---|---|
| `GET /api/dashboard` | Admin, Staff | Home page: department numbers, decisions waiting, and up to 8 reminders (leave requests to approve, receipts to review, agents with overdue receipts, contracts ending within 30 days). Employee numbers and leave only for admins. |
| `GET /api/notifications` | Everyone signed in | Your newest 30 notifications and the unread count |
| `POST /api/notifications/{id}/read` · `/read-all` | Everyone signed in | Mark as read |

Notifications are created when an agent uploads a receipt (to company staff), when a receipt is confirmed or rejected and when commissions are paid (to the agent), and when leave is requested (to admins) or decided (to the employee). Only the type and its values are stored; the app writes the sentence in the reader's language.

## Agent portal API (agents only)

Everything is scoped to the signed-in agent. The agent id comes from the auth cookie, never from the URL.

| Endpoint | Purpose |
|---|---|
| `GET /api/portal/summary` | Home page numbers |
| `GET /api/portal/installments` | Their students' installments with receipt status |
| `POST /api/portal/installments/{id}/receipt` (multipart: `paidOn`, `amount`, `currency`, `file`) | Upload a bank receipt. Allowed when none is pending or confirmed (so also after a rejection, or ahead of the due date). The payment date can't be in the future. |
| `GET /api/portal/documents` · `POST` (multipart) | Their papers. They can upload ID, commercial registration, bank details and "other"; contracts and payout receipts come from the company. |
| `GET /api/portal/commissions` | Due, paid since start, last payment, and the list |
| `GET /api/portal/report` | Same report staff see |

## Database migrations

EF Core tools are pinned in `backend/dotnet-tools.json`:

```bash
cd backend
dotnet tool restore
dotnet ef migrations add <Name> --project src/Everest.Infrastructure --startup-project src/Everest.Api
dotnet ef database update --project src/Everest.Infrastructure --startup-project src/Everest.Api
```

## Data model

See [`docs/data-model.md`](docs/data-model.md).

## Design

Approved mockups live in [`design/mockups`](design/mockups):

| File | Screen |
|---|---|
| `ceo-dashboard.html` | CEO home page |
| `agents-admin.html` | Agents list and agent profile (staff view) |
| `agent-portal.html` | Agent portal (what an agent sees after login) |
