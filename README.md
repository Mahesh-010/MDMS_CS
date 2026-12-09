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

Recent Phase 2 work adds persisted notification read actions and account notification preferences, self-service profile updates, server-side meter filtering/paging/allow-listed sorting, scoped CSV export and transactional bulk deactivation, customer CSV preview/commit with row validation and setup emails, consumption CSV/PDF downloads, and an Enterprise map with API-derived counts. SMS/email preferences are saved, but delivery is not configured.

Phase 2 - Behaviour and access is in progress. The project includes ASP.NET Core Identity with JWT login/logout, password reset and account setup, role- and zone-scoped APIs, provisioning, activation, audit records, zone settings, saved profile and notification preferences, persisted notification APIs/UI, server-side meter queries, meter export/bulk deactivation, customer CSV import, report exports, and an Enterprise map. Remaining work: meter CSV import, paging/editing for all administrative tables, richer period-based analytics, dynamic shared unread counts, and production-database migration verification. Public registration is disabled. End-user bills and meter readings still include preview data.

## Razor Pages frontend

The `Frontend/MDMS.Web` Razor Pages app contains shared navigation and End-user, Zone Admin, and Enterprise Admin areas. Zone Admins can add meters, edit meter addresses, change meter statuses, view zone customers and their meters, activate/deactivate customer accounts, resolve alerts, and save per-zone settings. Meter and customer data is scoped to the signed-in Zone Admin's zone. Enterprise Admins can choose a zone when saving zone settings. Email and SMS choices are stored as preferences only; delivery is not configured. End-user bills and meter data still use preview data. The UI defaults to Indian English (`en-IN`) and INR formatting.

Graphical icons use the shared `lucide-icon` Razor Tag Helper in `Frontend/MDMS.Web/TagHelpers/LucideIconTagHelper.cs`. It renders inline SVGs from the Lucide static v1.89.0 icon set, so icons do not require a separate client-side library or network request. The Lucide license is in `Frontend/MDMS.Web/LICENSES/Lucide.txt`.

Run the web frontend from the repository root with:

```powershell
dotnet run --project Frontend\MDMS.Web\MDMS.Web.csproj
```

The login page supports provisioned End-user, Zone Admin, and Enterprise Admin accounts. Public registration is disabled: Enterprise Admins provision Zone Admins, and Zone Admins provision End-users. The API validates the selected login account type against the stored role. Set `Api:BaseUrl` (or the `Api__BaseUrl` environment variable) if the API is not listening at `http://localhost:5235/`.
## API and Neon PostgreSQL setup

The API uses PostgreSQL through EF Core/Npgsql and JWT bearer authentication. From the repository root, `neon deploy` pulls the linked Neon branch's `DATABASE_URL` (pooled) and `DATABASE_URL_UNPOOLED` (direct) into `.env.local`, or `.env` if that file already exists. The API reads these variables from the process environment or either local env file, converts the PostgreSQL URIs to Npgsql connection strings, uses the pooled URL for application requests, and uses the direct URL for EF migrations. Both env files are git-ignored.

Explicit `ConnectionStrings:MDMS` and `ConnectionStrings:MDMS_Migrations` settings take precedence over the Neon URLs. Set JWT and optional bootstrap-admin secrets with .NET User Secrets (never commit these values):

```powershell
$api = "Backend\MDMS.API\MDMS.API.csproj"
dotnet user-secrets set "Jwt:SigningKey" "<random secret of at least 32 bytes>" --project $api
dotnet user-secrets set "BootstrapAdmin:Email" "admin@example.in" --project $api
dotnet user-secrets set "BootstrapAdmin:Password" "<strong password of at least 12 characters>" --project $api
```

For manual connection-string configuration, store the Npgsql strings in `ConnectionStrings:MDMS` and (optionally) `ConnectionStrings:MDMS_Migrations` using User Secrets. Set `BootstrapAdmin:FullName` optionally. On startup, the API applies EF migrations and creates the configured Enterprise Admin account only if that email is not already present. The password is stored as a password hash. Enterprise Admin manages zones and provisions Zone Admin accounts; Zone Admin accounts must be assigned to an active zone. Zone Admins provision End-users in their assigned zone. New accounts receive a single-use setup link by email instead of a reusable password. There are no built-in credentials or checked-in database secrets.

To populate a development database with fictional records for Mangalore, Udupi, Surathkal, and Mulki, opt in with User Secrets. This creates four Zone Admin accounts, 100 meters per zone, customer accounts, 12 months of readings, bills, and alerts. The configured password is required and stored only as a local secret. Generated customer email addresses use the reserved example.com domain. The import is repeat-safe:

```powershell
dotnet user-secrets set "SampleData:Enabled" "true" --project $api
dotnet user-secrets set "SampleData:CustomerPassword" "<unique password of at least 12 characters>" --project $api
```

The generated customer and Zone Admin accounts use the configured password. Remove `SampleData:Enabled` when you no longer want the API to check the imported records at startup.

Run the API from the repository root:

```powershell
dotnet run --project Backend\MDMS.API\MDMS.API.csproj
```

Password recovery uses a one-time token stored as a SHA-256 hash and expires after 30 minutes. Configure an SMTP relay and the public Razor reset-page URL with User Secrets or environment variables; never commit SMTP credentials:

