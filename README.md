# MDMS – Meter Data Management System

## Project Overview

MDMS is a web-based Meter Data Management System designed to manage smart electricity meters, customer consumption, billing information, alerts and administrative operations.

## Technology Stack

**Frontend**

- ASP.NET Core Razor Pages
- Bootstrap
- JavaScript
- Chart.js

**Backend**

- ASP.NET Core Web API
- C#
- Clean Architecture

**Database**

- PostgreSQL
- Entity Framework Core
- Npgsql

## Architecture

- MDMS.Web – Frontend Razor Pages application.
- MDMS.API – REST API.
- MDMS.Domain – Core entities and business rules.
- MDMS.Application – DTOs, interfaces and application logic.
- MDMS.Infrastructure – Database access and repositories.
- MDMS.Tests – Automated testing.

## User Roles

1. End-user
2. Zone Admin
3. Enterprise Admin

## Phase 1 Scope

- Three role-based application areas.
- PostgreSQL database and seed data.
- Read-only API integration.
- Reusable UI components.
- Dashboard charts, tables and reports.

## Project Status

Phase 1 – Initial Development. The End-user and Zone Admin areas are available as India-localized previews. The .NET API, JWT authentication, PostgreSQL persistence, and Razor login are implemented. The login exchanges the selected role for an API JWT and stores it in a protected HttpOnly cookie until the token expires. Enterprise Admin has a role-protected account directory and provisioning page. Neon PostgreSQL connectivity and EF migration startup have been verified; meter, billing, alert, and report screens still use preview data.

## Razor Pages frontend

The `Frontend/MDMS.Web` Razor Pages app contains shared navigation and End-user, Zone Admin, and Enterprise Admin areas. The Enterprise Admin user directory is connected to the API. End-user bills and meter data, plus Zone Admin meter/customer/report/alert screens, use preview data. The UI defaults to Indian English (`en-IN`) and INR formatting. Bill payments, meter changes, and settings updates are not persisted through the preview screens.

Run the web frontend from the repository root with:

```powershell
dotnet run --project Frontend\MDMS.Web\MDMS.Web.csproj
```

The login page offers End-user, Zone Admin, and Enterprise Admin account types. The API validates the selected account type against the stored role. Set `Api:BaseUrl` (or the `Api__BaseUrl` environment variable) if the API is not listening at `http://localhost:5235/`.
## API and Neon PostgreSQL setup

The API uses PostgreSQL through EF Core/Npgsql and JWT bearer authentication. From the repository root, `neon deploy` pulls the linked Neon branch's `DATABASE_URL` (pooled) and `DATABASE_URL_UNPOOLED` (direct) into `.env.local`, or `.env` if that file already exists. The API reads these variables from the process environment or either local env file, converts the PostgreSQL URIs to Npgsql connection strings, uses the pooled URL for application requests, and uses the direct URL for EF migrations. Both env files are git-ignored.

Explicit `ConnectionStrings:MDMS` and `ConnectionStrings:MDMS_Migrations` settings take precedence over the Neon URLs. Set JWT and optional bootstrap-admin secrets with .NET User Secrets (never commit these values):

```powershell
$api = "Backend\MDMS.API\MDMS.API.csproj"
dotnet user-secrets set "Jwt:SigningKey" "<random secret of at least 32 bytes>" --project $api
dotnet user-secrets set "BootstrapAdmin:Email" "admin@example.in" --project $api
dotnet user-secrets set "BootstrapAdmin:Password" "<strong password of at least 12 characters>" --project $api
```

For manual connection-string configuration, store the Npgsql strings in `ConnectionStrings:MDMS` and (optionally) `ConnectionStrings:MDMS_Migrations` using User Secrets. Set `BootstrapAdmin:FullName` optionally. On startup, the API applies EF migrations and creates the configured Enterprise Admin account only if that email is not already present. The password is stored as a password hash. Enterprise Admin can manage zones and provision End-user or Zone Admin accounts; Zone Admin accounts must be assigned to an active zone. There are no built-in credentials or checked-in database secrets.

Run the API from the repository root:

```powershell
dotnet run --project Backend\MDMS.API\MDMS.API.csproj
```

`POST /api/auth/login` accepts `email`, `password`, and one of `EndUser`, `ZoneAdmin`, or `EnterpriseAdmin`; the selected role must match the stored account. It returns a signed JWT with its expiry. User and zone management require Enterprise Admin. Meter, alert, and report endpoints require Zone Admin or Enterprise Admin, and Zone Admin requests are scoped to their assigned zone. Bill and meter-reading endpoints enforce the requesting account's role and ownership/zone scope. The API health check is available at `/health`.

The API includes `GET/POST /api/users`, `GET/POST/PUT/DELETE /api/zones`, `GET/POST /api/meters`, `GET/PUT/DELETE /api/meters/{id}`, `GET /api/meters/{id}/readings`, `GET /api/bills`, `GET /api/alerts`, `PATCH /api/alerts/{id}/status`, and `GET /api/reports/summary`. Deletes deactivate zones/meters rather than removing historical records.

The repository pins the EF command-line tool. Restore it from the repository root before using EF commands:

```powershell
dotnet tool restore
```

Update the database with:

```powershell
dotnet ef database update --project Backend\MDMS.Infrastructure\MDMS.Infrastructure.csproj --startup-project Backend\MDMS.API\MDMS.API.csproj
```

## Team branches

- `feature/end-user-portal` — shared UI and End-user pages (Member 1).
- `feature/data-platform` — domain entities, EF Core/PostgreSQL, migrations, password hashing, and JWT login (Member 2).
- `feature/zone-operations` — Zone Admin screens and remaining administrative/API work (Member 3).
