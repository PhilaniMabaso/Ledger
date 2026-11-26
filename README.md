# Customer Credit Ledger

A minimal credit ledger: a Web API for recording credit/debit adjustments and querying balances,
an MVC ops viewer, and a fix for duplicate submissions.

## Projects

| Project | Purpose |
|---|---|
| `src/Ledger.Core` | Domain model, validation, balance calculation, abstractions (no infrastructure) |
| `src/Ledger.Api` | ASP.NET Core Web API + Dapper/SQL Server repository |
| `src/Ledger.Web` | ASP.NET Core MVC read-only ops viewer (calls the API over HTTP) |
| `tests/Ledger.Tests` | xUnit unit tests + SQL Server concurrency/integration tests |
| `db/schema.sql` | Idempotent database schema (new installs) |
| `db/migrations/` | Upgrade script for existing databases that already contain duplicates |

## Prerequisites

- .NET SDK 10
- SQL Server LocalDB (installed with Visual Studio, or the SQL Server Express LocalDB installer)
- `sqlcmd` (optional, for applying the schema from the command line)

## Run locally

```powershell
# 1. Create the database
sqllocaldb start MSSQLLocalDB
sqlcmd -S "(localdb)\MSSQLLocalDB" -i db\schema.sql

# 2. Start the API (http://localhost:5219)
dotnet run --project src/Ledger.Api --launch-profile http

# 3. In another terminal, start the viewer (http://localhost:5169)
dotnet run --project src/Ledger.Web --launch-profile http
```

Connection string: `src/Ledger.Api/appsettings.json` → `ConnectionStrings:Ledger`.
Viewer → API address: `src/Ledger.Web/appsettings.json` → `LedgerApi:BaseUrl`.

## Tests

```powershell
dotnet test                                                   # everything
dotnet test --filter "Category!=Integration"                  # unit tests only (no database needed)
dotnet test --filter "Category=Integration"                   # LocalDB tests
```

Integration tests need LocalDB. Each test class creates its own `LedgerTests_<guid>` database from
`db/schema.sql` and drops it afterwards.

**See the duplicate bug before the fix.** This test is skipped by default because it is expected to fail:

```powershell
$env:LEDGER_DEMO_BEFORE_FIX = "1"
dotnet test --filter "FullyQualifiedName~persist_exactly_one"
# BEFORE_FIX_... fails: Expected 1, Actual 20.  The fixed version passes.
Remove-Item Env:LEDGER_DEMO_BEFORE_FIX
```

## Upgrading an existing database that contains duplicates

```powershell
# Dry run: reports duplicates and per-customer balance impact, changes nothing
sqlcmd -S "(localdb)\MSSQLLocalDB" -d LedgerDb -i db\migrations\001_dedupe_and_enforce_unique_external_id.sql
# Apply: edit the script to set @DryRun = 0, then run it again
```

See SOLUTION.md for the policy.

## API

| Method & path | Responses |
|---|---|
| `POST /ledger/adjustments` | `201` created · `200` same adjustment already recorded (header `Idempotent-Replayed: true`, original returned) · `400` validation errors · `409` id already used for a different customer/amount |
| `GET /ledger/adjustments/{externalAdjustmentId}` | `200` · `404` |
| `GET /ledger/customers/{customerId}/balance` | `200` `{ customerId, balance, asOf }`. A customer with no history gets `0.00` |
| `GET /ledger/customers/{customerId}/adjustments?take=20` | `200` newest first by `occurredAt` (take 1–100) |

Amounts are JSON numbers with exactly 2 decimals. All times are ISO 8601 UTC. `occurredAt` must carry an offset (`Z` or `±hh:mm`).
Errors use RFC 9457 problem details. OpenAPI document (Development only): `http://localhost:5219/openapi/v1.json`.
Sample requests are in `src/Ledger.Api/Ledger.Api.http`.

## Ops viewer

Open `http://localhost:5169`, enter a customer ID, and the page shows the balance and the 10 most recent adjustments.
You can link straight to a customer: `http://localhost:5169/?customerId=C00123`.
