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
| Shared popup component for detail/edit screens (no ids in URLs) | done | Used for sign-out confirmation and all admin editors; checked in Chrome (ar/en, desktop and 390 px) |
| Identity + roles + seed first Admin; inactive users cannot sign in and are signed out (security stamp) | done | Admin from `Seed:Admin` secrets; `Dev:SeedRoleUsers` (Development only); revalidation every 1 min verified end to end |
| `Customer` entity (full, optional unique email) and registration that links an existing unlinked customer by normalized email or creates a new one, in one transaction (phone required, `PreferredLanguage` from page language) | done | `NormalizedEmail` + filtered unique index (D49); email linked to another account rejected |
| SMTP email sender, email confirmation, password reset, resend confirmation | done | Flows verified end to end with smtp4dev; pages checked in Chrome (ar/en, 390 px) |
| Notification outbox + `INotificationSender` (email) + dispatcher BackgroundService; email confirmation and reset go through it | done | Retry 1/5/15/60 min, max 5 attempts; Body/recipient never logged; ar/en templates seeded |
| Localization infrastructure (ar/en resx, RTL/LTR, switcher component) | done | `ar-EG`/`en-US` (D21); checked in Chrome |
| Layouts: public (Static SSR) and admin (Interactive Server), login/register | done | Plus customer area `/my`, logout, rate limiting on account forms (D18); checked in Chrome (ar/en, 390 px) |
| Serilog, `Result`, `PagedResult`, error handling | done | Console + rolling file `logs/`; `AppErrorBoundary` |

Acceptance: can register (account + customer created or linked together), confirm email, log in by role, switch language, soft delete verified by test, Identity works with the DbContext factory.

Session 1 notes:
- Acceptance criteria met and verified end to end over HTTP (register → email in smtp4dev → confirm → login per role → role checks → logout; language switch; soft delete tests; Identity + factory test). 61 tests pass.
- The visual check (RTL and LTR, desktop and 390 px) was done at the start of Session 2 once the dev certificate was trusted; the four phases that waited for it are `done`.
- Fix after the session: the `#blazor-error-ui` styles were lost with the template layout and are restored globally (commit 0542215).
- Phase order used: 1, 2, 3, 4, 10, 5, 12, 6, 7, 9, 8, 11 (localization before UI phases; outbox before email pages).
- Deferred to Session 3: unique indexes / duplicate checks on `NationalId` and `LicenseNumber` (D49).
- Deferred to Session 11: forwarded headers so rate limiting sees the real client IP behind a proxy.

## Session 2 — Settings and Fleet

Status: **done** (accepted by the user, with the fixes below).

| Phase | Status | Notes |
|---|---|---|
| `RentalSettings` + `AppSetting` + settings screen with combination validation (incl. turnaround, min hours, lead time, cancellation fee mode/value/taxable, pending expiry, advance percent) | done | D22, D23, D24, D41, D42, D44. Defaults and rules in Instructions §6; `TimeZoneId`/`LanguageSwitcherVisible`/`DefaultLanguage` now from `RentalSettings` via the cached `IRuntimeSettings`; company details and logo |
| `Attachment` (long id) + `IFileStorage` (local) + upload limits and checks; private files served via short-lived Data Protection tokens, Guid file names for public images | done | D12, D17, D18, D48. Data Protection keys persisted under `App_Data/keys`; private access is staff only until Session 3 |
| Categories (ar/en, `DepositAmount`) and Cars CRUD, images, status | done | D17, D32, D40. SkiaSharp webp 1600 px + 400 px thumbnail, EXIF orientation applied, metadata removed; `NormalizedPlate` |
| Public car listing page | done | `/cars`, category filter by slug (`?category=economy`) and paging in the query string (D48) |
| User management screen: create staff, assign role, deactivate, reset password | done | D14. Invitation email with set-password link (`Account.StaffInvite`), unlock, last-active-Admin guard |

Acceptance: admin manages fleet, settings and staff users; public page shows cars in both languages.

Session 2 notes:
- Acceptance met: settings, categories, cars with photos and staff users managed from the admin screens; public `/cars` checked in Arabic and English, desktop and 390 px. 152 tests pass.
- Verified end to end: settings save and combination errors, hidden switcher forcing `DefaultLanguage`, private file token/access/traversal checks and keys surviving a restart, real SkiaSharp output (orientation, size, no EXIF/GPS), staff invitation → set password → sign in, two-tab edit conflict, deactivation.
- Left for later sessions: `TimeZoneId` change blocked once bookings exist (done in Session 4); car delete blocked when it has bookings (done in Session 4); customers opening their own private documents (Session 3); online payment settings take effect in Session 7; forwarded headers for rate limiting behind a proxy (Session 11).
- Dev database: one deactivated test staff account (`e2e.reception@carrental.local`) remains, since users are never deleted (D8).
- Fixes after acceptance: category `Slug` (unique, stable, editable) used by the public filter; every list table has Delete next to Edit with a confirmation dialog (soft delete), and Delete is not inside the edit popups; all popups are centered modals that fit phone width (D48); a new car takes its photos in the same popup (car saved first, photo errors shown without losing it); browser checks run against a throwaway `CarRental_E2E` database via `scripts/e2e.ps1` (D54). 168 tests pass.
- Users table: the row action is Deactivate / Reactivate with the confirmation dialog (no Delete: users are never deleted, D8, D14); it is no longer inside the edit popup.

## Session 3 — Customers and accounts

Status: **done** (accepted by the user after their browser check).

