# Solution Notes

## Design overview

```
Browser ─► Ledger.Web (MVC) ──HTTP/JSON──► Ledger.Api ──► Ledger.Core ──IAdjustmentRepository──► SqlAdjustmentRepository ─► SQL Server
            HomeController                 LedgerController   LedgerService                       (Dapper, in Ledger.Api)      dbo.Adjustments
            LedgerApiClient                Validation         BalanceCalculator                                                UX on ExternalAdjustmentId
```

- **Ledger.Core** holds the rules and has no infrastructure: `LedgerService` records adjustments idempotently and
  returns balances, `BalanceCalculator` is a pure function, and `IAdjustmentRepository` / `IClock` are the seams.
  That keeps the rules unit-testable in milliseconds.
- **Ledger.Api** is the only component that touches SQL. It owns HTTP concerns: validation, status codes, problem
  details, and money JSON formatting.
- **Ledger.Web** is just another API client. It goes over HTTP, so the ledger rules live in exactly one place.
- **Balance is always calculated from stored entries**: the sum of every adjustment with `occurredAt <= asOf`. There
  is no running total that could drift.
- **Tests**: unit tests use in-memory fakes. Integration tests run the real HTTP pipeline in-process
  (`WebApplicationFactory`) against a throwaway LocalDB database built from `db/schema.sql`.

## Key decisions & trade-offs
- **Dapper over EF Core.** Explicit SQL keeps the idempotency mechanism (unique index + duplicate-key handling)
  and the money/time column types visible and reviewable. It also runs unchanged on .NET Framework 4.8.
  *Cost:* hand-written mapping, and a schema script instead of migrations.
- **Money.** `decimal` end to end, `DECIMAL(19,2)` in SQL, passed to SQL with explicit precision and scale. Inputs
  with more than 2 fractional digits are **rejected, not rounded**. Rounding money silently is a bug. Amounts are
  always serialised with exactly 2 decimals (`MoneyJsonConverter`), so an empty balance is `0.00`, not `0`. Zero
  amounts are rejected; negative amounts and negative balances are allowed.
- **Time.** `occurredAt` must be ISO 8601 **with** an offset (`Z` or `±hh:mm`), because a local time with no zone is
  ambiguous. It is converted to UTC and stored as `DATETIME2(3)`. Dapper sends `DateTime` as the legacy `datetime`
  type by default (~3 ms rounding), so `DbType.DateTime2` is set explicitly. Values read back are marked as UTC.
  `asOf` comes from an injectable `IClock`. Timestamps more than 5 minutes in the future are rejected (clock-skew
  tolerance).
- **Balance computed in C#** from the customer's rows. It's a pure, well-tested function. *Cost:* every row for the
  customer is loaded. At scale I'd push it into SQL (`SUM ... WHERE OccurredAtUtc <= @asOf`, which the existing
  `IX_Adjustments_CustomerId` index already supports).
- **Idempotency semantics.** Same id with the same customer and amount is a retry: `200` with the original
  adjustment and `Idempotent-Replayed: true`. Same id with a different customer or amount is `409 Conflict`. The
  first write wins; reason, notes and occurredAt on a retry are ignored.
- **Errors** use RFC 9457 problem details. Validation reports every field error at once.
- **Case-insensitivity.** SQL Server's default collation is case-insensitive, so `adj-1` and `ADJ-1` are the same id.
  C# comparisons use `OrdinalIgnoreCase` to match, so the two layers never disagree.
- **Scope cuts.** No authentication or authorisation, no pagination beyond `take`, no viewer tests, and no
  migration runner. These are deliberate, to spend the timebox on correctness and proof (see *What I'd do with
  more time*).

## Task 2 — Duplicate submissions

### Root cause
Uniqueness of `externalAdjustmentId` was a rule the **application** tried to enforce, not something the
**database** guaranteed. The legacy pattern is check-then-act:

```
1. SELECT ... WHERE ExternalAdjustmentId = @id   -- "not found"
2. INSERT ...                                    -- so insert
```

Two requests for the same id (double-click, or a client retry after a timeout) can both run step 1 before either
runs step 2. Both see "not found" and both insert, and both return `200 OK`, which matches the ops log exactly.
Under `READ COMMITTED` nothing stops this: the SELECT takes no lock that outlives the statement, and with no unique
index there is nothing to reject the second INSERT. Anything that slows a request between the check and the insert
(load, lock waits, a slow downstream call) widens that window to seconds. If the legacy code had no check at all,
every retry is a duplicate, and the fix below covers that case too.

