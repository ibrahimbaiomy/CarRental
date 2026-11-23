# Decisions

Numbered, settled decisions. To change one, discuss first, then rewrite the entry so it states only the final decision (no change notes). New decisions get the next number.

Status: **Decided** = agreed explicitly. **Default** = proposed default, accepted unless objected to (confirm with the client where noted).

## Architecture

**D1 — Blazor Web App.** Public pages (car listing, booking form, login/register) use Static SSR so they stay light on mobile networks. The admin area and customer account area use Interactive Server. The availability search (pickup/return dates → available cars with total price) is a plain GET form with a query string, which works in Static SSR without interactivity; the booking form is a normal SSR form post. Use Interactive rendering only where it is really needed. Mechanism: `Routes` renders with Interactive Server only when the page accepts interactive routing; public pages and the `Account/*` (Identity) pages are marked `[ExcludeFromInteractiveRouting]` through their folder `_Imports.razor` and stay Static SSR, so the admin and customer-account layouts are interactive too. Target framework: .NET 10 (LTS), pinned with `global.json`; do not move to an STS release for client deliveries. *Decided.*

**D2 — Solution layout.** `CarRental.Core` (class library, all business logic + `AppDbContext` + migrations), `CarRental.Web` (Blazor UI, Controllers, Infrastructure implementations, BackgroundService), `CarRental.Core.Tests`. *Decided.*

**D3 — Feature folders, no repositories.** One folder per module inside Core. Services use `AppDbContext` directly (obtained per operation from `IDbContextFactory`, D46). No repository layer, MediatR, CQRS, or microservices. *Decided.*

**D4 — DTO naming.** No `Dtos` folders. DTOs sit beside their feature code and end with `Dto` (`CarListDto`, `BookingCreateDto`). Mapping is manual, using `Select` projections in queries. No AutoMapper. *Decided (naming), Default (mapping).*

**D5 — Controllers only for external callers.** Payment gateway webhook, private file serving, and future external integrations. Blazor components call services directly. *Decided.*

**D6 — Core interfaces for external things.** `IPaymentGateway`, `INotificationSender` (email/SMS/WhatsApp), `IFileStorage`. Core defines them, `Web/Infrastructure` implements them. *Default.*

## Data

**D7 — SQL Server.** EF Core with SQL Server. Moving to PostgreSQL later is possible but not only a migration change. SQL Server-specific points to revisit then: row locking in booking (`UPDLOCK`/`SERIALIZABLE`), `RowVersion` (becomes `xmin`), filtered unique indexes syntax, case-insensitive search behavior, any raw SQL, and DB sequences usage. Keep these isolated and commented. *Decided.*

**D8 — Soft delete.** `ISoftDelete` (`IsDeleted`, `DeletedAt`, `DeletedBy`), a global query filter, and a `SaveChanges` interceptor that turns deletes into updates. Unique indexes are filtered on `IsDeleted = 0`. Identity users are deactivated (`IsActive`), never deleted. Child tables (`CarImage`, `InvoiceLine`, `Attachment`, ...) are soft deleted too; the app never removes files from disk. Invoices are final once the booking is Completed; later corrections go through `Void` plus a new invoice, never by editing or deleting lines. *Decided.*