| Phase | Status | Notes |
|---|---|---|
| Customer screens: license data, private document upload, edit | done | D12, D13, D16. Staff `/admin/customers` and renter `/my/profile`; license completeness and warnings; document kinds, private links |
| Staff-created customers without account; duplicate checks (email, national ID, license number block; phone warning) | done | D49. Normalized numbers with unique indexes; existing customer shown with Open; phone "save anyway"; renter gets the "please contact us" message |
| Customer profile page, blacklist | done | Renter profile edits own data only (D14); blacklist Admin/Operations with reason; renter login activation Admin; delete blocked for customers with a login |

Acceptance: renter registers and completes license data; staff can create a customer without account.

Session 3 notes:
- Rules covered by Core tests (196 pass): duplicates and matches, phone warning, normalization, completeness and age, formats, permissions per role, concurrency, delete rules, document access (own vs another customer), renter service limited to the signed-in renter.
- Browser check done by the user; Session 3 accepted.
- For Session 4 (done there): confirmation blocks blacklisted customers, incomplete license data, a license expiring before the return date and age below `MinRenterAge` (D16); deleting a customer with bookings is blocked.
- Added `scripts/resx-upsert.mjs` to add UI strings in both languages at once.
- Changes after review: blacklist moved out of the edit window to its own row button and popup (Admin/Operations), with a blacklisted badge and highlighted row; date of birth filled from an Egyptian national ID (D16), covered by parsing tests. 215 tests pass.

## Session 4 — Bookings

Billing does not exist yet: calculate and store amounts on the booking only; invoices, deposit and refunds are wired in Session 6. Write outbox rows for the events built here (D33).

| Phase | Status | Notes |
|---|---|---|
| Pricing calculation and snapshots (rental days on company-local time, DST test cases) | done | D11, D25, D26, D27, D52. Step 1. Whole cancellation policy saved on the booking |
| Overlap-safe booking creation (transaction + lock) + concurrency test | done | D31. Step 2. Parallel creates: exactly one wins; a direct test proves the lock blocks a second transaction |
| Lifecycle transitions incl. Expired and staff `Expired → Confirmed`, confirm rules, cancel (Pending free; Confirmed fee after free window, tax per `CancellationFeeTaxable`, amounts calculated and stored once) / no-show charged like a late cancellation | done | D30, D24, D27, D45. Step 3. "Confirm now" on staff create; race test: expired re-confirm vs new booking, exactly one wins |
| Expiry: `ExpiresAt` set at creation or at confirmation, cleared when the required payment succeeds, paid Pending waits for staff (notify operations), availability ignores expired bookings, BackgroundService marks Expired (from Pending or Confirmed) and stores `ExpiredFromStatus`; invoice voiding is added in Session 6 | done | D44, D50, D51, D45. Step 3. Expiry runs in the existing notification worker each cycle; `OnRequiredPaymentReceivedAsync` ready for Sessions 6/7; the half-window payment reminder is Session 8 |
| Staff booking screens (create for renter, list, details) | done | Step 5. Browser check passed. /admin/bookings: search, status and pickup-day filters; create popup (customer search, local dates, free-car picker, saved-price quote, "Confirm now"); details popup with confirm, cancel and no-show (fee preview, reason), extend, change car (optional recalculation). Every action sends the loaded version (D55). Accountant sees bookings read-only |
| Public booking flow (renter) and "my bookings" | done | Step 6, reworked per D1; browser check passed. /cars: one GET form in a side panel (start side, logical CSS; offcanvas behind a "Filter" button on phones), all filters optional in the query string (dates, category slugs, makes, models, year, mileage and daily price ranges, color); category, make and model are multi-select with repeated keys, models narrowed to the selected makes (script updates the list, server drops models that no longer match); lists every visible car with the daily price, or with both dates only the free cars with the total; "Book" on every car is a form POST with carId in the body (D48) carrying the dates when set; "Sign in to book" for visitors (back to the same search). /book (SSR, renters): editable dates (picked here when the search had none), price re-rendered on change (small autosubmit script, "Update price" without JS), busy periods for the next 60 days (turnaround included, merged, no customer data), conflict or limit messages keep the page; sends a Pending request under the lock and redirects to /my/bookings with nothing in the URL; the "request sent" message is one-time (protected cookie, read once, D48). /my/bookings: own bookings, cancel with fee preview and the loaded version (D55). Tests: Core filters, busy periods and review; new `CarRental.Web.Tests` (WebApplicationFactory) for the /cars filters (year range, multi-select, make → model narrowing, paging), the /cars → /book post and the one-time sent message (D37) |
| Extension (staff only, from Confirmed or PickedUp, later return date only) | done | D28. Step 4. Saved prices; blocked on conflict incl. turnaround; race test vs a new booking; renter emailed |
| Booking numbers from sequence | done | D29. Step 1. `BookingNumbers` sequence, BK-{local year}-{000000} |
| Booking limits (no past pickup, min duration, online lead time) and turnaround in the overlap check; inactive / OutOfService cars blocked; overdue PickedUp bookings occupy the car until now | done | D41, D42, D31. Step 2. MinRentalHours on local clock time (both DST nights tested); maintenance joins the check in Session 5 |
| Reassign car (Pending/Confirmed) | done | D43. Step 4. Optional recalculation; race test: two reassigns and a new booking for one car, exactly one wins |

Acceptance: concurrency test passes; all transitions enforced; extension blocked on conflict; calculated amounts stored on the booking, no invoice code yet.

Status: done. Acceptance met: the concurrency tests pass (parallel creates, expired re-confirm vs new booking, extension and reassign races), all transitions are enforced, extension is blocked on conflict, and calculated amounts are stored on the booking with no invoice code. Steps 1-4 (Core) done and tested; steps 5 (staff screens) and 6 (renter flow) done, browser check passed with ./scripts/e2e.ps1; step 7: docs in final form (D1, D2, D16, D22, D37, D48, Instructions), carry-overs from Sessions 2-3 confirmed built and tested (time-zone lock, car and customer delete blocked by bookings, confirm rules per D16), the settings time-zone note updated. Carried to later sessions: maintenance joins the overlap check and the busy periods (Session 5); invoices, deposit and refunds (Session 6); online payment (Session 7); the half-window payment reminder (Session 8); Make/Model managed lists (deferred, see Open items).

