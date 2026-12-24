# Instructions

Scope, domain model and rules for the CarRental MVP. Settled decisions are in `decisions.md` (referenced as D#). Where this file and `decisions.md` disagree, `decisions.md` wins and this file must be fixed.

## 1. Product scope (MVP)

Browser-only web app (desktop + mobile), Arabic default with English, for one car rental company.

In scope:
1. Public car listing with filters and date search (photos, price, category) and booking request (D64, D67)
2. Fleet management
3. Customers and renter accounts
4. Bookings (online and by staff) and extension
5. Pickup / return handovers
6. Car status tracking and maintenance
7. Invoices and payments (cash + online)
8. Incident reports
9. Users and roles
10. Basic reports and a simple dashboard
11. Notifications (email always; SMS/WhatsApp through the sender interface)
12. Settings screen

Out of scope: mobile app, external system integrations (design allows it later), multi-branch, multi-tenant, official e-invoicing, full audit log, driver management (driver is only a priced add-on), automated refunds.

## 2. Solution layout

```
src/CarRental.Core/      # all business logic, AppDbContext, migrations
  Data/ (AppDbContext, Configurations/, Migrations/, Seed/)
  Fleet/ Customers/ Bookings/ Handovers/ Maintenance/ Billing/
  Incidents/ Notifications/ Users/ Reports/ Attachments/ Settings/ Common/
  DependencyInjection.cs   # AddCore
src/CarRental.Web/       # Blazor Web App
  Components/ (Layout/, Shared/, Pages/<Feature>/)
  Controllers/             # webhook, private files, report CSV exports, future external API (D5)
  Infrastructure/          # Payments/, Notifications/, Storage/, Background/
  Resources/               # resx (ar default, en)
tests/CarRental.Core.Tests/   # business rules (D37)
tests/CarRental.Web.Tests/    # page flows through the real app (WebApplicationFactory, D37)
```

Each Core feature folder holds its entities, enums, service(s) and Dtos (suffix `Dto`).

## 3. Entities

All entities, including child tables, inherit the base entity (D47) and are soft deleted (D8). Ids are `int`, except `Notification`, `Attachment` and `StaffAlert` (`long`); Identity user and role ids are `int` (D47). Enums are stored as strings or small ints, consistently.

**Fleet**
- `CarCategory`: `NameAr`, `NameEn`, `Slug` (unique among non-deleted, lowercase a-z/0-9/hyphens; generated from `NameEn` on create, editable, unchanged when the name changes; used by the public filter, D48), `DepositAmount` (fixed security deposit, may be 0; D40)
- `Car`: `PlateNumber`, `NormalizedPlate` (trimmed, spaces removed, upper-invariant; unique, filtered on `IsDeleted = 0`, D32), `Make`, `Model`, `Year` (1990 to next year), `Color` (optional, one of a fixed list: White, Black, Silver, Gray, Red, Blue, Green, Beige, Brown, Other; stored by name, shown in ar/en through the resources; a dropdown in the car editor), `CategoryId`, `DailyPrice` (> 0), `Mileage` (≥ 0), `Status` (Available, Booked, Rented, Maintenance, OutOfService; display only, derived from bookings and maintenance in that order except OutOfService first; staff set only Available/OutOfService, D32), `IsActive` (false = retired, hidden everywhere), `IsFeatured` (shown in the home page "Featured" section, D64)
- `CarImage`: `CarId`, `Path` (webp, max 1600 px), `ThumbnailPath` (webp, 400 px), `IsPrimary`, `SortOrder` (public gallery with a real FK; every other file is an `Attachment`, D17)
- A category with non-deleted cars cannot be deleted.

**Customers**
- `Customer`: `FullName`, `Phone` (required for every customer), `Email` (optional), `NormalizedEmail` (trimmed, upper-invariant; unique when present, filtered on `IsDeleted = 0`, D15), `NationalId`, `LicenseNumber`, `LicenseExpiry`, `DateOfBirth`, `PreferredLanguage` (ar/en), `IsBlacklisted`, `BlacklistReason`, `BlacklistedAt`, `Notes` (internal), `ApplicationUserId` (nullable). `NationalId` (national ID or passport) and `LicenseNumber` are stored normalized and unique when present (D15)
- Created at registration together with the account, or an existing unlinked staff-created customer with the same normalized email is linked instead (D15); license fields stay empty until the renter completes them
- Staff creation and edit block duplicate email, national ID and license number; duplicate phone is a warning only; the renter gets a generic "please contact us" message (D15)
- License data is complete when national ID, license number, license expiry and date of birth are filled in; an expired license and an age below `MinRenterAge` are warnings until confirmation, or force a driver when the driver service is on (D16)
- Blacklist: Admin and Operations, from its own row button and popup on the customers table (not the edit window); reason required when blacklisting, the popup shows reason and date when blacklisted; the row shows a blacklisted badge; never shown to the renter; it blocks confirmation (D16)
- Date of birth is filled from an Egyptian national ID (14 digits, D16) and stays editable; passports need it typed
- Delete is a soft delete together with the customer's documents, blocked while the customer has a login account
- License and ID images are `Attachment` rows (private, `Kind` License / NationalId / Other, D17)

**Bookings**
- `Booking`: `Number`, `CustomerId`, `CarId`, `PickupDate`, `ReturnDate`, `DailyPrice`, `WithDriver`, `DriverDailyFee`, `WithDelivery`, `DeliveryAddress`, `DeliveryFee`, `WithCollection`, `CollectionAddress`, `CollectionFee` (D66), `RentalDays`, `Subtotal`, `TaxPercent`, `TaxAmount`, `TotalAmount`, `DepositAmount` (copied from the category, D40), cancellation policy snapshot (D11): `CancellationFeeMode`, `CancellationFeeValue`, `FreeCancellationHours`, `CancellationFeeTaxable`, `Status`, `ExpiredFromStatus` (nullable; `Pending` or `Confirmed`, set when the booking expires, D34), `Source` (Website, Staff), `ExpiresAt` (nullable; set while online payment is awaited, D44, or at confirmation when a payment deadline applies, D44; cleared when the required payment succeeds), `ConfirmedAt`, `CancelledAt`, `CancellationReason`, `CancellationFeeAmount`, `CancellationFeeTax`, `CancellationTakenFromPaid` and `CancellationRefund` (calculated once at cancellation from the amounts paid, D24), `Notes`, `GraceMinutes` and `LateFeePerHour` (snapshots, D11), `LateHours` and `LateFeeAmount` (calculated once at return, D25)

**Handovers**
- `Handover`: `BookingId`, `Type` (Pickup, Return; one of each per booking), `Odometer`, `FuelLevel` (Empty, Quarter, Half, ThreeQuarters, Full), `DamageNotes`, `HandledByUserId`, `HandledAt` (actual pickup or return time), `MaintenanceRecordId` (return with damage that needs repair); photos in `Attachment` (D56)

**Maintenance**
- `MaintenanceRecord`: `CarId`, `Type` (Service, Repair, Inspection, Other), `StartDate`, `EndDate` (nullable while open), `Cost` (optional, ≥ 0, never invoiced), `Notes`; files are private `Attachment` rows. A record blocks booking for its period plus the turnaround; an open record blocks from its start until closed. A record that newly overlaps held bookings needs staff to accept a warning and emails operations the booking numbers. A return handover with damage that needs repair opens one (D31).

**Billing**
- `Invoice`: `Number` (`INV-{local year}-{000000}`), `Type` (Rental, CancellationFee; D39), `BookingId`, `CustomerId`, `CustomerName`, `CustomerPhone`, `CustomerNationalId` and company details (`CompanyNameAr`, `CompanyNameEn`, `CompanyPhone`, `CompanyEmail`, `CompanyAddress`, `TaxRegistrationNumber`, `CompanyLogoPath`) as snapshots, `IssueDate`, `TaxPercent` (the booking's saved rate), `Subtotal`, `TaxAmount`, `Total`, `Status` (Issued, PartiallyPaid, Paid, Void), `VoidedAt`, `VoidCause` (Cancellation, NoShow, Expiry, Reassign, Correction), `VoidReason`. The deposit is never part of these amounts (D40). A booking has at most one non-void invoice at a time (D39).
- `InvoiceLine`: `InvoiceId`, `Kind` (Rental, Driver, Extension, DriverExtension, LateFee, CancellationFee, Extra), `Description` (Extra lines only; other labels come from the resources), `Quantity`, `UnitPrice`, `Amount`, `IsTaxable`, `SortOrder`. Tax = `TaxPercent` × sum of taxable lines, rounded once (D39)
- `Payment`: `BookingId` (always), `InvoiceId` (the booking's current invoice for Payment, DepositApplied and Refund; null while there is none; always null for Deposit and DepositRefund, D39, D40), `Amount` (positive; the kind gives the direction), `Method` (Cash, Card, Online), `Kind` (Payment, Deposit, DepositApplied, Refund, DepositRefund), `Status` (Pending, Succeeded, Failed, Refunded), `GatewayReference` (random Guid sent to the gateway, unique, D48), `GatewayTransactionId` (unique), `PaidAt`, `NeedsRefund` (online money that could not be accepted; counts toward nothing until refunded, D34), `Notes`

**Incidents**
- `Incident`: `Number` (`INC-{local year}-{000000}`, D29), `CarId`, `BookingId` (nullable; a PickedUp or Completed booking of the same car), `OccurredAt`, `Location`, `Description` (required), `Severity` (Low, Medium, High), `Status` (Open, UnderReview, Closed), `ClosedAt`, `EstimatedCost` (optional, never invoiced), `PoliceReportNumber`, `MaintenanceRecordId` (the Repair record opened from it, if any); photos and PDF files in `Attachment` (D59)

**Notifications**
- `Notification` (long id): `Channel` (Email, Sms, WhatsApp), `Recipient`, `Subject`, `Body` (rendered when written; never logged), `TemplateKey`, `Language` (ar/en, chosen when written, D33), `Status` (Pending, Sent, Failed), `Attempts`, `NextAttemptAt` (retry backoff), `CreatedAt`, `SentAt`, `Error`, `RelatedEntityType`, `RelatedEntityId` (long), `IsDemoSeed` (written by the demo seed, stored as sent, never sent; D53)
- `NotificationTemplate`: `Key`, `Language`, `Subject`, `Body` (plain text with placeholders `{{Name}}`, one paragraph per line, `{{Link}}` as a button, shown in the fixed branded layout; unique per key and language; D33)
- `BookingReminder`: `BookingId`, `Kind` (PaymentDeadline, Return, Overdue), `TargetAt` (the deadline or return it is about), `SentAt`; unique per booking, kind and target time (D58)

**Shared / Settings**
- `Attachment` (long id): `EntityType`, `EntityId` (long), `Kind` (Other, License, NationalId), `Path`, `OriginalFileName`, `ContentType`, `Size`, `IsPrivate`, `UploadedAt`
- `RentalSettings` (single row): see section 6
- `AppSetting`: `Key`, `Value`

**Users**
- `ApplicationUser` (Identity): `FullName`, `IsActive`. Roles: Admin, Operations, Accountant, Reception, Customer.

## 4. Booking lifecycle (D30)

| From | To | Who / when |
|---|---|---|
| (new) | Pending | Renter online or staff |
| (new) | Confirmed | Staff only, with "Confirm now" on create: the confirm rules apply; if any fails nothing is created |
| Pending | Confirmed | Staff, or automatically per `ConfirmationMode` (D23) |
| Confirmed | PickedUp | Staff record the pickup handover, from the pickup day (D56) |
| PickedUp | Completed | Staff record the return handover; late hours and fee stored (D25); late fee and extra charges added to the rental invoice, which is then final (D39) |
| Pending | Cancelled | Renter or staff, free, any time; any paid amount is fully refunded (D24) |
| Confirmed | Cancelled | Renter online until pickup time, or staff; fee per D24 after the free window |
| Pending | Expired | System only, when online payment is awaited and `PendingExpiryMinutes` passes (D44) |
| Confirmed | Expired | System only, when a payment deadline (`ConfirmedPaymentDueHours`) passes without the required payment; invoice voided, no fee (D44) |
| Expired | Confirmed | Late-payment webhook when the booking expired from Confirmed (or from Pending with `AutoOnPayment`) and all confirm rules pass; or staff manually without the lead-time limit (D34) |
| Expired | Pending | Late-payment webhook when the booking expired from Pending, `ConfirmationMode` is Manual and all confirm rules pass; waits as paid Pending for staff (D44, D34) |
| Confirmed | NoShow | Staff, after pickup time + the booking's saved `GraceMinutes` (D25); charged like a late cancellation (D24) |

Rules:
- Confirm requires: customer not blacklisted, license data complete and valid through the return date and minimum age met (skipped for a booking with driver, D16), car active and not OutOfService, car still available (re-check overlap) (D31).
- Driver (D16): with the service on, a booking whose renter would fail the license rules for its dates is made with a driver (forced, locked in the forms); the choice is fixed at creation.
- Create, extend and reassign use D31 (transaction + lock + overlap check including the turnaround buffer).
- Limits (D42): pickup not in the past, `MinRentalHours`, return after pickup, `MinLeadTimeMinutes` for online bookings (staff exempt).
- Extension (D28): staff only, from Confirmed or PickedUp; `ReturnDate` can only move later, on a 30-minute step and into the future; recalculates days (with the booking's saved `GraceMinutes`, D25) and totals using the booking's saved `DailyPrice` and driver fee; blocked on overlap with another booking or maintenance.
- Reassign car (D43): Pending or Confirmed only, staff only, to another car that is active and not OutOfService, same overlap check under the new car's lock, saved price kept unless staff chooses to recalculate (new car's daily price and category deposit; days, driver fee, tax rate and cancellation policy stay).
- Cancellation (D24): Pending is free; Confirmed after the free window is charged the fee (fixed or percent, capped at the rental total), shown to the renter before confirming; taken from the amounts already paid first, the remainder refunded, unpaid fee invoiced as a `CancellationFee` invoice (D23, D39). The fee is before tax; tax follows `CancellationFeeTaxable`; fee, tax, deducted and refunded amounts are calculated once at cancellation and stored on the booking.
- Expiry (D44): `ExpiresAt` is set when online payment is awaited before confirmation, or at confirmation when `ConfirmedPaymentDueHours` is above 0, and cleared when the required payment succeeds (online, or cash/card recorded by staff). A paid Pending booking waits for staff without expiring; operations are notified and the dashboard highlights it. Availability ignores expired bookings; the BackgroundService marks them `Expired` (and voids the invoice of an expired Confirmed booking). Late payment after expiry follows D34.
- Payment deadline (D44): cleared when the payments reach the required amount (advance percent or total, D23); no payment can be recorded once it has passed; staff can move a running deadline later (not after the pickup) or waive it; a passed deadline goes through Expired → Confirmed (D34); pickup is never blocked by an unpaid balance, the pickup and return forms show it; a reminder is sent at half the window.
- Late return (D25): hours from `ReturnDate` once `ReturnDate + GraceMinutes` has passed, real elapsed time, rounded up, × `LateFeePerHour`, capped at a day's rate per started 24 hours; grace and fee per hour are the booking's saved values (D11).
- Pricing: `RentalDays` per D25 (24-hour blocks on company-local wall-clock time, extra day only beyond `GraceMinutes`; D52). Subtotal = days × (`DailyPrice` + driver fee if `WithDriver`) + the delivery and collection fees when chosen (D66); tax per D39 on the subtotal and fee lines only; all snapshotted (D11).
- Deposit (D40): amount from the car's category, collected by staff at pickup (never online), held separately, excluded from invoice totals and tax; at return it is refunded or applied to unpaid amounts.
- Online payment amount (D23): `Advance` (`AdvancePercent` of the booking total) or `Total`; both are normal payments allocated to the rental invoice.
- Online payment (D34): the renter pays from `/my/bookings` ("Pay … online", with the deadline) what is still required, while a Pending request awaits it (`BeforeConfirmation`) or a Confirmed booking is before pickup and its deadline (`AfterConfirmation`); the rest is paid at pickup. The webhook verifies the signature, reads the transaction from the gateway, is idempotent and runs under the car lock. On time: failed changes nothing; paid counts on the invoice, clears the deadline once the required amount is in, and with `AutoOnPayment` confirms a request that passes the confirm rules (else paid Pending for staff). Late (Expired, or Pending/Confirmed past `ExpiresAt`): the full confirm rules again incl. the lead time; then back to Confirmed, or paid Pending (Confirmed with `AutoOnPayment`). Anything that cannot be accepted (late and a rule fails, other amount or currency, booking closed or paid meanwhile, a second transaction) is kept as `NeedsRefund` money that counts toward nothing, and operations are emailed; an Online refund recorded by staff after refunding in the gateway dashboard clears it.
- Invoice (D39): created at Confirmed; extension days, late fee and staff extra charges are added as lines until Completed; final at Completed; voided on cancellation, no-show, expiry from Confirmed and reassign with a new price. Tax is the saved rate × the taxable lines, rounded once.
- Handovers (D56): pickup from the company-local pickup day (early pickup keeps the booked dates), refused while the payment deadline has passed, while the car is still out with another renter or in maintenance, or (early) while another booking still holds it; confirm rules run again; odometer not below the car's mileage; clears `ExpiresAt`. Return at now or an earlier entered time (not future, not before pickup), odometer not below the pickup reading, late fee per D25 with the saved values; damage that needs repair opens an open Repair `MaintenanceRecord` (D31). Photos: up to 12 per handover, 8 MB each, private, stored as uploaded. Pickup sets the car to Rented; return sets it back to Available, or Maintenance when a repair record was opened. Car status order (D32): OutOfService (staff, kept), Rented, Maintenance (record active now), Booked (Confirmed, pickup today or passed), Available; recalculated after each change and on every worker cycle.
- Public search and booking page (D64, D67): `/cars` lists every active, not OutOfService car, booked or not, with the filters in a side panel on the start side (right in Arabic, left in English; a drawer behind a "Filter" button on phones). All filters are optional query-string values: pickup and return, category slugs, makes, models, year from/to, color (dropdown of the fixed color list, sent by name, any case; an unknown value is ignored), mileage from/to, daily price from/to. Category, make and model are multi-select (repeated keys, any value matches, case-insensitive) built from the visible cars; the model list shows only models of the selected makes (all when none), and selected models that no longer match the selected makes are dropped. With both dates only cars free for them are listed (overlap with turnaround, D31) with the total; without dates the daily price; one date alone is refused. Each car card links to `/book/{slug}` (D48) with the dates when set. `/book/{slug}` (open to everyone; only "Send request" needs a signed-in renter, and the choices are kept in the browser for 24 hours, D1) keeps the dates editable in the range picker with the car's busy days (D65), re-prices on change, shows the car's busy periods for the next 60 days (start and end incl. turnaround, merged, no customer data), and keeps the page with a message when the dates break the limits (D42) or conflict; sending decides under the lock (D31) and checks the pending limit. After sending, `/my/bookings` shows a one-time "request sent" message; nothing goes in the URL (D48).
- Availability (D31): a car is bookable only if `IsActive` and not `OutOfService`, with no overlapping booking or maintenance record (turnaround included; an open record blocks until closed; saving a record takes the car lock). A PickedUp booking past its `ReturnDate` occupies the car until now (effective end = later of `ReturnDate` and the current time); the dashboard flags the next booking at risk.
- Incidents (D59): number from a sequence; optional link to a PickedUp or Completed booking of the car (the rental covering the occurred time is preselected); occurred time not in the future; status Open → UnderReview → Closed or Open → Closed, Closed final (files can still be added); delete by Admin only while Open; "Open a repair record" (pre-ticked for High, optional) opens an open Repair `MaintenanceRecord` from now under the car lock and emails operations the held bookings it overlaps, like damage at return (D31, D56); otherwise an incident never blocks the car; a car with incidents cannot be deleted; operations are emailed when an incident is created.
- NoShow (D24): staff only, after pickup time + the booking's saved `GraceMinutes` (D25). The fee (D24 mode and value, no free window) is calculated once and stored; the rental invoice is voided, the fee is billed as a `CancellationFee` invoice, taken from paid amounts first, the remainder refunded.
- Dashboard and reports (D60): read only, sections and reports per role decided in the services, company-local days. Dashboard: today's pickups and returns, fleet status, overdue rentals with the next booking at risk (pickup minus turnaround within 24 h), paid Pending requests and unpaid ones older than 24 h, online payments to refund, held bookings overlapped by maintenance, failed messages (Admin), revenue today, month to date and a 30-day chart. Invoiced = non-void invoice totals by issue day; collected = Payment + DepositApplied − Refund, never the deposit or `NeedsRefund` money. Reports (bookings, revenue, payments, car utilization, incidents) take inclusive from/to days in the query string (default the current month, at most 366 days); CSV export of every row through a Controller (UTF-8 with BOM, headers in the page language, Western digits, formula-safe text).

## 5. Roles and permissions (D14)

| Capability | Admin | Operations | Accountant | Reception | Customer |
|---|:-:|:-:|:-:|:-:|:-:|
| Settings, users and roles | ✔ | | | | |
| Cars, categories, images | ✔ | ✔ | | view | |
| Maintenance | ✔ | ✔ | | view | |
| Customers (view/edit), customer documents | ✔ | ✔ | view | ✔ | own profile and documents |
| Blacklist a customer | ✔ | ✔ | | | |
| Deactivate / reactivate a renter's login | ✔ | | | | |
| View bookings | ✔ | ✔ | view | ✔ | own |
| Bookings: create / edit / confirm | ✔ | ✔ | | ✔ | create/cancel own |
| Cancel / no-show | ✔ | ✔ | | ✔ | own, until pickup (fee per D24) |
| Extend booking (D28) | ✔ | ✔ | | ✔ | |
| Handovers, incl. collecting the deposit at pickup and settling it at return (D40) | ✔ | ✔ | | ✔ | |
| View invoices and payments | ✔ | ✔ | ✔ | ✔ | own |
| Record payments (cash, card) | ✔ | | ✔ | cash only | |
| Refunds (cash, card, online; an online refund also clears online money to refund, D34), invoice corrections (void + reissue, D8) | ✔ | | ✔ | | |
| Pay online (D34) | | | | | own booking, while a payment is awaited |
| Incidents (D59): report, edit and status; delete only Admin and only while Open; removing a file only Admin | ✔ | ✔ (no delete) | view | view, create, add files while Open | |
| Dashboard (D60): today, fleet, overdue, Pending requests, maintenance overlaps, online payments to refund, revenue, failed messages | ✔ (all) | ✔ (all but money and failed messages) | revenue, online payments to refund | today, fleet, overdue, Pending requests | |
| Reports (D60) with CSV export: bookings; revenue and payments; car utilization and incidents | ✔ | bookings, utilization, incidents | bookings, revenue, payments | bookings | |
| Notification templates (D33), outbox messages and retry of failed ones (D33) | ✔ | | | | |

Staff alerts (D72): who gets the in-app alert for each operations event (the active staff users in these roles when it happens; mirrored in `StaffAlertRoles`).

| Event | Admin | Operations | Accountant | Reception |
|---|:-:|:-:|:-:|:-:|
| New booking | ✔ | ✔ | | ✔ |
| Paid booking awaiting confirmation | ✔ | ✔ | | ✔ |
| Online payment needs a refund | ✔ | | ✔ | |
| Overdue return | ✔ | ✔ | | ✔ |
| Maintenance overlapping bookings | ✔ | ✔ | | |
| New incident | ✔ | ✔ | | |

Adjust the matrix if the client asks; keep it as the single source of truth and mirror it in code constants.

## 6. Settings (`RentalSettings`) (D22–D25, D16, D39)

Single row, created by the migration with the defaults below. The deposit amount is per `CarCategory` (D40). Business values (tax, fees) default to 0 and are set per client.

| Setting | Default | Validation |
|---|---|---|
| `GraceMinutes` (D25) | 60 | 0 – 1439; copied to each new booking, which then uses its saved value for extension days, no-show time and late billing (D11) |
| `LateFeePerHour` (D25) | 0 | ≥ 0; copied to each new booking (D11) |
| `TurnaroundMinutes` (D31) | 60 | ≥ 0 |
| `MinRentalHours` (D42) | 24 | ≥ 1 |
| `MinLeadTimeMinutes` (D42) | 120 | ≥ 0 |
| `MaxPendingPerCustomer` (D42) | 2 | 1 – 20; staff bookings exempt |
| `PendingExpiryMinutes` (D44) | 30 | 5 – 1440 |
| `ConfirmedPaymentDueHours` (D44) | 24 | ≥ 0 (0 = no deadline); only used with `OnlinePaymentTiming = AfterConfirmation` (the screen disables it otherwise) |
| `TimeZoneId` (D52) | `Africa/Cairo` | must exist on the server; changeable only while no bookings exist (including soft-deleted ones) |
| `FreeCancellationHours` (D24) | 24 | ≥ 0 |
| `CancellationFeeMode` (D24) | Percent | Fixed \| Percent |
| `CancellationFeeValue` (D24) | 0 | ≥ 0; ≤ 100 when Percent |
| `CancellationFeeTaxable` (D24) | true | |
| `TaxPercent` (D39) | 0 | 0 – 100 |
| `DriverEnabled`, `DriverDailyFee` (D16) | false, 0 | fee ≥ 0 |
| `DeliveryEnabled`, `DeliveryFee`, `CollectionFee` (D66) | false, 0, 0 | fees ≥ 0, fixed per trip, taxable |
| `ConfirmationMode` (D23) | Manual | `AutoOnPayment` requires `OnlinePaymentTiming = BeforeConfirmation` |
| `OnlinePaymentTiming` (D23) | None | anything but None needs a payment gateway (`Payments:Gateway`, D34); the screen refuses it otherwise |
| `OnlinePaymentAmount` (D23) | Total | Advance \| Total |
| `AdvancePercent` (D23) | 0 | 1 – 100 when `OnlinePaymentAmount = Advance`, else 0 – 100 |
| `MinRenterAge` (D16) | 21 | 18 – 99 |
| `DefaultLanguage` (D21) | ar | ar \| en |
| `LanguageSwitcherVisible` (D21) | true | |
| `BrandTheme` (D63) | Asphalt | one of the three designed themes (Asphalt, Egyptian blue, Sinai) |
| Company: `CompanyNameAr`, `CompanyNameEn`, `CompanyPhone`, `CompanyEmail`, `CompanyAddress`, `TaxRegistrationNumber`, `LogoPath` | empty | email format; logo is a public image (D17) |
| `AdditionalTermsAr`, `AdditionalTermsEn` (D67) | empty | plain text, up to 4000 characters each; shown on `/book` under the rental terms generated from the settings above (minimum duration, late return, age and licence with the driver rule, deposit, driver, delivery and collection), only when filled; for what settings do not cover (fuel policy, smoking, mileage limits, travel outside the governorate) |

Ops notification recipients: `AppSetting` key `Notifications.OpsEmails` (comma-separated, each a valid email). Validation runs in the settings service (`Result` errors) and the screen shows them.

## 7. Notifications (D33, D58)

Events (template key): new booking to operations (`Booking.Created`); booking confirmed, cancelled or expired to the renter (`Booking.Confirmed`, `Booking.Cancelled`, `Booking.Expired`); booking extended to the renter with the new return date and total (`Booking.Extended`); booking moved to another car to the renter (`Booking.Reassigned`, D43); paid booking awaiting confirmation to operations (`Booking.PaidAwaitingConfirmation`); payment received to the renter, for every accepted payment of kind Payment (staff cash or card, online on time or accepted late; never a deposit, refund, failed or `NeedsRefund` payment) (`Payment.Received`); online payment that needs a refund to operations (`Payment.NeedsRefund`, D34); payment-deadline reminder to the renter at half the window (`Booking.PaymentReminder`); return reminder to the renter 24 hours before (`Booking.ReturnReminder`); overdue return to operations (`Booking.Overdue`); maintenance overlapping held bookings to operations, with the booking numbers (`Maintenance.OverlapsBookings`, D31); email confirmation, password reset and staff invitation (`Account.*`; the invitation carries a set-password link, D14); incident created to operations, with a button to the incidents page (`Incident.Created`, D59).

- Rendering (D33): the template of the recipient's language, plain text in one fixed branded layout (logo, company name, footer, rtl/ltr); every value is HTML-encoded; `{{Link}}` is a button. Every email to operations has an "Open" button to the matching staff list (bookings, maintenance or incidents). Emails are rendered once, when the outbox row is written.
- Sending (D33): the worker retries with backoff (5 attempts), fails a row at once when retrying cannot help, and leaves failed rows for an Admin retry on `/admin/notifications` ("Message log" in the sidebar). Bodies are never logged or shown.
- Templates (D33): Admin edits subject and body per language on `/admin/templates`, with placeholder checks, a preview and "Restore default".
- Reminders (D58): sent by the worker each cycle, once per booking, kind and target time; the job never changes the booking.
- Email works from the first session; SMS/WhatsApp are `INotificationSender` implementations added when the client picks a provider.
- Staff alerts (D72): the six operations events also give each staff user in the roles of §5 an in-app alert (bell in the staff top bar, live toast, `/admin/alerts`), written in the same transaction; alerts older than 90 days are soft-deleted by the worker.

## 8. Localization (D21)

- `IStringLocalizer` everywhere; resx files `ar` (default) and `en`.
- RTL/LTR switches with the culture; the choice is remembered (cookie).
- Hide the switcher when `LanguageSwitcherVisible` is false.
- Dates and numbers format per culture with Western digits (0-9) and Western number punctuation in both languages, on pages, invoices and emails (`DisplayCultures`, D21); times shown in company-local time (D52).

## 9. Conventions

- Services: one per feature area, registered in `AddCore`, injecting `IDbContextFactory<AppDbContext>` (D46): one short-lived context per operation, shared across internal methods of a composite operation.
- URLs (D48): no entity ids in URLs; detail screens open as popups; filters and paging may use the query string.
- Customer-facing service methods filter by the current user's `CustomerId` inside the service (D14).
- Time (D52): `DateTimeOffset` in UTC (offset 0); convert only through `IClock`; no `DateTime.Now` or `ToLocalTime`. Methods are async and return `Result` / `Result<T>` for expected failures.
- Dtos: suffix `Dto`, next to the feature code. Shape validation with DataAnnotations; business rules in services.
- Queries: project with `Select` into Dtos, `AsNoTracking` for reads, paging for lists (`PagedResult<T>`).
- Indexes: composite index on Bookings `(CarId, Status, PickupDate, ReturnDate)` filtered on `IsDeleted = 0` for availability checks; unique indexes always filtered on `IsDeleted = 0`.
- Row lock for booking: one helper method using `FromSqlInterpolated` with `UPDLOCK, ROWLOCK` (see D31); no other code issues raw locking SQL.
- Entity configuration in `Data/Configurations` (`IEntityTypeConfiguration<T>`), not data annotations on entities.
- Blazor: shared components in `Components/Shared`; forms use `EditForm` with validation; no business logic in `.razor` files.
- UI (D1): Tailwind CSS + daisyUI, built inside `dotnet build`; every screen follows `docs/ui-guidelines.md`.
- Naming: PascalCase, English identifiers; user-facing text only via resources.
- Never log secrets or personal documents.

## 10. Testing (D37)

Unit/integration tests on Core with a real SQL Server (LocalDB or container) for the booking concurrency test. Required: overlap rules, concurrent booking of the same car (exactly one succeeds), pricing and late fee, tax rounding, invoice totals, lifecycle transitions, settings combination validation, expiry and late-payment rules, DST edge cases (bookings across the spring-forward and fall-back nights, nonexistent local time rejected), late payment by status before expiry (D34), NoShow charges (D24), overdue PickedUp bookings occupying the car and inactive / OutOfService cars blocked (D31), maintenance records in every availability path including open records, the overlap warning and a maintenance save racing a booking (D31), car status order and refresh (D32), handovers (pickup day and refusals, odometer, return time limits, damage opening maintenance, two pickups racing, photo limits; D56), late hours across both DST nights and the saved grace in extension, no-show and late billing (D25), status refresh writing only real changes (D32), public search filters and busy periods (D1), notifications (retry and permanent failure, Admin retry, HTML encoding of every value and of the template text, links and layout, template validation and editor, every §7 event mapped to a key, reminder timing incl. moved deadlines, extensions and both DST nights, each reminder once; D33, D58), incidents (numbers, form rules, booking link and suggestion, status flow and closed final, stale versions, roles incl. delete only Open by Admin, file limits, the repair record option and its email, the new-incident email with encoded values, car delete blocked; D59), dashboard and reports (each dashboard section and its role, local-day edges incl. a DST day, the at-risk window, paid vs old Pending, maintenance overlaps with the turnaround, invoiced and collected money excluding deposit and `NeedsRefund`, every report's totals, range rules and roles, utilization clipped to now; D60), the role matrix (one test per row of §5: the services refuse every role without the right; D14), the demo seed's emails stored as sent and never sent (D53).

Page-flow tests in `CarRental.Web.Tests` run the real app with `WebApplicationFactory` over a throwaway SQL Server database (same server settings as the Core tests) and sign in through the real login form. Required: the `/cars` filters in the query string (year range, repeated keys for category, make and model, make to model narrowing, paging that keeps them) and the "Book" POST from `/cars` to `/book` (dates carried or picked there, price, busy periods including maintenance, conflict message, send), the dashboard per role and the reports page (report and days kept in the query string, tabs per role, the chart mirrored in Arabic) and its CSV export (every row, BOM, headers in the page language, Western digits, formula-safe text, role and range checks; D60), the security headers on every response and rate limiting of the account forms per page and per forwarded client IP (D18), and localization: no hardcoded text in .razor files, every resource key in ar and en, every key used exists (D21), and the migration rule: refusal to start with pending migrations outside Development and the demo, and the `--migrate` step (D38).

## 11. Definition of done (per phase)

Code builds, tests for the phase pass, screens work in Arabic RTL and English, mobile layout checked, permissions enforced, `progress.md` updated.

## 12. Demo mode (D53)

The product is also shown publicly. Payments run through the fake gateway (`Payments:Gateway = Fake`, D34; the demo seed needs it) and email goes to a test SMTP inbox until a real client picks providers. The demo flags are off by default and never enabled in a client deployment.

- `Demo:Seed` + `Demo:Password`: at startup, a database without cars, customers or bookings gets the demo data: fictional company settings, one account per role (`demo-{role}@example.com`, all with `Demo:Password`), three categories, one car per folder of `seed/demo-photos/` (`Demo:PhotosPath`), eleven customers, nineteen bookings in every status with their invoices, payments, deposits, refunds, a correction and maintenance. The database is then marked as a demo database and never seeded again.
- All demo data goes through the Core services, as the demo user who would do it, at the moment it would happen (demo time provider shifted only inside the seed). No direct inserts.
- Emails written by the seed (incl. reminders already due), and later any email to a seeded `@example.com` address on the demo database, are stored as sent, marked `IsDemoSeed`, and never go out; emails to visitors' own addresses are sent (D53).
- Photos: one subfolder per car; the folder name gives make, model and optionally the year (`BMW_320i_2024`, `toyota-corolla`, `ToyotaCorolla`); all jpg/png/webp files are its photos, uploaded through the normal pipeline in file-name order (first = primary). The seed's table gives year, color, category, price and plate by make and model. An empty folder gives drawn placeholders.
- A visitor who registers in the demo is confirmed at once and still gets the confirmation email (in the test inbox); everywhere else confirmation stays required (D53, D15).
- The seeded demo accounts are shared by all visitors: on the demo their name, password, email, role and two-factor settings cannot change, they cannot be deactivated (D53), and wrong passwords do not lock them (D18).
- `Demo:ResetDaily` (needs `Demo:Seed`): every night at `Demo:ResetTime` (company-local, default 03:00) the demo database is dropped and recreated, the upload folders are emptied and the seed runs again; a database without the demo marker is refused.
- Browser checks with demo data: `./scripts/e2e.ps1 -Demo -DemoPassword <password>` (throwaway E2E database, D37).
