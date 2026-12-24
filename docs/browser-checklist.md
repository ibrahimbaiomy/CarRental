# Browser checklist

The full browser check of every screen (Session 11), in one pass. It joins the lists deferred from Sessions 5–10
with the checks already done in Sessions 1–4 (repeat them: later sessions changed those screens too).
Grouped by screen; tick as you go. Decision numbers (D#) say where the expected behaviour is written.

## 0. Setup and checks on every screen

Run against the throwaway E2E database (D37), never the dev database:

```
./scripts/e2e.ps1 -Demo -DemoPassword "<password>"     # demo data, one account per role (D53)
dotnet tool run smtp4dev                               # mail inbox at http://localhost:5025 (or scripts/run.bat's window)
```

Accounts: `demo-admin@`, `demo-operations@`, `demo-accountant@`, `demo-reception@`, `demo-customer@example.com`,
all with the demo password. Use a second browser profile (or a private window) for the renter while staff is signed in.

On **every** screen below, check:
- [ ] Arabic (RTL) and English (LTR), switched with the language switcher; the choice survives a reload (cookie).
- [ ] Phone width 390 px: nothing cut off or overflowing sideways; tables scroll inside their box.
- [ ] No hardcoded text in the wrong language; Western digits (0-9) and `.`/`,` in both languages (D21).
- [ ] Dates and times in company-local time (Africa/Cairo, D52).
- [ ] No entity id in the address bar; details open in a popup: centred from 640 px, a bottom sheet on phones; its Save/Cancel (or Close) stay visible while a long body scrolls (D48, UI guidelines §6).
- [ ] Escape closes only the top popup (invoice or incident popup over the booking popup).
- [ ] Delete/deactivate actions ask for confirmation first; list Delete buttons are on the row, not inside the edit popup.
- [ ] Look and feel (D1, `docs/ui-guidelines.md`): page header with one primary action; row actions as icon buttons with tooltips, more than two in the "⋯" menu with the destructive one last after a divider, and only the "⋯" menu on phones; status badges in the shared colours (§2); empty lists show an empty state, loading shows skeleton rows; IBM Plex fonts in both scripts; nothing styled like the old Bootstrap screens.
- [ ] Theme: pick each of the six themes in Settings → Branding; the sidebar, buttons, active item, focus ring and the home hero follow it, and text stays readable (D63).

## 1. Public pages (Static SSR)

### `/` and layout
- [ ] Public layout, header, language switcher; hidden when `LanguageSwitcherVisible` is off, and the site then shows `DefaultLanguage` (D21).
- [ ] `/not-found` for an unknown address, in both languages.
- [ ] Home (D64): hero with the date search; "Search" opens `/cars` with the dates (and category) in the query string.
- [ ] Featured, Lowest price and Most requested sections: only visible cars with a photo, up to 6 each, each section hidden when empty; a car ticked "Featured on the home page" in the car editor appears in Featured.
- [ ] Home date search: the range picker (no car: past days and days before the lead time disabled and crossed out); "Search" carries the dates.
- [ ] Every picker (home, `/book`, staff new booking, Extend): days before today are disabled; with today as the pickup, passed times are disabled, and on the home search and `/book` also times inside the lead time (staff: past times only); return times shorter than `MinRentalHours` are disabled; times follow the company time zone even with the computer clock or time zone changed.
- [ ] A home card (anywhere on it, or Tab + Enter: one focus ring on the card) opens `/book/{slug}`; staff see the hint on the card.
- [ ] Footer: company phone, email and address from Settings (only those set), links, language switcher.
- [ ] Theme: each of the six themes in Settings → Branding (header, buttons, hero, sidebar) in both languages.

### `/cars` (D64)
- [ ] Every active, not OutOfService car is listed with its photo (primary first) and daily price; retired cars are not.
- [ ] Filter panel on the start side (right in Arabic, left in English); below `lg` it becomes a "Filter" button with the number of filters in use, opening a drawer from the start side (also without JavaScript); from `lg` the panel is a sticky column.
- [ ] Category, make and model are checkbox lists; ticking makes narrows the model list at once (script); without JavaScript it narrows after "Search".
- [ ] A ticked model that no longer matches the ticked makes is dropped after "Search".
- [ ] Color dropdown (the fixed list, ar/en); year, mileage and daily price from/to.
- [ ] All filters show in the query string (repeated keys for category/make/model, color by name); paging keeps every filter.
- [ ] Both dates: only free cars, each with the total; one date alone: a message; turnaround respected (D31).
- [ ] A car with a maintenance record over the dates is not listed (D31).
- [ ] The whole card is clickable (hover state, one focus ring, no button inside) and opens `/book/{slug}?pickup=...&return=...` with the searched dates; the car editor's slug field changes the link.

### `/book/{slug}` (D67, D42)
- [ ] Visitor: dates, driver, delivery, price and busy periods all work; "Send request" goes to sign in, then back to the same page with every choice restored.
- [ ] Visitor who registers: open the confirmation email in a new tab, confirm, sign in: back on the same `/book` page with every choice restored.
- [ ] The kept choices are gone after "Send request" succeeds, after sign-out, and after 24 hours; nothing personal in the URL.
- [ ] Staff: the page shows the hint instead of "Send request"; an unknown slug shows "not found".
- [ ] Dates editable (picked here when the search had none); price updates on change; "Update price" without JS.
- [ ] Busy periods for the next 60 days, turnaround included, merged, no customer data; a maintenance period is shown.
- [ ] Past pickup, too short a rental, inside the online lead time, conflicting dates: the page stays with a clear message.
- [ ] More Pending requests than `MaxPendingPerCustomer`: refused with a message.
- [ ] Send: redirect to `/my/bookings` with a one-time "request sent" message; a reload does not show it again.

### `/fake-gateway/checkout` (D34)
- [ ] Opened from "Pay … online": shows booking, amount and end time, in Arabic and English.
- [ ] "Pay succeeds": back on `/my/bookings` with a one-time success message; the payment is counted.
- [ ] "Pay fails": back with a failure message; the booking is unchanged and can be paid again.
- [ ] An expired or already used session shows its message.

## 2. Account pages

- [ ] Register: account and customer created; phone required; an email linked to another account is refused (D15).
- [ ] Register with the email of an unlinked staff-created customer: that customer is linked, not duplicated.
- [ ] Confirmation email in smtp4dev → confirm link → sign in; sign-in is refused before confirming.
- [ ] Resend confirmation; forgot password → email → reset password → sign in with the new password.
- [ ] Rate limit: more than 10 posts a minute on login/register/forgot/resend/reset shows the "too many attempts" message (D18).
- [ ] Sign-in with each role (the renter lands on `/my`); each role sees only its menu items (Instructions §5), and opening a page the role may not use by its address shows `/Account/AccessDenied`.
- [ ] Sign-out asks for confirmation in the popup.
- [ ] A user deactivated by an Admin is signed out within about a minute, also in an open admin tab (D14).
- [ ] Staff invitation email → set-password link → sign in.

## 3. Renter area (`/my`, Interactive Server)

### `/my/profile` (D15, D16)
- [ ] Edit own name, phone, language and license data; completeness and warnings (expired license, under `MinRenterAge`).
- [ ] Date of birth filled from a 14-digit Egyptian national ID, still editable.
- [ ] A national ID or license number used by another customer: generic "please contact us" message.
- [ ] Upload license / national ID images; open own documents (private link works, expires after 10 minutes).

### `/my/bookings` (D24, D34, D55)
- [ ] Own bookings only, with status, dates, car, totals.
- [ ] Cancel: fee preview (free window, fee, tax) before confirming; free for Pending.
- [ ] Cancel a booking that staff changed meanwhile: "changed by someone else" (D55).
- [ ] "Pay … online" with the deadline on a Pending request (`BeforeConfirmation`) or a Confirmed booking before pickup (`AfterConfirmation`); hidden once paid or without a gateway.
- [ ] Auto-confirmation after paying, with `ConfirmationMode = AutoOnPayment` (D23).
- [ ] Own invoices (never voided ones) open in the invoice popup and print.

## 4. Staff screens (`/admin`, Interactive Server)

### `/admin` dashboard (D60), per role with the demo data
- [ ] Admin: every section. Operations: no money, no failed-messages count. Accountant: money and online payments to refund. Reception: today, fleet, overdue, Pending requests.
- [ ] Today: Confirmed pickups still holding the car, PickedUp returns due today.
- [ ] Fleet badges by status; overdue rentals with the next booking, "at risk" highlighted.
- [ ] Pending requests: paid ones always (highlighted after 24 h), unpaid ones older than 24 h.
- [ ] Needs action: `NeedsRefund` online payments; held bookings overlapped by maintenance (the demo repair); failed notifications (Admin).
- [ ] Revenue cards (today, month to date) and the 30-day chart: right to left in Arabic, value axis on the start side, tooltips per day, labels readable at 390 px.
- [ ] "View" opens the booking popup; "Reload" refreshes (no auto-refresh).

### `/admin/settings` (Admin, D22)
- [ ] Save; combination errors shown (e.g. `AutoOnPayment` without `BeforeConfirmation`, advance percent rules, deadline disabled unless `AfterConfirmation`).
- [ ] Online payment timing refused without a gateway ("No online payment").
- [ ] `TimeZoneId` locked once bookings exist.
- [ ] Company details and logo upload; ops notification emails validated.
- [ ] Two tabs editing at once: the second save gets "changed by someone else".

### `/admin/users` (Admin, D14)
- [ ] Create staff with a role → invitation email; change role; reset password; unlock.
- [ ] Deactivate / Reactivate on the row with confirmation (no Delete); the last active Admin cannot be deactivated.

### `/admin/categories` (Admin, Operations; Reception view)
- [ ] Create/edit (ar/en names, deposit, slug generated and editable, unique); delete blocked while cars use it.

### `/admin/cars` (Admin, Operations; Reception view)
- [ ] Create a car with photos in the same popup (car saved first; photo errors shown without losing the car); up to 12, 5 MB, jpg/png/webp checked by signature; resized webp + thumbnail.
- [ ] Set primary, reorder, remove photos; color dropdown; plate unique.
- [ ] Status badge follows each step of sections "booking popup" and "maintenance" below (Available, Booked, Rented, Maintenance; OutOfService set by staff, D32).
- [ ] Delete blocked for a car with bookings, maintenance or incidents.
- [ ] An edit popup left open while the car's status changes gets "changed by someone else" on save.

### `/admin/customers` (D15, D16)
- [ ] Staff creates a customer without an account; duplicate email / national ID / license blocked with "Open" on the existing one; duplicate phone: "Save anyway".
- [ ] License data, documents (private links), completeness warnings.
- [ ] Blacklist from its own row button and popup (Admin, Operations), reason required, badge and highlighted row; the renter never sees it.
- [ ] Renter login activation (Admin); delete blocked while the customer has a login or bookings.
- [ ] Accountant: view only.

### `/admin/bookings` list and create (D31, D42)
- [ ] Search, status and pickup-day filters, paging.
- [ ] Create: customer search, local dates, free-car picker, saved-price quote, "Confirm now" (confirm rules: blacklisted, incomplete or expiring license, age, all refused with reasons).
- [ ] Accountant: read only.

### Booking details popup (D24, D28, D43, D55, D56)
- [ ] Confirm; cancel and no-show with the fee preview and reason; extend (later return, 30-minute steps, blocked on conflict); change car (optional recalculation).
- [ ] Every action on a booking changed meanwhile: "changed by someone else".
- [ ] Record pickup: deposit amount and method (cash/card), balance due shown, odometer, fuel, photos (12, 8 MB); refused while the payment deadline has passed or the car is still out / in maintenance.
- [ ] Preview a late return (late hours and fee from the booking's saved grace and fee), add extra charges, settle the deposit (apply to the unpaid amount, return the rest), record it with "Needs repair": a new open Repair record on `/admin/maintenance`, operations emailed.
- [ ] Billing panel: invoices, payments, balance, refund due, deposit held. Record a payment as Reception (cash only) and as Accountant (card); refund after a cancellation (Admin/Accountant); "Online payments to refund" and an Online refund clearing it (with the gateway-dashboard hint).
- [ ] Payment deadline: move later (30-minute steps, not after pickup) or waive; a passed deadline cannot be moved.
- [ ] "Incidents" section with "Report incident" on PickedUp/Completed bookings.

### `/admin/invoices` and the invoice popup (D39, D8)
- [ ] Filters: invoice/booking number or customer, status, type, issue day; paging.
- [ ] Invoice sheet: snapshots, lines in the reader's language, tax, paid, balance, payments, deposit note.
- [ ] Print in Arabic (RTL) and English: only the sheet prints, styles and direction kept.
- [ ] Correction (Admin/Accountant): reason + edited lines → old invoice Void, new one issued.

### `/admin/maintenance` (D31; Admin, Operations manage; Reception view)
- [ ] Create, edit, close and delete a record; add files.
- [ ] A record over a held booking needs "Save anyway" and emails operations.
- [ ] The car disappears from `/cars` for those dates and the period shows on `/book`.

### `/admin/incidents` (D59)
- [ ] Search, status and severity filters; Start review / Close confirmations on the row; Delete only on Open rows, Admin only.
- [ ] Editor: booking preselected from the occurred time; High ticks "Open a repair record"; files (photos 8 MB, PDF 10 MB, at most 12; a PDF police report).
- [ ] The repair record appears on `/admin/maintenance` and the car is hidden from `/cars`.
- [ ] Roles: Accountant view only; Reception reports and adds files while Open, no edit; only Admin removes files.

### `/admin/reports` (D60)
- [ ] Tabs per role (Admin all; Operations bookings, utilization, incidents; Accountant bookings, revenue, payments; Reception bookings).
- [ ] From/to in the query string; default current month; reversed range, a missing day and more than 366 days give a message.
- [ ] Paging (50), "View" opens the booking popup, print prints only the report; revenue chart mirrored in Arabic.
- [ ] CSV export of each report opened in Excel, Arabic and English: BOM (Arabic readable), headers in the page language, Western digits, `yyyy-MM-dd HH:mm` dates.

### `/admin/notifications` (Admin, D33)
- [ ] Filters (recipient or subject, status, template, created day), pending and failed counts, paging; the body is never shown.
- [ ] Retry on a Failed row puts it back to Pending.
- [ ] With the demo data: payment-deadline reminder and overdue rows present (D58).

### `/admin/templates` (Admin, D33)
- [ ] One row per key with "Edited" per language; the popup lists placeholders and previews in the sandboxed frame (Arabic RTL and English).
- [ ] "Restore default" fills the form; errors for an unknown placeholder, `{{Link}}` in the subject, a missing required placeholder, a multi-line or too long subject, an empty body.

## 5. Emails (smtp4dev)

- [ ] One email of each kind seen in both languages: logo, company name, button, footer, RTL in Arabic.
- [ ] Operations emails have their "Open" button (bookings, maintenance, incidents), linking to the right list.
- [ ] `Incident.Created` email (ar/en, button); `Payment.Received` after a staff payment.
- [ ] Text typed by users (names, notes) shows as plain text, never as HTML.

## 6. Demo screenshots

- [ ] With `./scripts/e2e.ps1 -Demo`: car photos, every booking status, invoices, the dashboard per role, in Arabic and English.
- [ ] Take the Mostaql / Khamsat screenshots (desktop and phone).

## 7. Public demo server (after deployment, `deploy/iis/README.md`)

- [ ] `http://` redirects to `https://`; the certificate is valid; the browser shows no mixed content.
- [ ] Sign in with each demo account; the Interactive Server pages stay connected (no reconnect banner).
- [ ] As `demo-admin@`, try to change another demo account's name or role, deactivate it and send it a password reset: each shows that the account is shared, and nothing changes. "Forgot password" for a demo account says the same.
- [ ] Pay a booking online through the fake checkout as `demo-customer@`; the payment shows on the booking.
- [ ] Register a new account: it can sign in at once, and the link in the Mailtrap email says the account is already confirmed.
- [ ] Emails arrive in the Mailtrap inbox.
- [ ] After the site has been idle, and after a redeploy: it starts again, the sign-in still holds, and photos are still there (no nightly reset on this host, D73).
