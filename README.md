# Everest ERP

Internal management system for **Everest Education**, a student-services company that places students in universities and works with a network of agents.

## Stack

| Part | Tech | Folder |
|---|---|---|
| Backend | ASP.NET Core Web API (.NET 10), EF Core + Npgsql | [`backend/`](backend) |
| Frontend | React 19 + TypeScript + Vite, React Router, i18next | [`frontend/`](frontend) |
| Database | PostgreSQL 17 | [`docker-compose.yml`](docker-compose.yml) |
| Hosting | Hostinger VPS | — |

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

`Everest.Infrastructure.Tests` runs against a real PostgreSQL. Start it first with `docker compose up -d`. The tests create and drop their own `everest_test` database. To point them at another server, set `EVEREST_TEST_DATABASE`.

```bash
cd frontend && npm run lint && npm test && npm run build
```

CI runs the same checks on every push and pull request (`.github/workflows/ci.yml`).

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
