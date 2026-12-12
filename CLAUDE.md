# CarRental — CLAUDE.md

Car rental management web app (MVP). Arabic (default, RTL) + English. One deployment per client, single branch.

## Read first, in this order
1. `docs/decisions.md` — settled decisions (D-numbers). Do not contradict them.
2. `docs/Instructions.md` — scope, entities, lifecycle, roles, conventions.
3. `docs/progress.md` — what is done / in progress / pending, per session.

## Stack
- .NET 10 LTS, pinned in `global.json` (D1). Blazor Web App: Static SSR for public pages except `/book`; Interactive Server for `/book`, the admin area and the customer account area (D1)
- EF Core + SQL Server, ASP.NET Core Identity (role-based)
- Solution: `src/CarRental.Core` (class library: ALL business logic + `AppDbContext`), `src/CarRental.Web` (UI + integrations), `src/BlazorKit` (reusable components, no reference to the app, D65), `tests/CarRental.Core.Tests` (business rules), `tests/CarRental.Web.Tests` (page flows with `WebApplicationFactory`, D37)

## Non-negotiable rules
- Business logic lives in `CarRental.Core` only, in feature folders (`Fleet/`, `Bookings/`, `Billing/`, ...). `CarRental.Web` has UI, Controllers for external callers, and implementations of the Core interfaces.
- Services get a short-lived context per operation from `IDbContextFactory<AppDbContext>` (D46): constructor injection with a `private readonly IDbContextFactory<AppDbContext> _contextFactory` field (no primary constructors) and `await using var db = await _contextFactory.CreateDbContextAsync;`. A composite operation opens one context and passes it to internal methods. Never inject `AppDbContext` directly into components or services used from Blazor. **No repositories, no MediatR, no CQRS, no microservices.**
- DTOs live next to their feature code (no `Dtos` folders) and their names end with `Dto` (`CarListDto`, `BookingCreateDto`).
- **Controllers only for external callers and file downloads** (payment webhook, future integrations; private files, report CSV exports; D5). Blazor components call services directly.
- **Soft delete only.** Never call a physical delete on business data. Unique indexes must be filtered on `IsDeleted = 0`.
- Role-based authorization (`Admin`, `Operations`, `Accountant`, `Reception`, `Customer`). Sensitive operations are also checked inside the service, not only in the UI.
- Expected failures return `Result` / `Result<T>`; exceptions are for real errors.
- Validation: DataAnnotations on Dtos for shape; business rules inside services.
- Every user-visible string goes through `IStringLocalizer` (ar + en). No hardcoded Arabic or English in `.razor` files.
- All UI follows `docs/ui-guidelines.md` (Tailwind CSS + daisyUI, logical utilities only, one status-colour map).
- Date-times are `DateTimeOffset` stored as UTC (offset 0); convert only through the `IClock` helper using the `TimeZoneId` setting (default Africa/Cairo); never use `DateTime.Now` or `ToLocalTime` (D52). Money is `decimal(18,2)`, currency EGP.
- Anything configurable per client (prices, fees, deposit, tax, driver fee, confirmation mode, language switcher) is read from settings, never hardcoded.
- Booking overlap protection: transaction + row lock (single helper, see D31) + overlap check that includes the turnaround buffer, covered by a concurrency test. Extension and reassign use the same check. A car must also be active and not OutOfService; an overdue PickedUp booking occupies the car until now; damage at return opens a maintenance record (D31).
- The security deposit is held money: collected by staff at pickup, never online, never part of invoice totals or tax (D40, D23). Online payments are `Advance` or `Total` and go to the invoice. Extension is staff only and uses the booking's saved prices (D28).
- Child tables are soft deleted too; invoices are final at Completed, corrections via Void + new invoice (D8).
- Pending bookings awaiting online payment expire (D44): availability queries ignore them once `ExpiresAt` passes; the BackgroundService only marks them `Expired`. Cancellation fees follow D24; paid-Pending and payment-deadline rules follow D50-D51.
- Ids are `int`, except `Notification`, `Attachment` and `StaffAlert` (`long`); Identity uses `int` keys (D47). **No entity ids in URLs**: detail screens open as popups (D48).
- Customer-facing service methods always filter by the current user's `CustomerId` inside the service (D14, D48).

## Working agreement
- Work one session at a time as listed in `docs/progress.md`. Do not start the next session's work early.
- Billing arrives in Session 6: earlier sessions store calculated amounts on the booking and write outbox rows for their events (D33), but create no invoices or payments.
- Demo data only behind `Demo:Seed`; never enabled in a client deployment (D53).
- Before marking a phase done, run `dotnet build --no-incremental`, then `dotnet test`, so a stale build can never hide a change.
- At the end of every session update `docs/progress.md` (status per phase, short notes, anything left open). Mark `done` only when the phase's acceptance criteria are met.
- If a request conflicts with a decision in `docs/decisions.md`, stop and ask. When a new decision is made, add it to `docs/decisions.md` with the next D-number.
- If something is unclear or missing from `docs/Instructions.md`, ask before inventing business rules.
- Keep changes small and focused; add or update tests in `CarRental.Core.Tests` for booking, pricing, and billing logic, and in `CarRental.Web.Tests` for public page flows.
- Do not use Chrome or browser automation unless the user asks for it. Verify with `dotnet build` and `dotnet test`; the user does the browser checks.
- When the user asks for a browser check, run the app against the separate E2E database (`scripts/e2e.ps1`, D54), never the dev database.
- Never change the user's user-secrets without asking first.

## Commands
```
dotnet build --no-incremental   # before marking a phase done (then dotnet test)
dotnet build
dotnet test
dotnet ef migrations add <Name> --project src/CarRental.Core --startup-project src/CarRental.Web
dotnet ef database update --project src/CarRental.Core --startup-project src/CarRental.Web
dotnet run --project src/CarRental.Web
./scripts/e2e.ps1          # browser checks: throwaway CarRental_E2E database, dropped on exit (D54)
node scripts/resx-upsert.mjs < strings.json   # add/update UI strings in ar + en together: {"Key": ["ar", "en"], "Old": null}
```
