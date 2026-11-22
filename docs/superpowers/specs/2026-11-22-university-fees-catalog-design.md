# University fees catalog — design

Status: draft for approval · 2026-11-22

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

## Anti-goals

- Agents must never see internal notes. Staff-only fields stay out of the portal API and the PDF.
- An import must never silently delete or overwrite programs the file doesn't mention.
- Closed programs must not look open in the PDF a student receives.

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

New table `programs` (entity `Program`, in `Everest.Domain/Universities`):

| Field | Notes |
|---|---|
| `university_id` | FK → universities (restrict delete) |
| `name` | major, e.g. "Dentistry" (required, ≤200) |
| `degree` | enum: `Associate`, `Bachelor`, `Master`, `PhD` |
| `language` | enum: `Turkish`, `English`, `Arabic`, `German`, `French`, `Russian`, `Other` |
| `duration_years` | decimal(3,1), optional (e.g. 4, 1.5) |
| `annual_fee` amount + currency | required, > 0, USD/EUR/TRY |
| `discounted_fee` amount | optional, same currency, < annual fee |
| `thesis` | nullable bool: only for Master (thesis / non-thesis); null otherwise |
| `distance` | bool (online / distance learning) |
| `evening` | bool (evening classes, "ikinci öğretim") |
| `is_open` | bool: open for applications now (the screenshot's "Status") |
| `academic_year` | text, e.g. "2026-2027", optional |
| `notes` | staff only, ≤2000 |

A program's **identity** for imports is (university, name, degree, language, thesis, distance,
evening): the same major taught in English and in Turkish are two programs. Unique index on that
key (case-insensitive name).

"Effective fee" = discounted fee if set, else annual fee. Price filters and sorting use it.

## Filters (portal and staff)

Degree, language, university, major (name search), **keyword**, country, city, status (open/closed/all),
price range (from–to, **in one chosen currency**; programs in other currencies are left out while a
range is set), thesis (thesis / non-thesis / both), distance (yes/no/both), evening (yes/no/both),
plus a free-text search box. Dropdown choices come from the data (only values that exist).

**Keyword** (the reference screenshot's "Key"): words taken automatically from major names
("Public Relations" → "Public", "Relations"). The list holds every word that appears in at least
3 program names, ignoring short and common words (and, of, the, in, for, &, ve, ile…), sorted by
how many programs use it. Picking a keyword shows the programs whose name contains it. Nobody
maintains this list; it grows with the catalog.
Results are paged on the server (50 per page) and sorted by university, then major.

Agents see closed programs with a "مسكّر" pill; the filter defaults to "open only".

## PDF

`GET /api/programs/pdf?<same filters>&lang=ar|en|tr` returns `application/pdf`
(`Content-Disposition: attachment; filename="everest-fees-2026-11-22.pdf"`).

- Header: Everest Education logo/name, title "University fees", date, and a line listing the
  filters applied.
- Table: university (city), major, degree, language, duration, annual fee, discounted fee,
  open/closed. Arabic is right-to-left.
- At most 1,000 rows; above that the API answers 400 with code `too_many_rows` and the page asks
  the user to narrow the filters.
- Generated on the server with **QuestPDF** (handles Arabic shaping and RTL). Font bundled in the
  repo (IBM Plex Sans Arabic, OFL licence), so output is the same in Docker.

## Excel import

- `GET /api/programs/template.xlsx`: one sheet, header row with the columns below, one example
  row, and a second sheet listing allowed values. Library: **ClosedXML** (MIT).
- Columns: University, Country, City, Major, Degree, Language, Duration (years), Annual fee,
  Discounted fee, Currency, Thesis (Yes/No/empty), Distance (Yes/No), Evening (Yes/No),
  Open (Yes/No), Academic year. Degree/Language/Yes/No accept English, Arabic and Turkish words.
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
  button opening a dialog like the reference screenshot, chips showing active filters, the
  table, paging, and "Download PDF".
- **Portal → "دفعات طلابي"**: the current installments page, renamed.
- **Staff → "البرامج والأقساط"** under Management: the same list and filters plus add / edit /
  delete, "Download template", "Import Excel" (upload → preview table with new/updated/errors →
  "Apply").
- Arabic, English, Turkish translations; works on a 375 px phone.

## Left to the builder

Exact layouts and wording, query shapes, PDF column widths, how preview results are cached
between preview and apply (re-parsing the uploaded file is fine), test data for the demo seed
(a few dozen programs at the four demo universities).
