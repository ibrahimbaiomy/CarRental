# Progress

Status values: `done` · `in progress` · `pending`.

Rules:
- Work one session at a time, in order. Update this file at the end of every session.
- Mark a phase `done` only when its acceptance criteria are met and the definition of done in `Instructions.md` is satisfied.
- Notes column: short facts only (what was skipped, what is left open, new decision numbers).

## Session 0 — Planning and docs

| Phase | Status | Notes |
|---|---|---|
| Decide architecture, scope, entities, roles | done | See `decisions.md` D1– |
| Write CLAUDE.md, Instructions.md, decisions.md, progress.md | done | |

## Session 1 — Foundation

| Phase | Status | Notes |
|---|---|---|
| Create solution on .NET 10 LTS (`global.json` pins the SDK), projects, test project, `AddCore` wiring | done | SDK 10.0.401; central package versions pinned to 10.0.x (`Directory.Packages.props`); local tools `dotnet-ef`, `smtp4dev` |
| `AppDbContext` via `AddDbContextFactory` (scoped), generic base entity (`int` / `long`), soft delete filter + interceptor, `ICurrentUser`, configurations pattern | done | Named soft-delete filter, FKs Restrict, audit columns; tests on LocalDB |
| Identity with `int` keys; verify Identity works together with the DbContext factory | done | Factory also registers a scoped context used by the Identity stores, no extra `AddDbContext` needed; D46(g) added |
| `IClock` (`TimeProvider`), `TimeZoneId` setting with startup validation, `DateTimeOffset` UTC (offset 0) converter | done | `TimeZoneId` and `LanguageSwitcherVisible` read from config (`App` section) through `IRuntimeSettings` until Session 2; DST tests |
| Shared popup component for detail/edit screens (no ids in URLs) | in progress | Built and used for the admin sign-out confirmation; awaiting visual mobile/RTL check |
| Identity + roles + seed first Admin; inactive users cannot sign in and are signed out (security stamp) | done | Admin from `Seed:Admin` secrets; `Dev:SeedRoleUsers` (Development only); revalidation every 1 min verified end to end |
| `Customer` entity (full, optional unique email) and registration that links an existing unlinked customer by normalized email or creates a new one, in one transaction (phone required, `PreferredLanguage` from page language) | done | `NormalizedEmail` + filtered unique index (D49); email linked to another account rejected |
| SMTP email sender, email confirmation, password reset, resend confirmation | in progress | Logic and flows verified end to end with smtp4dev; awaiting visual mobile/RTL check of the pages |
| Notification outbox + `INotificationSender` (email) + dispatcher BackgroundService; email confirmation and reset go through it | done | Retry 1/5/15/60 min, max 5 attempts; Body/recipient never logged; ar/en templates seeded |
| Localization infrastructure (ar/en resx, RTL/LTR, switcher component) | in progress | `ar-EG`/`en-US` (D21); verified by HTML; awaiting visual mobile/RTL check |
| Layouts: public (Static SSR) and admin (Interactive Server), login/register | in progress | Plus customer area `/my`, logout, rate limiting on account forms (D18); verified by HTTP; awaiting visual mobile/RTL check |
| Serilog, `Result`, `PagedResult`, error handling | done | Console + rolling file `logs/`; `AppErrorBoundary` |

Acceptance: can register (account + customer created or linked together), confirm email, log in by role, switch language, soft delete verified by test, Identity works with the DbContext factory.

Session 1 notes:
- Acceptance criteria met and verified end to end over HTTP (register → email in smtp4dev → confirm → login per role → role checks → logout; language switch; soft delete tests; Identity + factory test). 61 tests pass.
- Open: visual check in a browser (RTL, phone width) of public, account and admin screens. The dev HTTPS certificate is not trusted on this machine, so the browser check was not done. The four `in progress` phases above become `done` after that check.
- Phase order used: 1, 2, 3, 4, 10, 5, 12, 6, 7, 9, 8, 11 (localization before UI phases; outbox before email pages).
- Deferred to Session 3: unique indexes / duplicate checks on `NationalId` and `LicenseNumber` (D49).
- Deferred to Session 11: forwarded headers so rate limiting sees the real client IP behind a proxy.

## Session 2 — Settings and Fleet

| Phase | Status | Notes |
|---|---|---|
| `RentalSettings` + `AppSetting` + settings screen with combination validation (incl. turnaround, min hours, lead time, cancellation fee mode/value/taxable, pending expiry, advance percent) | pending | D22, D23, D24, D41, D42, D44 |
| `Attachment` (long id) + `IFileStorage` (local) + upload limits and checks; private files served via short-lived Data Protection tokens, Guid file names for public images | pending | D12, D17, D48 |
| Categories (ar/en, `DepositAmount`) and Cars CRUD, images, status | pending | D40 |
| Public car listing page | pending | |
| User management screen: create staff, assign role, deactivate, reset password | pending | D14 |

Acceptance: admin manages fleet, settings and staff users; public page shows cars in both languages.

## Session 3 — Customers and accounts

| Phase | Status | Notes |
|---|---|---|
| Customer screens: license data, private document upload, edit | pending | D13, D16 |
| Staff-created customers without account; duplicate checks (email, national ID, license number block; phone warning) | pending | D49 |
| Customer profile page, blacklist | pending | |

Acceptance: renter registers and completes license data; staff can create a customer without account.

## Session 4 — Bookings

Billing does not exist yet: calculate and store amounts on the booking only; invoices, deposit and refunds are wired in Session 6. Write outbox rows for the events built here (D33).