## Session 5 — Handovers, maintenance, car status

| Phase | Status | Notes |
|---|---|---|
| Pickup / return handover with photos, odometer, fuel, damage notes; actual return time and late hours stored (invoiced in Session 6) | done | D25, D56, D11. Step 2. `Handover` (migration), "Record pickup" / "Record return" in the booking details popup with the D31 lock and the loaded version (D55); pickup from the local pickup day, refused when lapsed, car still out, in maintenance or (early) still held; confirm rules again; clears `ExpiresAt`; shows the deposit to collect. Return now or an earlier entered time; late hours and fee from the grace and fee saved on the booking (new snapshot fields, existing bookings backfilled from settings), preview before saving; stored for Session 6. Photos: 12 per handover, 8 MB, private, as uploaded, added from the details, Admin removes. Tests incl. both DST nights and two pickups racing |
| Maintenance records and booking block; return with damage opens a maintenance record | done | D31. Steps 1-2: `MaintenanceRecord` (migration), `/admin/maintenance` (list, popup editor with files, Close and Delete on the row; Admin/Operations manage, Reception views); joins every overlap path (create, confirm, extend, reassign, free-car lists, `/book` busy periods) with the turnaround; open records block until closed; saving takes the car lock (race test); newly overlapped held bookings need "Save anyway" and email operations (`Maintenance.OverlapsBookings`); a car with maintenance cannot be deleted. Step 2: a return with damage that needs repair opens an open Repair record in the same transaction and emails operations the bookings it hits |
| Car status updates from handovers and maintenance | done | D32. Step 3. `CarStatusService`: OutOfService kept, then Rented, Maintenance (active now), Booked (Confirmed, pickup today or passed, not lapsed), Available; refreshed after confirm, cancel, no-show, reassign (both cars), pickup, return, maintenance save/close/delete and staff setting Available, and for all cars on every worker cycle |

Status: **done**. Browser check deferred to Session 11. Acceptance (Instructions §11, D56): maintenance blocks bookings in every path and its save races a booking safely; pickup and return record the handover with photos and the D31 lock; late hours and fee are stored from the saved grace and fee; damage at return opens maintenance and alerts operations; car status follows bookings, handovers and maintenance. 347 Core and 12 web tests pass after `dotnet build --no-incremental`.

Session 5 notes:
- Steps: 1 maintenance (D31), 2 handovers (D56, with the D11/D25 snapshot of `GraceMinutes` and `LateFeePerHour`; existing bookings backfilled from the settings), 3 car status (D32).
- Handover photos are counted in the D38 backup note (the private root grows with every rental).
- Carried to Session 6: the late fee as a rental invoice line, the deposit collected at pickup and refunded or applied at return (the pickup popup only shows the amount), the balance due on the handover screen (D51).
- Carried to Session 10: the dashboard lists held bookings overlapped by maintenance (incl. damage at return) next to the other needs-action items. Done in Session 10 (D60).
- After review: a booking uses its saved `GraceMinutes` everywhere (extension days, no-show time, late billing; D25, tests); the status refresh writes only real changes, so a quiet worker cycle leaves the car's `RowVersion` alone (test).
- A car edit popup left open while the car's status changes (a booking confirmed, a pickup, the worker) gets the normal "changed by someone else" message on save (the status is part of the car row).

## Session 6 — Billing and cash payments