**D9 — Base entity.** `Id`, `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `IsDeleted`, `DeletedAt`, `DeletedBy`, `RowVersion` (concurrency token). Every business entity inherits it, including child tables; the base class is generic (`BaseEntity<TId>`, D47). Audit user ids are `int?` (null for system actions such as the BackgroundService and the seed). A full audit-log table is deferred. *Default.*

**D10 — Money, time, currency.** `decimal(18,2)`, EGP only. Time storage and conversion rules are in D52. *Default.*

**D11 — Price snapshots.** `DailyPrice`, `DriverDailyFee`, deposit and tax values are copied into the booking at creation so later setting or price changes do not alter existing bookings. Invoices also snapshot the customer's name, phone and national ID and the company details at issue time. *Default.*

**D12 — Attachments and car images.** `CarImage` is the public car gallery (real FK to `Car`, `SortOrder`, `IsPrimary`). `Attachment` (`EntityType`, `EntityId`, path, content type, size, `IsPrivate`) holds every other file: renter documents, handover photos, incident photos, maintenance files. No real FK on `Attachment`; accepted for the MVP. Both go through `IFileStorage` and the same upload checks. *Decided.*

**D13 — Customer vs account.** `Customer` is business data; `ApplicationUser` is the login account. `Customer.ApplicationUserId` is nullable and optional so staff can book on behalf of someone without an account. *Decided.*

## Identity and security

**D14 — Role-based authentication.** ASP.NET Core Identity with roles `Admin`, `Operations`, `Accountant`, `Reception`, `Customer`. Permission matrix in `Instructions.md`. `[Authorize(Roles = ...)]` and `AuthorizeView` in the UI, plus checks inside services for sensitive operations (void invoice, refund, cancel, delete). Customer-facing service methods (my bookings, my invoices) always filter by the current user's `CustomerId` inside the service. A user with `IsActive = false` cannot sign in (checked in sign-in, e.g. an overridden `CanSignInAsync`), and deactivation updates the security stamp so open sessions end; the security stamp is revalidated every 1 minute for both cookies and Blazor circuits. Not claims/permission-based in this project. *Decided.*

**D15 — Renter accounts.** The renter has an account: username = email, email confirmation required, password reset, resend confirmation. Name, phone and license data are stored on `Customer`. SMTP email sending must work from the first session, through the notification outbox (D33). Registration creates the `ApplicationUser` (role `Customer`) and either links it to an existing unlinked `Customer` with the same normalized email (D49) or creates a new `Customer`, in one transaction, and collects full name, email, phone (required) and password; `PreferredLanguage` comes from the current page language; license data is completed later. *Decided.*

**D16 — License rules.** A booking cannot be confirmed unless the renter's license data is complete. The license must be valid through the return date. Minimum renter age is a setting. *Decided (completeness), Default (validity and age).*

**D17 — Private files.** License and ID images and incident photos are stored outside `wwwroot` and served by a Controller after an authorization check. Only public car images are served directly. Uploads: allowed types jpg/png/webp (and pdf for documents), size limit, content-type verified, not extension only. *Default.*

**D18 — Other security basics.** HTTPS only, rate limiting on login and the other account forms that send email or change passwords (register, forgot password, resend confirmation, reset password) with ASP.NET Core `AddRateLimiter`, POSTs only, per client IP and page (behind a proxy, forwarded headers must be configured), password policy and lockout, antiforgery on forms, no secrets in source (connection string, gateway keys, SMTP via environment/user-secrets). *Default.*

## Product and deployment

**D19 — One deployment per client.** No multi-tenancy, no `TenantId`. Client-specific values (name, logo, tax, fees, language switcher) are settings, not code. *Decided.*

**D20 — Single branch.** No `BranchId` now. Adding branches later is acceptable and will touch Car, Booking, Handover, User, Reports and Settings. Rule: do not hardcode branch-specific state as a global singleton. *Decided.*

**D21 — Languages.** Arabic default, English supported, via `IStringLocalizer` and resx (`.ar` / `.en`). Request cultures are `ar-EG` and `en-US`: neutral `ar` formats dates with the Hijri (Umm al-Qura) calendar, `ar-EG` uses the Gregorian calendar. The choice is kept in the culture cookie only (no Accept-Language). The language switcher is shown or hidden by a setting (Arabic-only clients). `CarCategory` has `NameAr` and `NameEn`; `Customer.PreferredLanguage` drives the language of emails and messages. Notification templates are stored per language. *Decided.*

**D22 — Settings screen.** `RentalSettings` is a single-row typed table. `AppSetting` is a small key/value table for general values. Covers: pricing rules, late-return handling, deposit, tax, driver fee, confirmation mode, online payment timing and amount, cancellation window and fee, minimum renter age, language switcher, ops notification recipients, turnaround minutes, minimum rental hours, online booking lead time, cancellation fee mode, value and taxable flag (default true), pending expiry minutes, confirmed-payment due hours, time zone, advance percent. The deposit amount lives on `CarCategory` (D40). *Decided.*

**D23 — Booking confirmation and payment timing are settings.** `ConfirmationMode`: `Manual` (staff confirms) or `AutoOnPayment`. `OnlinePaymentTiming`: `None`, `BeforeConfirmation`, `AfterConfirmation`. `OnlinePaymentAmount`: `Advance` (`AdvancePercent` of the booking total) or `Total`. Both are normal payments allocated to the rental invoice; neither includes the security deposit, which is collected only at pickup (D40). Invalid combination: `AutoOnPayment` requires `BeforeConfirmation`; the settings screen must prevent it. *Decided.*

**D24 — Cancellation and refunds.** The renter can cancel online until the pickup time; after pickup time only staff can cancel or mark NoShow. A `Pending` booking is cancelled free at any time (by the renter or by staff), and any amount already paid for it is refunded in full (manual `Refund`). A `Confirmed` booking cancelled after the free window (`FreeCancellationHours` before pickup) is charged a fee: `CancellationFeeMode` is `Fixed` or `Percent` (selectable in settings) with `CancellationFeeValue`, capped at the booking's rental total. The renter sees the fee before confirming the cancellation. The fee is taken from the amounts already paid for the booking first (advance or total); the remainder is refunded manually by staff (`Refund`); any unpaid fee is billed as a `CancellationFee` invoice (D39). The fee value is before tax (a percent fee is computed on the rental total before tax); tax is added per D27 and the `CancellationFeeTaxable` setting. The cancellation screen shows fee, tax, total, amount taken from paid amounts and amount refunded; these are calculated once at cancellation and stored on the booking, and the invoice takes the stored amounts, so the renter sees exactly what is billed. NoShow: staff only, from `Confirmed`, after pickup time + `GraceMinutes`; charged like a late cancellation (same fee mode and value with no free window, same tax rule, calculated once and stored); the rental invoice is voided, the fee is billed as a `CancellationFee` invoice, taken from paid amounts first, the remainder refunded; the car is free immediately. *Decided.*

**D25 — Rental days and late return.** One `GraceMinutes` setting is used in both places. Booking time: `RentalDays` = number of 24-hour blocks between pickup and return, measured on company-local wall-clock time (D52); time beyond a whole block counts as an extra day only if it exceeds `GraceMinutes` (10:00 → next day 11:00 is 1 day with 60 grace minutes, 2 days with 0). Actual return after `ReturnDate + GraceMinutes` is billed as late hours (real elapsed time, D52): `LateFeePerHour` × hours (rounded up), capped at one day's rate (`DailyPrice` + driver fee) per 24 hours late; the fee is an invoice line added at return handover. *Decided (settings), Default (rules).*

**D26 — Driver.** Optional add-on chosen at booking, priced per day (`DriverDailyFee` setting, copied to the booking). Appears as its own invoice line. Feature can be turned off in settings. *Decided.*

**D27 — Tax.** Tax percent is a setting and can be 0. Tax applies to rental, driver and fee lines only, never to the deposit (D40). The cancellation fee is taxable unless `CancellationFeeTaxable` is false (D24). Official e-invoicing (Egyptian Tax Authority) is out of scope. *Default.*

**D28 — Booking extension.** Staff only (Admin, Operations, Reception); renters ask the company. Allowed from `Confirmed` or `PickedUp`. Only the return date moves, and only later; shortening or early return is not supported in the MVP (an early return is billed for the booked days). Blocked on overlap with another booking or maintenance. Total is recalculated, and the extra days are priced with the booking's saved `DailyPrice` and driver fee, not the car's current price; the difference is added as a line to the rental invoice (D39). *Decided.*

**D29 — Booking numbers.** Human-readable numbers (`BK-2026-000123`, `INV-2026-000123`) from DB sequences, not `MAX+1`. *Default.*

## Behavior

**D30 — Booking lifecycle.** `Pending → Confirmed → PickedUp → Completed`; `Cancelled` from Pending or Confirmed; `NoShow` from Confirmed; `Expired` from Pending, or from Confirmed with an unpaid required amount (D51), set by the system only (D44); a late payment or staff may move `Expired` back to `Pending` or `Confirmed` per D45; `NoShow` follows D24. Transitions are enforced in `BookingService` only. Table in `Instructions.md`. *Default.*

**D31 — Overlap protection.** Create, extend and reassign run in a transaction that locks the car row, checks for overlapping bookings (statuses Pending/Confirmed/PickedUp; a Pending booking past its `ExpiresAt` does not count, D44) and maintenance, then saves. The check includes the turnaround buffer (D41): conflict when `NewStart < ExistingEnd + Turnaround && NewEnd + Turnaround > ExistingStart`. Locking (SQL Server): inside `BeginTransactionAsync`, lock the car row with `_db.Cars.FromSqlInterpolated($"SELECT * FROM Cars WITH (UPDLOCK, ROWLOCK) WHERE Id = {carId}")` and read it before the overlap query; keep this in one helper method and verify with the concurrency test that it really blocks. Add a composite index on Bookings `(CarId, Status, PickupDate, ReturnDate)` filtered on `IsDeleted = 0`. Concurrent-booking integration test required. A car is bookable only if `IsActive` is true and `Status` is not `OutOfService`. A `PickedUp` booking whose `ReturnDate` has passed occupies the car until it is returned: its effective end in the overlap check is the later of `ReturnDate` and the current time, and the dashboard flags any next booking it puts at risk. *Decided.*

**D32 — Car status.** `Car.Status` is a convenience field for display. The source of truth is bookings, maintenance records, `IsActive` and `OutOfService`; availability is always checked against them at booking time. A return handover with damage that needs repair opens a `MaintenanceRecord` (open end date), which is what blocks bookings; `Car.Status = Maintenance` alone never does. *Default.*

**D33 — Notifications via outbox.** Business operations write `Notification` rows in the same transaction. A `BackgroundService` sends them with retry. Scheduled reminders (return reminder, overdue alert) use the same service. Message templates are editable and per language. The template language is chosen when the outbox row is written, not by the dispatcher: the customer's `PreferredLanguage`, or the current request culture for users without a customer (staff). `Notification.Body` is never logged (it may contain confirmation or reset links). The outbox, `INotificationSender` and the dispatcher are built in Session 1 (email only) because email confirmation depends on them. Each session writes the outbox rows for the events it builds, with a template key and default ar/en templates in the seed; Session 8 adds the template editor, failure handling and scheduled reminders, without reopening business services to add events. *Default.*

**D34 — Online payments.** One gateway behind `IPaymentGateway` (Paymob unless the client chooses otherwise; confirm with the client). The webhook is a Controller, verifies the signature, and is idempotent. Gateway and messaging fees are paid by the client. *Default.*

## Code conventions

**D35 — Validation split.** DataAnnotations on Dtos for shape (required, length, format). Business rules (availability, blacklist, license validity, state transitions) inside services, returning `Result`. *Decided.*

**D36 — Errors and logging.** `Result` for expected failures, exceptions for unexpected ones. Serilog (console + file). *Default.*

**D37 — Tests.** Tests target `CarRental.Core`. Mandatory: booking overlap and concurrency, pricing, late fee, invoice totals, state transitions. *Default.*

**D38 — Delivery.** Source code, full database (migrations + seed for first Admin), README with setup and environment variables, backup note (daily DB + uploads). *Default.*

## Added after review

**D39 — Invoices.** `Invoice.Type` is `Rental` or `CancellationFee`. The rental invoice is created (status `Issued`) when the booking becomes Confirmed, with rental and driver lines. Status values are `Issued`, `PartiallyPaid`, `Paid`, `Void`. A booking has at most one non-void `Rental` invoice ("the current invoice"); voided invoices stay for history, and re-confirmation creates a new one. `Payment.BookingId` is always set; `Payment.InvoiceId` is set when the payment is allocated (never for `Deposit`), so a payment made before the invoice exists (online `BeforeConfirmation`) is allocated when the invoice is created. Until the booking is Completed the service may add lines (extension difference, late fee, damage) using the booking's saved `TaxPercent`; at Completed the invoice is final. A cancellation or no-show fee is billed as a `CancellationFee` invoice. *Default.*

**D40 — Deposit is not revenue.** The security deposit is a fixed amount per car category (`CarCategory.DepositAmount`, may be 0), copied to `Booking.DepositAmount` at creation (D11). It is held money: excluded from invoice subtotal, tax and total. It is collected by staff at pickup (cash or card), never online in the MVP, and recorded as a `Payment` of kind `Deposit`. At return handover staff either refund it (`Refund`) or apply it to unpaid invoice amounts such as late fee or damage (`DepositApplied`), and refund the remainder. *Default.*

**D41 — Turnaround buffer.** `TurnaroundMinutes` setting (default 60) is added after each booking and maintenance record when checking overlap, so cleaning and inspection time is protected. *Default.*

**D42 — Booking limits.** Pickup cannot be in the past; `MinRentalHours` (default 24); `MinLeadTimeMinutes` before pickup for online bookings (default 120, staff bookings are exempt); the return date must be after the pickup date. *Default.*

**D43 — Reassign car.** Staff can move a Pending or Confirmed booking to another car (breakdown, late return of the previous renter). It runs the same overlap check (D31), keeps the saved price by default (staff may choose to recalculate with the new car's price), and notifies the renter. *Default.*

**D44 — Pending expiry.** When a booking is created and online payment is awaited (`OnlinePaymentTiming = BeforeConfirmation`), `ExpiresAt = CreatedAt + PendingExpiryMinutes` (setting). `ExpiresAt` is cleared as soon as the required payment succeeds (D50), and can also be set at confirmation when a payment deadline applies (D51). Bookings waiting for staff confirmation with no online payment awaited never expire automatically; the dashboard flags old ones. Source of truth is the query: availability and overlap checks ignore a `Pending` booking whose `ExpiresAt` has passed, so the car is free even if no job ran. The existing BackgroundService (D33) then marks such bookings `Expired` (separate status, no cancellation fee) and notifies the renter. *Decided.*

**D45 — Payment after expiry.** A booking counts as expired when its status is `Expired` or it is still `Pending` with `ExpiresAt` in the past (the job may not have run yet). When the gateway reports a payment for such a booking, the webhook (1) verifies the transaction status with the gateway, not only the payload, and checks amount and currency against what is due (deposit or total per settings); (2) re-runs the full confirm rules of D30: car available (including turnaround and maintenance), renter not blacklisted, license valid through the return date, pickup still in the future and respecting `MinLeadTimeMinutes`. When a booking expires the system stores `ExpiredFromStatus` (`Pending` or `Confirmed`). If all checks pass: a booking that expired from `Confirmed` is confirmed again; one that expired from `Pending` returns to paid `Pending` for staff (D50), unless `ConfirmationMode` is `AutoOnPayment`, in which case it is confirmed. Paying late never gets a better result than paying on time. If any check fails, the payment is flagged `NeedsRefund` and operations are alerted; no automatic confirmation. Staff may move an `Expired` booking to `Confirmed` manually (the same confirm rules apply, without the lead-time limit), which is how an already-paid renter can still be accepted. The gateway payment-session timeout must be less than or equal to `PendingExpiryMinutes`. If the invoice was voided on expiry (D51), re-confirmation issues a new one. *Decided.*

**D46 — DbContext access.** Services get a short-lived context per operation from `IDbContextFactory<AppDbContext>` (registered with `AddDbContextFactory`, `ServiceLifetime.Scoped` so the audit/soft-delete interceptor can use the scoped `ICurrentUser`). Reason: in Blazor Server a scoped service lives as long as the user's circuit, so an injected context would live for hours, accumulate tracked entities and fail on concurrent operations. Shape (explicit constructor and field, no primary constructors):

```csharp
public class CarService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public CarService(IDbContextFactory<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<Result<CarListDto>> GetCarAsync(int id)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();

        // Query
    }
}
```

Rules: (a) a composite operation (e.g. confirm booking + create invoice + write outbox row) opens one context and passes it to internal methods that take `AppDbContext db` and never call `SaveChanges` themselves, so it stays one transaction; (b) never inject `AppDbContext` directly into components or services used from Blazor; (c) the BackgroundService creates a scope per cycle via `IServiceScopeFactory`; (d) Identity stores need a registered `AppDbContext`: verify in Session 1 that Identity and the factory work together, otherwise also register `AddDbContext`; (e) editing: the Dto carries `RowVersion`, saving opens a new context, loads the entity, applies changes and returns a `Result` on concurrency conflict; (f) tests use a factory over a real SQL Server; (g) Identity's `UserManager`/`RoleManager` use the scoped context registered by `AddDbContextFactory`, so Core services that call them resolve them from a DI scope created per operation (`IServiceScopeFactory`), never from the circuit scope; when an operation also writes business rows (registration), it runs in that scope's context so Identity and business changes share one transaction. *Decided.*

**D47 — Ids.** `int` for all entities, `long` for high-volume tables (`Notification`, `Attachment`). Identity uses `int` keys (`IdentityUser<int>`, `IdentityRole<int>`), so `Customer.ApplicationUserId` is `int?`. Generic `BaseEntity<TId>`. Audit user ids (`CreatedBy`, `UpdatedBy`, `DeletedBy`) are `int?`. Polymorphic references (`Attachment.EntityId`, `Notification.RelatedEntityId`) are `long`. *Decided.*

**D48 — No ids in URLs.** Entity ids never appear in URLs. Detail and edit screens open as popups (modal or side panel) with state held in the component; filters, search and paging may use the query string because they carry no ids. Public "book this car" is a form POST with antiforgery (`carId` in the body) followed by a redirect to a page without an id. Private files are served by a Controller through a short-lived Data Protection token, never the raw id. Public car images use random (Guid) file names. Email links go to "my bookings" or the operations list. The payment gateway gets a random Guid reference, not the booking id. Documented exception: Identity confirmation and password-reset links carry `userId` plus a token (the token protects them). Hiding ids never replaces authorization checks inside services. *Decided.*

**D49 — Customer linking and duplicates.** At registration, find a non-deleted `Customer` with no linked account and the same normalized email (trimmed, case-insensitive): link it; otherwise create a new one. Staff-entered data wins; registration only fills empty fields. Linking is by email only, never by phone. This is safe because login requires a confirmed email. `Customer.Email` is optional. `Customer.NormalizedEmail` holds the trimmed, upper-invariant email (null when there is no email) and carries the unique index, filtered on `IsDeleted = 0 AND NormalizedEmail IS NOT NULL`; matching and duplicate checks use it, never the database collation (D7). When staff create a customer, a duplicate email, national ID or license number is blocked (the existing customer is shown); a duplicate phone only shows a warning. Merging duplicates is after the MVP. *Decided.*

**D50 — Paid Pending bookings.** `ExpiresAt` is cleared when the required online payment succeeds. A paid `Pending` booking waits for staff without expiring; operations are notified and the dashboard highlights old ones (no automatic timeout, because a paid booking expiring without a human decision would leave money to return). Cancelling a paid Pending booking, by the renter or by staff (including staff rejection), is free and refunds everything paid. *Decided.*

**D51 — Payment deadline after confirmation.** Setting `ConfirmedPaymentDueHours` (0 = online payment is optional and has no deadline; default 24). When staff confirm a booking with `OnlinePaymentTiming = AfterConfirmation` and the setting is above 0, `ExpiresAt = ConfirmedAt + hours`; if that is later than the pickup time, no `ExpiresAt` is set and the balance is collected at pickup. The required payment (online, or cash/card recorded by staff) clears it. At the deadline availability ignores the booking, the BackgroundService sets `Expired`, voids the invoice (no fee) and notifies the renter; a reminder goes out at half the window. Staff can extend or waive the deadline. Pickup is never blocked by an unpaid balance; the handover screen shows it. A later payment follows D45 and issues a new invoice on re-confirmation. *Decided.*

**D52 — Dates and time zone.** All date-time columns are `DateTimeOffset` holding UTC with offset 0 (enforced by a value converter or the interceptor). The user enters pickup and return in company-local time; Services convert to UTC through one `IClock` helper built on `TimeProvider`, never in `.razor` files. `DateTime.Now` and `ToLocalTime` are forbidden (Blazor Server runs on the server's time zone, not the browser's). The company time zone is the setting `TimeZoneId` (default `Africa/Cairo`), validated at startup (works with IANA and Windows ids on .NET 6+ when ICU is available). Date-only values (`LicenseExpiry`, `DateOfBirth`) are `DateOnly`. Rental days are computed on company-local wall-clock time, so 10:00 to 10:00 next day is one day even across a DST change; late-fee hours use real elapsed time. Local times that do not exist (spring-forward gap) are rejected with a clear message; ambiguous times (fall-back repeat) take the earlier instant. Daily reports and the dashboard use the company-local day, converted to UTC for the query. Do not hardcode DST dates: rely on tzdata and keep the server or image updated. DST edge cases must be covered by tests. *Decided.*

**D53 — Demo mode.** The product is also sold and shown publicly (Khamsat, Mostaql portfolio). Setting `Demo:Seed` seeds demo data (categories, cars with photos, customers, bookings in every status, invoices) and one demo account per role. `Demo:ResetDaily` restores that data every night on the public demo. Payments use Paymob test mode and email uses a test SMTP inbox until a real client chooses providers. Both flags are off by default and never enabled in a client deployment. *Decided.*
