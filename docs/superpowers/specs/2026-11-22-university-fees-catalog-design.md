# University fees catalog — design

Status: for approval · 2026-11-22

## Why

Agents answer students who ask "what can I study, where, in which language, and for how much?".
Today they have nothing in the system for that: the portal's "Installments" page is about their
own students' payments and bank receipts, not about what universities charge. The company
receives fee lists from universities (Excel, PDF) every year and wants agents to browse them,
filter, and **download a PDF of the filtered list** to send to the student.

## Goals

- A catalog of **programs**: one row per major at a university, with degree, language, duration,
  annual fee, and the options in the reference screenshot (thesis, distance, evening).
- Agents (portal) and staff browse it with filters, and download the filtered list as a PDF with
  Everest branding.
- Staff keep it up to date: add/edit one program on a screen, or **import an Excel file** in the
  company's template (download template → fill → upload → preview → apply).
- The data model doesn't care where a row came from, so an API sync from a partner company or
  AI extraction from PDFs can be added later without changing it.

## Non-goals (this round)

- Syncing from another company's API; reading university PDFs/Excel in their own format
  automatically (both later, on top of this).
- Online applications from the catalog; linking an enrollment to a catalog program (enrollments
  keep their free-text program).
- Per-program commissions.
- A keyword filter like the reference screenshot's "Key" (decided against: not needed).

## Anti-goals

- Agents must never see internal notes. Staff-only fields stay out of the portal API and the PDF.
- An import must never silently delete or overwrite programs the file doesn't mention.
- A "quota full" program must not look available in the PDF a student receives.

## Approaches considered

1. **Manual screen + Excel import with one fixed template** — *chosen*. Works now, no outside
   dependency; PDFs from universities are copied into the template by staff.
2. Sync from a partner company's API — blocked until a partner, permission and API docs exist;
   risk of losing the catalog if they change or stop it. Possible later as another import source.
3. AI extraction of programs from any university PDF/Excel, reviewed by staff — saves the most
   time but costs per file and makes mistakes; best added later on top of (1).

## What exists today

- `universities` table (name unique, country, city) with a staff "Universities" card in Settings.
- Portal route `/portal/installments` ("الأقساط"): the agent's students' installments and receipt
  upload. It stays, renamed in the menu to **"دفعات طلابي" / "My students' payments"**.

## Data

Reference: the sample PDF the company uses today (another provider's "Programs" export, 2026-11-22).

`agents` gains an optional **logo** (same rules), set by staff in the add/edit agent form. It
brands the PDFs that agent downloads (see PDF).

`universities` gains an optional **logo** (image upload, PNG/JPG/WebP ≤ 1 MB — no SVG: it can carry scripts — stored like other
files), set from Settings → Universities.

New table `programs` (entity `Program`, in `Everest.Domain/Universities`):

| Field | Notes |
|---|---|
| `university_id` | FK → universities (restrict delete) |
| `name` | major, e.g. "Computer Engineering" (required, ≤200) |
| `faculty` | e.g. "Engineering and Natural Sciences", optional, ≤200 |
| `degree` | enum: `Associate`, `Bachelor`, `Master`, `PhD` |
| `language` | enum: `Turkish`, `English`, `Arabic`, `German`, `French`, `Russian`, `TurkishEnglish` (mixed, e.g. 70% TR / 30% EN) |
| `language_note` | optional, ≤40, e.g. "70%TR-30%EN", shown after the title |
| `currency` | USD / EUR / TRY, one per program (all its fees) |
| `annual_fee` | required, > 0 ("Fees … Per Year") |
| `advance_payment_fee` | optional, ≤ annual fee: price when the year is paid in advance |
| `prep_school_fee` | optional: preparatory (language) year |
| `deposit` | optional: deposit to hold the seat |
| `fees_note` | optional, ≤300, shown to agents and in the PDF |
| `thesis` | nullable bool: only for Master (thesis / non-thesis); null otherwise |
| `distance` | bool (online / distance learning) |
| `evening` | bool (evening classes, "ikinci öğretim") |
| `status` | enum: `Available`, `QuotaFull` |
| `duration_years` | decimal(3,1), optional |
| `academic_year` | text, e.g. "2026-2027", optional |
| `notes` | staff only, ≤2000 |

Fees that aren't set show as "N/A". The program **title** is built, not stored:
"{Degree} in {Major} ({Language or language note})", e.g. "Bachelor in Computer Engineering (English)";
translated in Arabic/Turkish screens and PDFs.

A program's **identity** for imports is (university, name, degree, language, thesis, distance,
evening): the same major in English and in Turkish are two programs. Unique index on that key
(case-insensitive name).

"Effective fee" = advance payment fee if set, else annual fee. Price filters and sorting use it.

