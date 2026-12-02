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

Phase 1 – Initial Development. The End-user and Zone Admin areas are available as India-localized previews. The .NET API, JWT authentication, and PostgreSQL persistence are implemented; the web login and remaining administrative workflows are being integrated.

## Razor Pages frontend

The `Frontend/MDMS.Web` Razor Pages app contains shared navigation and End-user and Zone Admin areas. The End-user area includes the dashboard, bills, bill details, meter data, notifications, profile/settings, authentication-flow, and error pages. The Zone Admin area includes its dashboard, meter management/details, customer management, reports, alerts, and settings. The UI defaults to Indian English (`en-IN`) and INR formatting. It uses clearly labeled in-memory preview data; authentication, payments, edits, and settings updates are not persisted until backend services are integrated.

Run the web frontend from the repository root with:

```powershell
dotnet run --project Frontend\MDMS.Web\MDMS.Web.csproj
```
## API and Neon PostgreSQL setup

The API uses PostgreSQL through EF Core/Npgsql and JWT bearer authentication. Create a Neon database, copy its ADO.NET connection string, then store the connection string and secrets with .NET User Secrets (never commit these values):

```powershell
$api = "Backend\MDMS.API\MDMS.API.csproj"
dotnet user-secrets set "ConnectionStrings:MDMS" "<Neon ADO.NET connection string>" --project $api
dotnet user-secrets set "Jwt:SigningKey" "<random secret of at least 32 bytes>" --project $api
dotnet user-secrets set "BootstrapAdmin:Email" "admin@example.in" --project $api
dotnet user-secrets set "BootstrapAdmin:Password" "<strong password of at least 12 characters>" --project $api
```

Set `BootstrapAdmin:FullName` optionally. On startup, the API applies EF migrations and creates the configured Enterprise Admin account only if that email is not already present. The password is stored as a password hash. The initial administrator can provision End-user and Zone Admin accounts with `POST /api/users`; Zone Admin accounts must be assigned to an active zone. There are no built-in credentials or checked-in database secrets.

Run the API from the repository root:

```powershell
dotnet run --project Backend\MDMS.API\MDMS.API.csproj
```

`POST /api/auth/login` accepts `email`, `password`, and one of `EndUser`, `ZoneAdmin`, or `EnterpriseAdmin`; the selected role must match the stored account. It returns a signed JWT. User management endpoints require the Enterprise Admin role. The API health check is available at `/health`.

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