`LegacyCheckThenInsertRepository` (tests project) reproduces this pattern on the legacy schema (same table, no
unique index). It adds a 100 ms delay between check and insert so the race happens on every run instead of
occasionally.

### Fix and why it holds under concurrency
1. **`UX_Adjustments_ExternalAdjustmentId`, a unique index.** The database is now the single arbiter. SQL Server
   takes a key-range lock on the index key during the insert, so of two concurrent inserts for the same id one
   commits and the other waits and then fails with error 2601. This holds across threads, app instances and servers,
   which no in-process lock or `SemaphoreSlim` could do.
2. **Insert first, then handle the duplicate.** `SqlAdjustmentRepository.TryInsertAsync` never checks first. It inserts
   and turns 2601/2627 into "already exists". With no read-then-write window, there is no race.
3. **Replay, not error.** `LedgerService` reads back the winning row. If customer and amount match, it's a retry:
   `200 OK` with the *original* adjustment and `Idempotent-Replayed: true`, so the client gets the same answer
   however many times it asks. Reason, notes and occurredAt may differ on a retry (as in the sample `(retry)` event)
   and are ignored; the first write wins. If customer or amount differ, the caller reused an id for a different
   adjustment: `409 Conflict`, because silently ignoring that would hide a real error.

Different ids never touch the same index key, so normal throughput is unaffected
(`Concurrent_different_adjustments_are_all_persisted`).

**Tests** (`tests/Ledger.Tests/Integration`, real LocalDB, full HTTP pipeline in-process):
- `Concurrent_duplicate_submissions_persist_exactly_one_adjustment`: 20 identical POSTs released at the same moment
  by a gate. Asserts exactly 1 row, exactly one `201`, nineteen `200`s marked as replays, and a balance of 120.00.
  It passed on 10/10 repeated runs.
- `BEFORE_FIX_...` is the **same scenario method** run against the legacy schema and repository. It fails with
  `Expected: 1, Actual: 20`. It is skipped by default so the suite stays green. To see it fail:
  `$env:LEDGER_DEMO_BEFORE_FIX=1; dotnet test --filter "FullyQualifiedName~persist_exactly_one"`.
- The ops-log reproduction (retry 2 s later with a different reason), plus the 409 case and different ids running
  concurrently.