| Phase | Status | Notes |
|---|---|---|
| Pricing calculation and snapshots (rental days on company-local time, DST test cases) | pending | D11, D25, D26, D27, D52 |
| Overlap-safe booking creation (transaction + lock) + concurrency test | pending | D31 |
| Lifecycle transitions incl. Expired and staff `Expired → Confirmed`, confirm rules, cancel (Pending free; Confirmed fee after free window, tax per `CancellationFeeTaxable`, amounts calculated and stored once) / no-show charged like a late cancellation | pending | D30, D24, D27, D45 |
| Expiry: `ExpiresAt` set at creation or at confirmation, cleared when the required payment succeeds, paid Pending waits for staff (notify operations), availability ignores expired bookings, BackgroundService marks Expired (from Pending or Confirmed) and stores `ExpiredFromStatus`; invoice voiding is added in Session 6 | pending | D44, D50, D51, D45 |
| Staff booking screens (create for renter, list, details) | pending | |
| Public booking flow (renter) and "my bookings" | pending | |
| Extension (staff only, from Confirmed or PickedUp, later return date only) | pending | D28 |
| Booking numbers from sequence | pending | D29 |
| Booking limits (no past pickup, min duration, online lead time) and turnaround in the overlap check; inactive / OutOfService cars blocked; overdue PickedUp bookings occupy the car until now | pending | D41, D42, D31 |
| Reassign car (Pending/Confirmed) | pending | D43 |

Acceptance: concurrency test passes; all transitions enforced; extension blocked on conflict; calculated amounts stored on the booking, no invoice code yet.

## Session 5 — Handovers, maintenance, car status

| Phase | Status | Notes |
|---|---|---|
| Pickup / return handover with photos, odometer, fuel, damage notes; actual return time and late hours stored (invoiced in Session 6) | pending | D25 |
| Maintenance records and booking block; return with damage opens a maintenance record | pending | D31 |
| Car status updates from handovers and maintenance | pending | D32 |

## Session 6 — Billing and cash payments

| Phase | Status | Notes |
|---|---|---|
| Invoices (types Rental / CancellationFee) wired into confirm, extension, return (late fee), cancel, no-show and expiry (void); customer snapshot | pending | D25, D39, D24 |
| Record cash/card payments; deposit collected at pickup and held separately (not in totals or tax); refund / apply deposit at return; cancellation and no-show fees taken from paid amounts first; void | pending | D24, D40, D23 |
| Cash/card payment clears `ExpiresAt`; staff extend or waive the payment deadline; payment and handover screens show the balance due | pending | D51 |
| Invoice view / print page (ar/en) | pending | |
| **Demo point:** demo seed (categories, cars with photos, customers, bookings in every status, invoices) and one demo account per role behind `Demo:Seed`; screenshots for Mostaql / Khamsat | pending | D53 |

## Session 7 — Online payments

| Phase | Status | Notes |
|---|---|---|
| `IPaymentGateway` + gateway implementation (confirm provider with client) | pending | D34 |
| Payment flow per `OnlinePaymentTiming` / `OnlinePaymentAmount` (`Advance` / `Total`); Paymob test mode for the demo; gateway reference is a random Guid, not the booking id | pending | D23, D48, D53 |
| Webhook Controller (signature check, idempotent) and auto-confirm | pending | D5 |
| Late payment (status `Expired` or `Pending` past `ExpiresAt`): verify status/amount/currency with the gateway, re-run confirm rules incl. pickup in future and lead time; outcome by `ExpiredFromStatus` (back to Confirmed, or paid Pending in Manual mode), else `NeedsRefund` + alert; gateway session timeout <= `PendingExpiryMinutes` | pending | D45 |

## Session 8 — Notifications

| Phase | Status | Notes |
|---|---|---|
| Harden outbox retry and failed-notification handling, admin view of failures | pending | Outbox and dispatcher are built in Session 1 (D33) |
| Templates per language + editor screen | pending | |
| Check event coverage: every event in Instructions §7 writes an outbox row (rows are added by the session that builds each event) | pending | D33 |
| Scheduled reminders (return reminder, overdue, payment-deadline reminder at half the window) | pending | D51 |

## Session 9 — Incidents

| Phase | Status | Notes |
|---|---|---|
| Incident reports with photos and status flow | pending | |
| Notify operations on new incident | pending | |

## Session 10 — Reports and dashboard

| Phase | Status | Notes |
|---|---|---|
| Dashboard (today pickups/returns, fleet status, overdue, revenue snapshot, needs-action list: paid bookings awaiting confirmation, payments flagged `NeedsRefund`, overdue returns that put the next booking at risk); "today" is the company-local day | pending | D50, D52, D31 |
| Basic reports (bookings, revenue, payments, car utilization, incidents) with date filters | pending | |

## Session 11 — Hardening and delivery

| Phase | Status | Notes |
|---|---|---|
| Permission review against the role matrix | pending | |
| Security pass (uploads, private files, rate limiting, secrets) | pending | D17, D18 |
| i18n pass (no hardcoded strings, RTL/mobile check) | pending | |
| Seed script, README, environment variables, backup note | pending | D38 |
| Public demo deployment with daily reset (`Demo:ResetDaily`); demo flags off in client deployments | pending | D53 |
| Final test run and client handover | pending | |

## Open items

Product build (no client yet): Paymob in test mode, email to a test SMTP inbox, no SMS/WhatsApp provider, role matrix as written (D53).

Per client deployment:
- Confirm online payment provider (D34).
- Confirm SMS/WhatsApp provider, if any (D33).
- Confirm the role matrix.
- Confirm deposit amounts per category and the advance percent (D23, D40).