## Filters (portal and staff)

Degree, language, university, major (name search), country, city, status (available / quota full / all),
price range (from–to, **in one chosen currency**; programs in other currencies are left out while a
range is set), thesis (thesis / non-thesis / both), distance (yes/no/both), evening (yes/no/both),
plus a free-text search box. Dropdown choices come from the data (only values that exist).

Results are paged on the server (50 per page) and sorted by university, then major.

Agents see "quota full" programs with a red pill; the status filter starts at "all", like the reference.

## PDF

`GET /api/programs/pdf?<same filters>&lang=ar|en|tr` returns `application/pdf`
(`Content-Disposition: attachment; filename="everest-programs-2026-11-22.pdf"`). Laid out like the
reference PDF, A4 portrait:

- Header, depending on who downloads:
  - **An agent:** the agent's logo (or the Everest logo if the agent has none), the agent's name,
    phone and email, and the date. Students receive the file from the agent, so it carries the
    agent's contact details.
  - **Staff:** the Everest logo and name, company email and phone (from configuration,
    `Company:Email`, `Company:Phone`), and the date.
- One row per program, numbered: university logo, university name, program title with the fee
  block (fees per year, advance payment, prep school, deposit, fees note; "N/A" when unset),
  information (language, degree, faculty), location (country, city), status pill
  (Available / Quota full) with distance and evening.
- Arabic is right-to-left; English and Turkish left-to-right.
- At most 1,000 rows; above that the API answers 400 with code `too_many_rows` and the page asks
  the user to narrow the filters.
- Generated on the server with **QuestPDF** under its free Community licence (the company's
  yearly revenue is under $1M; confirmed 2026-11-22). It handles Arabic shaping and RTL. Font bundled in the
  repo (IBM Plex Sans Arabic, OFL licence), so output is the same in Docker.

## Excel import

- `GET /api/programs/template.xlsx`: one sheet, header row with the columns below, one example
  row, and a second sheet listing allowed values. Library: **ClosedXML** (MIT).
- Columns: University, Country, City, Faculty, Major, Degree, Language, Language note,
  Currency, Fees per year, Advance payment, Prep school fees, Deposit, Fees note,
  Thesis (Yes/No/empty), Distance (Yes/No), Evening (Yes/No), Status (Available/Quota full),
  Duration (years), Academic year. Logos aren't imported; they're set per university. Degree/Language/Yes/No accept English, Arabic and Turkish words.
- `POST /api/programs/import/preview` (multipart xlsx, ≤5 MB, ≤5,000 rows): parses without
  saving; returns per row: `new` / `update` (with the fields that change) / `unchanged` /
  `error` (row number + message). Unknown universities are listed as "will be created".
- `POST /api/programs/import` (same file): applies all valid rows in one transaction; rows with
  errors are skipped and reported. Nothing is deleted. Returns the counts.

## API (summary)

| Endpoint | Who |
|---|---|
| `GET /api/programs?filters&page=` | Staff, Agent (agents get no `notes`) |
| `GET /api/programs/filters` | Staff, Agent — the values for the dropdowns |
| `GET /api/programs/pdf?filters&lang=` | Staff, Agent |
| `POST /api/programs` · `PUT /api/programs/{id}` · `DELETE /api/programs/{id}` | Staff |
| `GET /api/programs/template.xlsx`, `POST /api/programs/import/preview`, `POST /api/programs/import` | Staff |

## Screens

- **Portal → "أقساط الجامعات"** (new, second item in the agent menu): search box, "Filter"
  button opening a dialog like the reference screenshot (multi-select for degree, language,
  university, major, country, city, status), chips showing active filters, the list (same
  blocks as the PDF), paging, and "Download PDF".
- **Portal → "دفعات طلابي"**: the current installments page, renamed.
- **Staff → agent form**: logo upload with preview and "remove".
- **Staff → "البرامج والأقساط"** under Management: the same list and filters plus add / edit /
  delete, "Download template", "Import Excel" (upload → preview table with new/updated/errors →
  "Apply").
- Arabic, English, Turkish translations; works on a 375 px phone.

## Calls made without asking (check these)

- Every row is a program; the same major in two languages is two programs.
- The price filter works in one chosen currency at a time.
- Import never deletes; it adds and updates, shows errors before saving, and creates unknown
  universities.
- The PDF is capped at 1,000 rows.
- The portal page that exists today becomes "دفعات طلابي"; the new one is "أقساط الجامعات".
- Agent logos are set by staff; agents can't change their own logo yet.
- PDF language follows the language the user has the app in.

## Left to the builder

Exact layouts and wording, query shapes, PDF column widths, how preview results are cached
between preview and apply (re-parsing the uploaded file is fine), test data for the demo seed
(a few dozen programs at the four demo universities).