### Existing data that may already contain duplicates
**Assumption:** production already holds duplicate rows. Finance Ops has seen them, and nothing prevented them. So the
unique index **cannot simply be added**: `CREATE UNIQUE INDEX` fails with error 1505 (there's a test proving it). I also
assume legacy rows have the same columns as the new table, in particular a `RecordedAtUtc` or identity column to order by.

`db/migrations/001_dedupe_and_enforce_unique_external_id.sql` handles this:
- **Dry run by default.** It reports every row it would remove and the **balance impact per customer**, so Finance Ops
  can sign off before anything changes.
- **Keeps the first-recorded row** per id (`RecordedAtUtc`, then `Id`), the same "first write wins" rule as the API.
- **Moves, never deletes.** Later rows go to `dbo.AdjustmentDuplicatesQuarantine` with the id of the row that was
  kept, so the change can be audited and reversed.
- **Classifies** each moved row as `RETRY` (same customer and amount: a true double-submit, safe to discard) or
  `CONFLICT` (same id, different customer or amount: a different adjustment that reused an id. It needs human review
  and re-entry under a new id if genuine).
- **Is atomic and race-free.** One transaction, with `TABLOCKX` held from analysis until the index exists, so no new
  duplicate can be inserted in between. Running it again does nothing.

Removing duplicates **lowers some customers' balances**. That is intended, because it reverses double-applied credits,
but it is a business-visible change. That's why the script defaults to a report and doesn't fix silently. The
read path is also tolerant: `GetByExternalIdAsync` uses `TOP (1) ... ORDER BY Id`, so the API behaves sensibly even if
it is deployed before the cleanup has run.

Rollout order: deploy the code (safe on dirty data) → dry run → sign-off → apply the migration (creates the index) →
from then on the database guarantees uniqueness.

## Task 3 — Ops viewer
- **One controller, one view, one typed `HttpClient`** (`LedgerApiClient`). The viewer goes through the API over HTTP
  and has no reference to `Ledger.Core` or the database. The API stays the single owner of ledger rules.
- **GET form**, so a lookup is a bookmarkable, shareable URL (`/?customerId=C00123`). The page is read-only, so GET is
  correct.
- The balance and recent-adjustments calls run **in parallel**.
- **Failures shown to the user, not as a stack trace.** If the API is down: "not reachable at …, is it running?". On a
  timeout (10 s): retry message. For a 400, the API's own validation messages are shown.
- Money and times are formatted with the **invariant culture**, always `1,234.50` and `UTC`, whatever the server
  locale. This matters on a machine with a comma decimal separator; my own tests failed once because of it.
- Light JS only: the submit button is disabled with a "Loading…" label, to stop double submits.

Found while testing the viewer: a customer ID containing `/` (sent as `%2F`) reached the API still encoded,
because Kestrel doesn't decode `%2F` in paths. The balance was then calculated for the wrong ID. Customer IDs are
route segments, so the API now restricts them to `[A-Za-z0-9._-]`. I'm assuming real IDs look like `C00123`.

## Running on .NET Framework 4.8
The domain and data layers move almost unchanged. Retarget `Ledger.Core` to `netstandard2.0`. Dapper and
Microsoft.Data.SqlClient both support 4.8, and the SQL (unique index, insert-and-catch, migration) is identical, so
the duplicate fix carries over as-is. The **hosting layer** is what changes, because ASP.NET Core does not run on
4.8:
- The API controllers move to ASP.NET Web API 2 (`ApiController`, `IHttpActionResult`).
- The viewer moves to ASP.NET MVC 5.
- `Program.cs` DI and configuration move to `Global.asax`/OWIN with a container such as Autofac, and to `web.config`
  instead of `appsettings.json`.
- System.Text.Json (and the money converter) is replaced by Newtonsoft.Json with an equivalent converter.
- `HttpClientFactory` is replaced by a long-lived shared `HttpClient`.
- Newer C# features used here (records, primary constructors, raw string literals, `[GeneratedRegex]`) need
  rewriting, or an explicit `LangVersion` plus polyfills.
- In tests, `WebApplicationFactory` becomes OWIN `TestServer` or a self-hosted instance.

## What I'd do with more time
- **Authentication and authorisation** on the API. It's internal, but it is still financial data.
- **Balance in SQL**, or a periodic balance snapshot, for customers with long histories.
- **Store the full original response** per idempotency key, so a replay returns identical headers and body, not
  just the same adjustment.
- **Viewer tests** in a separate `Ledger.Web.Tests` project. Both apps have a top-level `Program`, which clashes in
  one test project.
- **Observability**: structured logs and metrics for replays and conflicts, which directly show client retry
  problems.
- **Pagination** and date-range filters on the adjustments endpoint.
- **A migration runner** (e.g. DbUp) instead of running `sqlcmd` by hand.
- **Testcontainers** so the integration tests run in CI without LocalDB.
- **Configurable conflict policy**, e.g. whether a retry with a corrected reason should update the row or be ignored.
  That's a decision for Finance Ops.

## How I used AI

I used Claude Code (Anthropic's AI coding assistant) as a guide and sounding board, while I drove the work:
running and testing the application, tracing the code, and deciding how it should behave. When I was unsure about
something, I asked the AI to explain it and then checked the answer myself in the code or by running the app.

**How I used it:**
- **Understanding the request flow.** I asked the AI to walk me through the POST from the controller to the
  database, then stepped through it myself in Rider to confirm each layer.
- **Checking my understanding of the business rules.** I described how I thought retries, conflicts and idempotency
  worked and asked the AI to confirm or correct me.
- **Getting unblocked when running the app.** I asked for help when the viewer and API weren't behaving as I
  expected.
- **Verifying, not trusting.** I tested every behaviour myself. I sent requests through Rider's `.http` file to see
  the 201, 200 and 409 responses, and ran the full test suite against LocalDB, including the test that sends 20
  simultaneous duplicates and checks that exactly one row is saved.
- **Writing my own comments.** I removed the code comments and rewrote them in my own words, to make sure I could
  explain every part of the code.

**Example prompts I used:**
- *"Walk me through the POST code from controller to database."*
- *"If an adjustment comes in and the customer ID isn't in the database, do we create a new record, or do we just
  add to their balance?"*
- *"So a retry is when the external ID and amount are the same?"*
- *"When do we return a conflict?"*
- *"Is idempotency in the POST handled by SQL Server because we made the external ID unique?"*
- *"Why do we have three GET endpoints if the frontend only takes a customer ID?"*
- *"I've started the project in Rider. Why isn't it running?"*
