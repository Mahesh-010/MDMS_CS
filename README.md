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

Phase 1 – Initial Development.

## Razor Pages frontend

The `Frontend/MDMS.Web` Razor Pages app contains shared navigation and End-user and Zone Admin areas. The End-user area includes the dashboard, bills, bill details, meter data, notifications, profile/settings, authentication-flow, and error pages. The Zone Admin area includes its dashboard, meter management/details, customer management, reports, alerts, and settings. The UI defaults to Indian English (`en-IN`) and INR formatting. It uses clearly labeled in-memory preview data; authentication, payments, edits, and settings updates are not persisted until backend services are integrated.

Run the web frontend from the repository root with:

```powershell
dotnet run --project Frontend\MDMS.Web\MDMS.Web.csproj
```