| Phase | Status | Notes |
|---|---|---|
| Invoices (types Rental / CancellationFee) wired into confirm, extension, return (late fee), cancel, no-show and expiry (void); customer snapshot | done | D25, D39, D24, D43. Step 1. `Invoice`, `InvoiceLine`, `Payment` (migration `Billing`), `InvoiceNumbers` sequence; `Invoicing` runs inside the booking operation's context. Confirm (also "Confirm now" and Expired → Confirmed) issues the rental invoice and takes payments already on the booking; extension adds `Extension`/`DriverExtension` lines; return adds the late fee and any number of staff extra charges (return popup), then final; cancel and no-show void it and bill a fee above 0 as a `CancellationFee` invoice that takes the paid amounts first (taken / refund due stored); expiry from Confirmed and reassign with a new price void it (reassign issues a new one). Customer and company snapshots. Tax once over the taxable lines. No backfill for older bookings (dev data only): an extension or return issues the missing invoice |
| Record cash/card payments; deposit collected at pickup and held separately (not in totals or tax); refund / apply deposit at return; cancellation and no-show fees taken from paid amounts first; void | done | D24, D40, D8, Instructions §5. Step 2. `BillingService`: payments up to the balance due (Admin/Accountant cash or card, Reception cash), refunds up to the refund due (Admin/Accountant; cash, card or Online after a gateway-dashboard refund), correction = void with reason + reissue with edited lines, payments moved (Admin/Accountant). Each payment bumps the booking's version, so parallel payments cannot overpay (test). Pickup records the `Deposit` (cash or card) in the handover; return applies the held deposit to the unpaid invoice amount (optional) and returns the rest (`DepositRefund`). Booking popup: invoices, payments, balance, refund due, deposit held, record payment/refund. The correction editor opens from the invoice view (step 4) |
| Cash/card payment clears `ExpiresAt`; staff extend or waive the payment deadline; payment and handover screens show the balance due | done | D51, D50, D23. Step 3. A staff payment that brings the payments to the required amount (advance percent or total) clears `ExpiresAt` through `OnRequiredPaymentReceivedAsync` (a Pending booking becomes paid Pending and operations are told); no payment while a deadline has passed. "Payment deadline" in the booking popup: move later (30-minute step, not after pickup) or waive; a passed deadline is not moved (Expired → Confirmed instead). Pickup and return forms show the balance due; the billing panel shows it always |
| Invoice view / print page (ar/en) | done | D39, D48, D14. Step 4. Invoice popup (no print route, no id in the URL) from the booking popup, `/admin/invoices` (all staff; search by invoice/booking number or customer, status, type, issue day; paging) and `/my/bookings` (renter: own non-void invoices only). Print copies the sheet into a hidden frame with the page's styles, language and direction (`js/invoice-print.js`). The sheet shows the issue-time snapshots, lines in the reader's language, tax, paid and balance, payments on it, and the deposit note. Correction editor (Admin/Accountant) in the invoice popup: reason + editable copy of the lines → void and reissue |
| **Demo point:** demo seed (categories, cars with photos, customers, bookings in every status, invoices) and one demo account per role behind `Demo:Seed`; screenshots for Mostaql / Khamsat | done | D53. Step 5. `DemoSeeder` (Core) at startup on a database without business data, then marked (`Demo.SeededAt`): fictional settings, `demo-{role}@example.com` accounts with `Demo:Password`, 3 categories, 8 cars from `seed/demo-photos/` (40 photos, folder name → make/model/year, file-name order, first = primary, normal upload pipeline), 11 customers, 18 bookings over 45 days back and 14 days ahead in every status with invoices, payments, deposits, refunds, a correction, a repair and a planned service. All through the Core services as the demo users (`IActingUser`) at their own moment (`DemoTimeProvider`, shifted only in the seed's flow). Placeholders (SkiaSharp) only for an empty folder. `Demo:ResetDaily`: nightly worker at `Demo:ResetTime` drops and recreates the demo database, empties the upload folders and seeds again; refuses a database without the marker. `./scripts/e2e.ps1 -Demo -DemoPassword …` runs it on the E2E database. Screenshots need a browser run: carried to the Session 11 browser check |

Status: **done** (browser check deferred to Session 11, with the list below). 405 Core and 18 web tests pass after `dotnet build --no-incremental`.

Session 6 notes:
- Steps: 1 invoices in the lifecycle, 2 payments / deposit / refunds / corrections, 3 payment deadline, 4 invoice view, list and print, 5 demo seed and daily reset.
- Decisions written in final form: D8 (corrections), D24 (fee invoice, refunds), D39 (invoices), D40 (deposit), D43 (reassign), D51 (required payment, extend/waive); Instructions §3 entities, §4 rules, §5 roles (deposit with the handover roles; Operations may view invoices and payments, needed for the handover balance).
- `PaymentKind.DepositRefund` added (accepted) so a returned deposit stays apart from a refund of paid money.
- No backfill: bookings confirmed before step 1 have no invoice until an extension or return issues it (dev data only).
- Carried to Session 7: `AutoOnPayment` confirmation and late online payments (D45) use the same required-payment rule (`Invoicing.RequiredPayment`).
- Accepted: Operations views invoices and payments; renters never see voided invoices.
- Demo (D53, final form; Instructions §12): the seed runs only with `Demo:Seed` and `Demo:Password` set (user-secrets or environment; nothing was changed in the user-secrets). The demo's outbox emails go to example.com addresses through the configured SMTP (a test inbox per D53). The Hyundai Elantra photos are small (300-345 px wide) and look soft on the car page. The payment deadline of the booking confirmed today lapses a day after seeding unless the demo is reset nightly.
- After closing: car color is a fixed list (`CarColor`: White, Black, Silver, Gray, Red, Blue, Green, Beige, Brown, Other) stored by name, shown through the resources (ar/en); dropdown in the car editor, same list in the `/cars` filter (by name, any case, unknown ignored). Migration `CarColorList` maps the old free text (English or Arabic, any case) to the list, anything else to Other, empty to none (test). Demo catalog uses the list; Instructions §3 and §4, D1 updated.
- Web tests now run one class at a time: each class starts its own host and Serilog's static bootstrap logger can be frozen by one host only.
- For the Session 11 browser check: booking popup billing panel (record payment as Reception cash / Accountant card, refund after a cancellation, Online refund hint), pickup with deposit method and balance, return with extra charges and deposit settlement, payment deadline extend / waive, `/admin/invoices` filters, invoice print in Arabic and English (RTL), correction editor, renter invoices in `/my/bookings`; the demo data through `./scripts/e2e.ps1 -Demo -DemoPassword …` (every role account, car photos, booking statuses, invoices), then the Mostaql / Khamsat screenshots.

## Session 7 — Online payments

Plan (approved): fake gateway only, behind `IPaymentGateway`; steps 1 gateway + session, 2 webhook and processing, 3 late payment (D45) and `NeedsRefund`, 4 renter Pay button and fake checkout page, 5 docs.

| Phase | Status | Notes |
|---|---|---|
| `IPaymentGateway` + gateway implementation (fake gateway only; Paymob deferred until a client signs up) | done | D34. Step 1. `IPaymentGateway` (Core): create a checkout session, verify a webhook signature, look a transaction up (status, amount, currency come from the gateway, never from the payload). `FakePaymentGateway` (Web): in-memory sessions and transactions, webhooks signed with HMAC-SHA256 (key made at startup). `Payments:Gateway` = None (default) or Fake; Fake is allowed only in Development or on a database with the demo marker `Demo.SeededAt`, otherwise startup stops with the reason (tests for each case). `OnlinePaymentService.StartAsync` (renter, own booking): a Pending Online payment row with a random `GatewayReference` (D48) for the required amount still unpaid, session ending at the deadline and within `PendingExpiryMinutes`; unique filtered indexes on `GatewayReference` and `GatewayTransactionId` (migration `OnlinePaymentReference`). Settings refuse online payment timing without a gateway; the demo seed needs the fake gateway; `e2e.ps1` turns it on |
| Payment flow per `OnlinePaymentTiming` / `OnlinePaymentAmount` (`Advance` / `Total`); the fake gateway for the demo; gateway reference is a random Guid, not the booking id | done | D23, D48, D51, D53. Step 4. `/my/bookings`: "Pay … online" with the deadline, on a Pending request (`BeforeConfirmation`) or a Confirmed booking before pickup (`AfterConfirmation`) while the required amount is unpaid (`MyBookingDto.OnlinePaymentDue`); it opens the gateway checkout. The fake checkout `/fake-gateway/checkout?session=…` (Static SSR, 404 without the fake gateway) shows booking, amount and end time with "Pay succeeds" / "Pay fails", sends the signed webhook to `api/payments/webhook` over HTTP and sends the renter back with a one-time message (cookie, nothing in the URL). The demo seed adds the renter's confirmed booking whose advance is due online. End-to-end web test through the real host |
| Webhook Controller (signature check, idempotent) and auto-confirm | done | D5, D34, D23, D50. Step 2. `POST api/payments/webhook` (anonymous; 401 on a bad signature, 200 for every verified notice, 500 lets the gateway retry). `OnlinePaymentService.ProcessAsync` reads the transaction from the gateway and finds the payment by reference, under the car lock: failed → payment Failed, booking unchanged (the renter may try again); paid on time → counts on the current invoice and, once the required amount is in, clears the deadline; with `AutoOnPayment` a paid Pending request is confirmed when the confirm rules pass, otherwise it waits for staff as paid Pending (operations told). A transaction already applied is a no-op; racing deliveries are serialized by the row versions (test with four at once) |
| Late payment (status `Expired` or `Pending` past `ExpiresAt`): verify status/amount/currency with the gateway, re-run confirm rules incl. pickup in future and lead time; outcome by `ExpiredFromStatus` (back to Confirmed, or paid Pending in Manual mode), else `NeedsRefund` + alert; gateway session timeout <= `PendingExpiryMinutes` | done | D45, D50, D51. Step 3. A paid transaction must match the session (amount, currency) and the booking must still take it. Late (Expired, or Pending/Confirmed past `ExpiresAt`): the full confirm rules again incl. lead time, under the car lock; expired from Confirmed (or Confirmed past its deadline) → Confirmed again (a voided invoice stays void, a new one takes the payment); expired from Pending → paid Pending (operations told), or Confirmed with `AutoOnPayment`. Otherwise the money is kept as received but counts toward nothing: `NeedsRefund` with the reason in the notes (Late, AmountOrCurrency, NotAwaitingPayment, AlreadyPaid; also a second transaction for an ended session) and the new `Payment.NeedsRefund` email to operations (ar/en). The billing panel shows "Online payments to refund"; an Online refund gives that money back first (whole payments, status `Refunded`), cash/card cannot. Sessions end by the deadline and within `PendingExpiryMinutes` (step 1) |

Status: **done** (browser check deferred to Session 11, with the list below). 424 Core and 29 web tests pass after `dotnet build --no-incremental`.

Session 7 notes:
- Steps: 1 gateway interface, fake gateway, enable guard and payment session; 2 webhook controller and on-time processing; 3 late payment (D45) and `NeedsRefund`; 4 renter Pay button, fake checkout page, demo booking awaiting online payment; 5 docs.
- Decisions in final form: D34 (gateway, fake gateway and its guard, sessions, webhook, idempotency), D45 (late cases, `NeedsRefund` money and how it is cleared), D53 (demo payments through the fake gateway, nineteen bookings); Instructions §3 (`Payment`), §4 (online payment rule), §5 (online refunds, renter pays online), §6 (`OnlinePaymentTiming` needs a gateway), §12.
- Accepted change: the fake gateway is allowed only in Development or on a database with the demo marker, checked at startup after seeding; tests for each case (unit for all four, real host for refused and demo).
- The demo seed now needs `Payments:Gateway = Fake`; `./scripts/e2e.ps1` sets it. A database that already has an `OnlinePaymentTiming` keeps it; without a gateway the renter sees no Pay button and saving the settings asks for "No online payment".
- Pending online payment rows (sessions never completed) stay Pending; they count toward nothing. Several open sessions on one booking are possible; if two are paid, the second is flagged `NeedsRefund` (AlreadyPaid).
- For the Session 11 browser check: "Pay … online" on `/my/bookings` (deadline shown), the fake checkout page in Arabic and English (Pay succeeds / Pay fails, expired or used session), the one-time result message, auto-confirmation with `AutoOnPayment`, the billing panel's "Online payments to refund" and an Online refund clearing it, the settings refusal without a gateway.

## Session 8 — Notifications

Plan (approved): steps 1 retry hardening and the Admin notifications screen, 2 template editor (plain-text subject and body in one fixed branded layout, `{{Link}}` as a button, every value HTML-encoded), 3 event coverage (adds payment received to the renter), 4 scheduled reminders (`BookingReminder` table, booking row untouched), 5 docs.

| Phase | Status | Notes |
|---|---|---|
| Harden outbox retry and failed-notification handling, admin view of failures | done | D33. Step 1. A sender throws `PermanentNotificationException` when retrying cannot help (SMTP: invalid recipient address, or a 5xx refusal of the recipient or message); the dispatcher fails that row at once, other errors keep the 5 attempts with backoff. `/admin/notifications` (Admin only, checked in `NotificationAdminService`): newest first, filters for recipient or subject, status, template and company-local created day, paging, pending and failed counts; the body is never shown (account links). Retry puts a Failed row back to Pending with its attempts reset, taking the loaded version (refused if it changed). Template names are localized (`Template_*`) |
| Templates per language + editor screen | done | D57. Step 2. Templates are plain text: a one-line subject and a body where each non-empty line is a paragraph and `{{Link}}` (absolute http/https only) is a button with a label per key; every value, the template text and the company details are HTML-encoded (`EmailRenderer`), inside one fixed branded layout (logo when an absolute URL is known, company name, contact footer, `dir`/`lang` of the language). `NotificationTemplateCatalog`: per key the audience, allowed and required placeholders, button label and preview samples. `/admin/templates` (Admin only, checked in `NotificationTemplateService`): one row per key with an Edited badge per language; popup with subject, body, placeholder list, preview in a sandboxed frame (sample values, current company details), Restore default (fills the form), Save with the loaded version. Validation: unknown placeholders, `{{Link}}` in the subject, a required placeholder missing, multi-line or too-long subject (200), empty or too-long body (4000). A save affects only emails written after it. The seeder replaced every stored HTML template with the plain-text default once (`Notifications.TemplateFormat` = 2; edits not kept, accepted) and still only adds missing pairs afterwards. Error texts may show the field (`{0}`) |
| Check event coverage: every event in Instructions §7 writes an outbox row (rows are added by the session that builds each event) | done | D33. Step 3. `EventCoverageTests` maps every §7 event to its key (defaults ar/en, catalog entry) and every key to an event; each key has a feature test asserting its outbox row. The one gap, payment received, is added (accepted): `Payment.Received` to the renter for every accepted payment of kind Payment (staff cash or card in `BillingService`, online on time or late-accepted in the webhook), never for a deposit, refund, failed or `NeedsRefund` payment; tests in BillingServiceTests, PaymentWebhookTests, LatePaymentTests. Incident created stays with Session 9; the three reminders come with step 4 |
| Scheduled reminders (return reminder, overdue, payment-deadline reminder at half the window) | done | D58, D51, D25. Step 4. `BookingReminderService.SendDueAsync`, run by the worker each cycle after expiry and the car status refresh. Payment deadline (renter, `Booking.PaymentReminder` with `{{Deadline}}`): Confirmed with a running deadline, at the midpoint of confirmation → deadline, once per deadline value; a moved deadline gets a new one at its new midpoint (at once if passed); only while the deadline is ahead; never for a Pending D44 window. Return (renter, `Booking.ReturnReminder`): PickedUp, from 24 real hours before the return until the return, skipped when the pickup was less than 12 h before that moment; an extension makes a new one due. Overdue (operations, `Booking.Overdue`): PickedUp past the return plus the saved grace, once per return time, sent late whenever the job sees it. `BookingReminder` table (migration `BookingReminders`): one row per booking, kind and target time (unique, filtered), saved with its outbox row; bookings read untracked, so their version never changes (test). Tests: timing, once only, moved deadline, extension, short rental, parallel runs, both DST nights |

Status: **done** (browser check deferred to Session 11, with the list below). 485 Core and 36 web tests pass after `dotnet build --no-incremental`.

Session 8 notes:
- Steps: 1 retry hardening and `/admin/notifications`; 2 plain-text templates, fixed layout and `/admin/templates`; 3 event coverage and `Payment.Received`; 4 scheduled reminders; 5 docs.
- Decisions in final form: D33 (rewritten: languages, retry and permanent failures, Admin screen, events), D51 (reminder points to D58), new D57 (templates and layout, encoding, editor), new D58 (reminders); Instructions §3 (`NotificationTemplate`, `BookingReminder`), §5 (Admin: templates, outbox and retry), §7 (events with keys, rendering, sending, reminders), §10 (tests).
- Accepted: the stored HTML templates were all replaced by the plain-text defaults (no edits kept); `Payment.Received` added to the business services (D33 now says Session 8 fills the gaps it finds); a reminder missed while the app was down is still sent late, renter reminders only before their deadline or return.
- `IAccountLinkBuilder.PublicFileUrl` gives the logo URL for the email layout. After closing: `App:PublicBaseUrl` is required outside Development (absolute https, startup stops otherwise; D18, README environment list, tests), so worker emails always have their links and logo; only Development may leave it empty.
- After closing: Western digits and punctuation everywhere (D21): one shared `DisplayCultures` pair; Arabic is `ar-EG` with Western digits, `.` and `,` separators, `%`, `-` and no hidden direction marks in date patterns; used by request localization (pages, invoices, Blazor circuits) and by the emails (tests: the culture, an Arabic booking email and its operations copy, the Arabic `/cars` page).
- Message bodies are never shown; an Admin who needs to know what a renter received opens the template preview.
- First run on a database with PickedUp bookings already overdue sends their overdue alerts at once (once each).
- Carried to Session 9: `Incident.Created` to operations (key, defaults, catalog entry and the coverage map row).
- Carried to Session 10: the failed-notifications count on the dashboard next to the other needs-action items. Done in Session 10 (D60).
- For the Session 11 browser check: `/admin/notifications` (filters, counts, Retry on a failed row, ar/en, phone width), `/admin/templates` (Edited badge, popup with preview in the sandboxed frame in Arabic RTL and English, Restore default, the placeholder errors), a real email in the smtp4dev inbox in both languages (logo, button, footer, RTL), and the reminders with the demo data (payment-deadline and overdue rows on `/admin/notifications`).

## Session 9 — Incidents

Plan (approved, with changes: "Open a repair record" in the editor, `INC-` numbers, delete only by Admin while Open): steps 1 incident reports, files, status flow and the repair option, 2 the new-incident email, 3 docs.

| Phase | Status | Notes |
|---|---|---|
| Incident reports with photos and status flow | done | D59, D29, D31, D12, D17. Step 1. `Incident` (migration `Incidents`, sequence `IncidentNumbers`, `INC-{local year}-{000000}`), `IncidentService`: all staff view; Admin/Operations/Reception report; Admin/Operations edit and move Open → UnderReview → Closed or Open → Closed (Closed final, files still allowed), with the loaded version; Admin deletes only an Open incident (soft delete with files). Optional link to a PickedUp/Completed booking of the car, the rental covering the occurred time preselected. Occurred time not in the future. Files: photos 8 MB or PDF 10 MB (`UploadKind.IncidentFile`), 12 per incident (`Uploads:MaxFilesPerIncident`), Reception adds only while Open, only Admin removes. "Open a repair record" (pre-ticked for High, optional): open Repair record from now under the car lock, linked, once per incident, held bookings emailed to operations, car status refreshed. `/admin/incidents` (search, status and severity filters, Start review / Close / Delete on the row), incident popup, "Incidents" section with "Report incident" in the booking popup (PickedUp/Completed). Car delete blocked by incidents |
| Notify operations on new incident | done | D33, D57. Step 2. `Incident.Created` to `Notifications.OpsEmails` in `DefaultLanguage`, same transaction; placeholders `{{IncidentNumber}}`, `{{Car}}`, `{{Occurred}}`, `{{Severity}}`, `{{Location}}`, `{{Number}}`, `{{Description}}`, `{{ReportedBy}}`, `{{Link}}` ("Open incidents" button to `/admin/incidents`, new `IAccountLinkBuilder.PageUrl`). ar/en defaults, catalog entry and samples, editor name, event coverage row. Nothing on edits or status changes |

Status: **done** (browser check deferred to Session 11, with the list below). 504 Core and 48 web tests pass after `dotnet build --no-incremental`.

Session 9 notes:
- Steps: 1 incidents, files, status flow and the repair option; 2 the new-incident email; 3 docs.
- Decisions in final form: new D59 (incidents); D17 (incident file limits), D29 (`INC-` numbers), D31 (repair records from a return or an incident skip the warning and email the list), D33 (event list), D57 (incident placeholders); Instructions §3 (`Incident`), §4 (incident rule), §5 (incident roles), §7 (`Incident.Created`), §10 (tests).
- The repair record opened from an incident starts at the save time (not the occurred time), so it never reaches back over rentals that already happened; a rental still out with the car shows up among the bookings in the operations email.
- Deleting an incident keeps the repair record opened from it (managed on the maintenance screen).
- The incident popup is hosted outside the booking popup (like the invoice popup), so Escape closes only the top one.
- After closing (accepted): every operations email has an "Open" button (`IAccountLinkBuilder.PageUrl`) to its staff list: `/admin/bookings` for new booking, paid awaiting confirmation, payment needs refund and overdue; `/admin/maintenance` for the overlap email; `/admin/incidents` for a new incident (D57). Template format 3: stored operations templates still equal to the previous default got the button; edited ones were kept (Restore default adds it). Tests: the button in each feature test's outbox row, a catalog rule for every operations key, the seeder upgrade.
- For the Session 11 browser check: `/admin/incidents` per role (Accountant view only; Reception reports, adds files while Open, no edit; Admin delete only on Open rows), filters, Start review / Close confirmations, the editor (booking preselected from the time, High ticks "Open a repair record", files with the 12 limit, PDF police report), the repair record on `/admin/maintenance` and the car hidden from `/cars`, "Report incident" from the booking popup, the `Incident.Created` email in smtp4dev (ar/en, button), the "Open" button in the other operations emails (bookings, maintenance), all in Arabic and English and at phone width.

## Session 10 — Reports and dashboard

Plan (approved, with changes: CSV export per report through a Controller, one inline-SVG daily revenue chart on the dashboard and the revenue report, no auto-refresh): steps 1 dashboard service, 2 dashboard page with the chart, 3 report service, 4 reports page and CSV export, 5 docs.

| Phase | Status | Notes |
|---|---|---|
| Dashboard (today pickups/returns, fleet status, overdue, revenue snapshot, needs-action list: paid bookings awaiting confirmation, payments flagged `NeedsRefund`, overdue returns that put the next booking at risk, held bookings overlapped by a maintenance record (incl. damage at return) that still need a new car, failed notifications); "today" is the company-local day | done | D50, D52, D31, D33. Steps 1-2. `DashboardService` (Core `Reports/`), roles decided in the service (Admin all; Operations no money; Accountant money and `NeedsRefund`; Reception today, fleet, overdue, Pending requests; failed notifications Admin only). Today's Confirmed pickups (still holding) and PickedUp returns on the local day; active cars by status; overdue past the saved grace with the car's next held booking, at risk when its pickup minus the turnaround is within 24 h; paid Pending (required payment in, always listed, old highlighted) and unpaid Pending without a deadline older than 24 h; `NeedsRefund` money; held bookings overlapped by maintenance with the turnaround; failed outbox count; revenue today, month to date and the last 30 days (invoiced = non-void invoice totals by issue day; collected = Payment + DepositApplied − Refund, succeeded, never `NeedsRefund`). Tests incl. local-day edges and a DST day. Step 2: `/admin` page (stat cards, needs-action list, today's pickups and returns, fleet badges, 30-day chart for money roles; View opens the booking popup; Reload, no auto-refresh); `RevenueChart` (inline SVG, mirrored in Arabic, tooltips, hidden figures table); web test per role |
| Basic reports (bookings, revenue, payments, car utilization, incidents) with date filters | done | D60, D5. Steps 3-4. `ReportService` (Core): bookings by pickup day (every staff role), revenue by invoice issue day with paid and balance per invoice and the daily series, payments by method with the deposit apart and `NeedsRefund` listed but not counted (Admin, Accountant), car utilization from the handovers clipped to now and incidents by occurred time (Admin, Operations); inclusive company-local days, default current month, at most 366. `/admin/reports`: tabs per role, report and days in the query string, summaries, the chart on revenue, paged rows (50) with View for bookings, print. CSV export `ReportExportController` (`reports/export`): every row, same role checks, UTF-8 with BOM, headers in the page language, invariant numbers, local `yyyy-MM-dd HH:mm`, formula-safe text; columns shared with the page (`ReportTables`). Core and web tests |

Status: **done** (browser check deferred to Session 11, with the list below). 532 Core and 54 web tests pass after `dotnet build --no-incremental`.

Session 10 notes:
- Steps: 1 dashboard service, 2 dashboard page and chart, 3 report service, 4 reports page and CSV export, 5 docs.
- Decisions in final form: D5 reworded (Controllers are for external callers and for file downloads: private files, report CSV exports), new D60 (dashboard and reports); D31, D33, D44, D50 point to D60 for the dashboard items; Instructions §2 (Controllers), §4 (dashboard and reports rule), §5 (dashboard and reports per role), §10 (tests); CLAUDE.md controller rule matches D5.
- Accepted: "collected" includes the deposit applied to an invoice at return (it paid the invoice); the deposit held is never revenue. The 24-hour thresholds (old Pending, at-risk window) are fixed in code, not settings.
- A corrected invoice (void and reissue, D8) counts on the reissue day, so the revenue of past days can move after a correction.
- Car utilization counts only cars active today plus retired cars with rentals in the range; a car added in the middle of the range is measured over the whole range.
- The old dashboard placeholder strings (`Admin_Placeholder`, `Admin_YourRoles`) were removed.
- For the Session 11 browser check: `/admin` per role (Admin, Operations, Accountant, Reception) with the demo data (needs-action items, overdue with at-risk highlight, maintenance overlap from the demo repair, fleet badges, revenue cards), the chart in Arabic RTL and English and at 390 px (labels readable, tooltips), View opening the booking popup and Reload; `/admin/reports` every tab per role, from/to and the range messages, paging, View, print, the CSV opened in Excel in Arabic and English (BOM, headers, digits, dates).

## Session 11 — Hardening and delivery

| Phase | Status | Notes |
|---|---|---|
| Permission review against the role matrix | pending | |
| Security pass (uploads, private files, rate limiting, secrets) | pending | D17, D18 |
| i18n pass (no hardcoded strings, RTL/mobile check) | pending | |
| Seed script, README, environment variables, backup note | in progress | D38, D61. Done: deployment guide `deploy/README.md`, `deploy/.env.example` (every setting), `backup.sh` / `restore.sh` and the systemd timer. Left: the root README environment list in final form; a migration step for client deployments (the database port is not published; until then `DB_MIGRATE_ON_STARTUP` after a backup) |
| Public demo deployment with daily reset (`Demo:ResetDaily`); demo flags off in client deployments | in progress | D53, D61. Done: `Dockerfile`, `deploy/` (compose: app, SQL Server 2022 Express, Caddy; `db-init` login; Caddyfile; `.env.example`); compose defaults are the client values, the demo `.env` turns the flags on; `seed/demo-photos/` is in the image. Verified locally with Docker: build, start, demo seed (10 s), HTTPS through Caddy (http → https, HSTS, `Secure` auth cookie), sign-in through the login form, rate limiting per real client IP with spoofed `X-Forwarded-For` ignored, domain alias to Caddy for the fake webhook, the reset worker (drop, recreate, seed, uploads emptied, keys kept) as `carrental_app`, backup with `RESTORE VERIFYONLY`, restore. Left (user): the server, DNS, `.env` secrets, first start, then `docs/browser-checklist.md` §7 |
| Full browser check of all screens (ar/en, phone width 390 px), run with `./scripts/e2e.ps1` (D54) | pending | One-pass list grouped by screen in `docs/browser-checklist.md` (Sessions 1–10, incl. the deferred Session 5–10 lists and the demo screenshots) |
| Final test run and client handover | pending | |

Session 11 notes:
- Hosting of the public demo decided (D61): one 4 GB Linux VPS, Docker Compose with the app, SQL Server 2022 Express and Caddy; Mailtrap sandbox for email. Files in `deploy/`, guide in `deploy/README.md`.
- Forwarded headers (carried from Sessions 1 and 2) are set by `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` in the compose file, safe because only Caddy can reach the app port (D61); no code change.
- Mailtrap: each demo seed writes 55 emails (about 1,700 a month with nightly resets); beyond the plan's sandbox quota they end as Failed rows on `/admin/notifications`. Choose the plan or accept it.
- `&1` at the repository root is an empty file committed by mistake (a shell redirect); not removed yet.

## Open items

Product build (no client yet): Paymob in test mode, email to a test SMTP inbox, no SMS/WhatsApp provider, role matrix as written (D53).

Deferred (not scheduled yet):
- Real online payment gateway (Paymob unless the client chooses otherwise) behind `IPaymentGateway`, when a client signs up (D34): checkout session, webhook signature (HMAC as Paymob defines it), transaction lookup by id, refund in the gateway dashboard; same webhook endpoint and processing, same tests run against it with the provider's sandbox. The fake gateway stays for Development and the demo only.
- Make and Model as managed lists: a `Make` table, a `Model` table linked to `Make`, and `Car` linked to `Model`, chosen from dropdowns in the car screen instead of typed text, so the same make is never stored with different spellings. The public filters (D1) then read makes and models from these tables. Needs a migration of the existing text values; decide when to schedule it.

Per client deployment:
- Confirm the online payment provider (D34) and build it behind `IPaymentGateway` (see Deferred); `Payments:Gateway` stays None until then, never Fake.
- Confirm SMS/WhatsApp provider, if any (D33).
- Confirm the role matrix.
- Confirm deposit amounts per category and the advance percent (D23, D40).