```powershell
$api = "Backend\MDMS.API\MDMS.API.csproj"
dotnet user-secrets set "Smtp:Host" "<smtp-host>" --project $api
dotnet user-secrets set "Smtp:Port" "587" --project $api
dotnet user-secrets set "Smtp:UseSsl" "false" --project $api
dotnet user-secrets set "Smtp:Username" "<smtp-username>" --project $api
dotnet user-secrets set "Smtp:Password" "<smtp-password>" --project $api
dotnet user-secrets set "Smtp:FromEmail" "<verified-sender-address>" --project $api
dotnet user-secrets set "Smtp:FromName" "Meterwise" --project $api
dotnet user-secrets set "PasswordReset:ResetPageUrl" "https://<public-web-host>/Auth/ResetPassword" --project $api
```

For a local SMTP test relay that does not require authentication, omit the username and password and configure its host/port. The forgot-password endpoint always returns the same accepted response for existing and unknown accounts; requests are rate limited to five per IP per 15 minutes. Email delivery runs in a background queue; SMTP failures are logged and do not reveal whether the account exists.

`POST /api/auth/login` accepts `email`, `password`, and one of `EndUser`, `ZoneAdmin`, or `EnterpriseAdmin`; the selected role must match the stored account. Public registration is disabled. `GET /api/auth/me` returns the authenticated account identity. Enterprise-wide user activation, zone, and audit-log management require Enterprise Admin; Zone Admin customer creation and activation are restricted to the assigned zone. New customer and Zone Admin accounts are setup-pending until their emailed, single-use setup link is completed. Meter, alert, customer, and report endpoints require Zone Admin or Enterprise Admin, and Zone Admin requests are scoped to their assigned zone. Monthly usage is scoped to the authenticated user, zone, or organization. Bill and meter-reading endpoints enforce the requesting account's role and ownership/zone scope. The API health check is available at `/health`.

The API includes `POST /api/auth/forgot-password` and `POST /api/auth/reset-password` for email recovery; `GET/POST /api/users` (Enterprise Admin creates Zone Admins), `PATCH /api/users/{id}/status`, `PATCH /api/users/{id}/password` (Enterprise Admin only; admin password resets are audit logged and stored as hashes), `GET/POST /api/zone-customers` (Zone Admin creates customers in their assigned zone), `PATCH /api/zone-customers/{id}/status`, `GET/POST/PUT/DELETE /api/zones`, `GET/POST /api/meters`, `GET/PUT/DELETE /api/meters/{id}`, `PATCH /api/meters/{id}/status`, `GET /api/meters/{id}/readings`, `GET /api/bills`, `GET /api/alerts`, `PATCH /api/alerts/{id}/status`, `GET/PUT /api/zone-settings`, `GET /api/audit-logs`, `GET /api/reports/summary`, `GET /api/reports/usage?months=6|12`, `GET /api/reports/trend` (period `day|week|month|year`, optional `from`, `to`, and `meterId`; Zone Admin readings are scoped to the assigned zone), `GET /api/reports/zone-comparison` (Enterprise Admin), and `GET /api/reports/user-status` (Enterprise Admin). Deletes deactivate zones/meters rather than removing historical records.

Analytics are aggregated from stored meter readings and account records. The user-status chart counts accounts created before January 1 following the selected year and splits them by their current `IsActive` value; it is a current-state view, not a historical snapshot. Zone comparison uses daily buckets for a week, the trailing 12 calendar months for a month, and the anchor calendar year for a year. Trend requests reject inverted, future-ending, or greater-than-365-day date ranges. Consumption PDF exports include the report title, selected period, UTC generation time, and the applicable zone or meter context.

Zone Admin CSV imports use `POST /api/imports/customers/preview` and `POST /api/imports/meters/preview`. Preview rows and their validation results are persisted in `ImportJobs`; commit requires the matching preview ID and the exact same CSV. Imports follow an all-or-nothing policy: the API revalidates every row inside a serializable transaction, and saves none if any row is invalid. Meter zone assignment always comes from the Zone Admin's JWT; a supplied optional `zone` CSV column is accepted only when it matches the assigned zone ID or code. Invalid rows can be downloaded from `GET /api/imports/{previewId}/errors.csv`.

The repository pins the EF command-line tool. Restore it from the repository root before using EF commands:

ASP.NET Core Identity uses the existing `Users` table and `AppUser` model, adds the three application roles and membership tables, and backfills username/normalized-email/security metadata without changing existing `PasswordHash` values. The existing ASP.NET Identity password hasher remains compatible; JWT stays the API authentication scheme. On startup, Identity roles and memberships are reconciled from the existing `UserRole` column. Account deactivation/reactivation, logout, password change and reset increment the token version so previously issued JWTs remain revoked.

```powershell
dotnet tool restore
```

Update the database with:

```powershell
dotnet ef database update --project Backend\MDMS.Infrastructure\MDMS.Infrastructure.csproj --startup-project Backend\MDMS.API\MDMS.API.csproj
```

## Phase 3 messaging and Docker Compose

Bulk meter commands are stored as queued `MeterCommand` records, published to RabbitMQ, and processed by `MDMS.Worker`. The worker updates each command through `Processing` to `Completed`; failed messages are acknowledged without retry after logging. The API publishes to `mdms.meter-commands`.

Run the complete local stack with Docker Compose:

```powershell
docker compose up --build
```

The web app is available at `http://localhost:5081`, the API at `http://localhost:5235`, and RabbitMQ management at `http://localhost:15672` using `guest` / `guest`. Compose uses development-only PostgreSQL and JWT values; replace them before any shared deployment.

Phase 3 endpoints include `POST /api/bills/{id}/payments/mock`, `GET /api/bills/{id}/payments`, `POST /api/alerts/high-consumption/evaluate`, `POST /api/meters/bulk-commands` (Ping Meter or Request Latest Reading), `GET /api/meters/bulk-commands/{requestId}`, and `GET /api/meters/commands/{commandId}`.
