# UI guidelines

Every screen follows this file (D62). When a screen needs something this file does not cover, add the rule here first, then build it.

Stack: Tailwind CSS 4.3 + daisyUI 5.8.3, no Bootstrap, no Node at build time. Arabic (RTL) is the default language; English is LTR. Light theme only.

---

## 1. Foundations

### 1.1 Theme `carrental` and the three brand themes (D63)

One daisyUI theme, `carrental`, holds the fixed shape tokens (sizes, border, depth); every colour and the corner radii come from the brand theme chosen in Settings → Branding. The palettes live in Core (`BrandThemes`); `ThemeCss` writes the chosen one as CSS variables on `:root`. Never write a theme colour as a hex value in markup or CSS.

| Theme | Idea | Sidebar band / body / active | Page / cards / raised | Primary | Accent | Corners (box / field) |
|---|---|---|---|---|---|---|
| **Asphalt** (default) | the road at night: black, concrete, road-marking yellow | `#0A0B0D` / `#313842` / yellow `#FFD23F` | concrete `#D9DCE0` / `#FFFFFF` / `#BCC2C9` | asphalt `#1E2227` with yellow text | violet | `0.375rem` / `0.25rem` (sharp) |
| **Egyptian blue** | the ancient pigment: lapis and gold | `#070E33` / `#22348A` / gold `#FFC930` | blue-grey `#E2E7F5` / `#FFFFFF` / `#C3CCE6` | Egyptian blue `#1E3FAE` | faience turquoise | `0.75rem` / `0.5rem` |
| **Sinai** | desert and the Red Sea | `#1C110A` / `#4A3426` / turquoise `#3FD0D2` | warm off-white `#F3EBDF` / `#FFFDF9` / `#DCCAAE` | sea teal `#0B6E7A` | coral | `1.25rem` / `0.75rem` (soft) |

The hex values are for reading only; the source is `BrandThemes`.

| Token (all per theme) | Use |
|---|---|
| `primary` / `primary-content` | filled main action (one per view), focus ring, selected state; **never as text colour on the page** (`text-primary` is not allowed; icons and borders may use it, they need only 3:1). In Asphalt it is near-black with yellow content: do not assume primary is a light or a saturated colour |
| `secondary` / `-content` | rarely: a second filled weight |
| `accent` / `-content` | the "in use" status tone only (§2) and small decorative highlights |
| `neutral` / `-content` (= sidebar body) | tooltips, public footer, hero |
| `sidebar`, `sidebar-band`, `sidebar-content`, `sidebar-muted`, `sidebar-active`, `sidebar-active-content` | staff sidebar layers (§3.1), Tailwind colours (`bg-sidebar`, `text-sidebar-muted`, …); the active colour is the theme's highlight (yellow, gold, turquoise) |
| `base-100` / `base-200` / `base-300` / `base-content` | cards, inputs, top bars / page background, table header, panels inside cards / borders and raised panels / text |
| `info` / `success` / `warning` / `error` (white content) | statuses and alerts only, tuned per theme to read on its surfaces |
| radius `box` / `field` / `selector` | per theme (above); cards, panels, controls and tiles use `rounded-box`, `rounded-field`, `rounded-selector` so they follow the theme (fixed `rounded-sm`…`rounded-2xl` only for tiny marks such as preview bars) |
| size selector / field, border, depth, noise | fixed: `0.25rem`, `1px`, `0`, `0`; flat controls, depth comes from our shadows below |

**Layering.** The layers are meant to be seen: page `base-200` is clearly darker than cards `base-100`; `base-300` is clearly darker again; the sidebar band, body and active item are three distinct tones. Put content on cards, not straight on the page; status badges may sit on either (both are tested).

Every theme passes the Core contrast test (`BrandThemeTests`): 4.5:1 for text (text and muted text on each surface, content on fills, soft status and accent badges on cards and on the page, sidebar text and titles, hero text), 3:1 for controls (primary, secondary and accent against the page and cards), and minimum contrasts between neighbouring layers (card on page 1.15, raised on page 1.2, sidebar band on body 1.5, active item on body 4.5). A new or changed theme must pass it.

Shadows: cards `shadow-xs`, dropdowns and the sticky top bar `shadow-sm`, popups `shadow-xl`. Nothing else has a shadow.

Never use raw Tailwind palette colours (`bg-blue-500`, `text-gray-600`); use theme colours (`bg-base-200`, `text-base-content/70`). The one exception is the small paint-colour dot next to a car's colour name (`CarCard`), which shows a real colour, not a theme role. Links in text are `link` (underlined, text colour), not primary.

### 1.2 Typography

- Fonts, self-hosted woff2 (OFL, `wwwroot/fonts`): **IBM Plex Sans Arabic** for Arabic script and **IBM Plex Sans** for Latin, weights 400–700, as one family `App Sans` split by `unicode-range` (`font-sans`), so mixed text (an English customer name on an Arabic page) uses the right face and a page downloads only the scripts it shows. Digits are Western in both languages (D21).
- Scale: page title `text-2xl font-semibold`; section / card title `text-base font-semibold` (`text-lg` on public pages); body `text-sm` in the staff and account areas, `text-base` on public pages; helper text `text-xs`.
- Muted text: `text-base-content/70` (never lower for text smaller than 16 px). `/50` only for placeholders and disabled.
- Arabic body text uses `leading-relaxed`; headings `leading-snug`. No `uppercase` or letter-spacing (meaningless in Arabic, inconsistent between the languages).
- Numbers that line up (money, counts, dates in tables) use `tabular-nums`. Plate numbers, phones, emails, booking and invoice numbers keep `dir="ltr"` as today.

### 1.3 Spacing (4 px grid)

| Where | Value |
|---|---|
| Page padding | `px-4 py-5 sm:px-6 lg:px-8 lg:py-8` |
| Between page sections (header, filters, content) | `gap-6` / `space-y-6` |
| Inside a card | `card-body` with `p-5 gap-4` (`p-4` below `sm`) |
| Between form fields | `gap-4` (grid) |
| Between buttons in a group | `gap-2` |
| Between icon buttons in a table row | `gap-1` |
| Max content width | public pages `max-w-7xl mx-auto`; staff forms and settings `max-w-3xl`; staff lists full width |

### 1.4 Direction (RTL / LTR)

- **Only logical utilities**: `ms-* me-* ps-* pe-* start-* end-* text-start text-end border-s border-e rounded-s rounded-e float-start float-end`, `justify-start/end`, `space-x-*` is replaced by `gap-*`.
- **Banned** (a web test fails on them in `.razor`/`.cs` class strings): `ml-* mr-* pl-* pr-* left-* right-* text-left text-right border-l border-r rounded-l rounded-r float-left float-right`, inline `style` with `left`, `right`, `margin-left` etc., and every Bootstrap class or `data-bs-*` attribute.
- Directional icons (arrows, chevrons, "back", "next page", "log out") get `rtl:-scale-x-100`. Non-directional icons (plus, search, check, clock, car) never mirror.
- Charts already mirror (D60); keep it.

### 1.5 Icons

One `Icon` component with a self-hosted subset of **Lucide** (ISC licence) as inline SVG, `stroke-width 1.75`, `aria-hidden="true"`. Sizes: 16 px in buttons and tables, 18 px in the sidebar, 20 px in alerts and stat cards, 24 px in empty states. An icon never carries meaning alone: the button has an `aria-label`, the badge has text.

### 1.6 Class strings in C#

Tailwind finds classes by scanning `.razor` and `.cs` files, so a class must appear **whole** in the source: write `"badge-success"`, never `$"badge-{tone}"`. Maps from a value to classes are `switch` expressions with full class names.

---

## 2. Status colours (one map for the whole app)

Rendered by one `StatusBadge` component: `badge badge-soft badge-sm` + tone, with the status text (never colour alone). Badges also render `data-status="<EnumValue>"` so tests do not depend on colours.

| Tone | Meaning | Values |
|---|---|---|
| `badge-warning` | waiting for someone to act | Booking **Pending**; Invoice **PartiallyPaid**; Car **Maintenance**; Incident **Open**; Payment **Pending**; Customer email not confirmed; License expiring soon |
| `badge-info` | agreed / scheduled, not started | Booking **Confirmed**; Car **Booked**; Invoice **Issued**; Incident **UnderReview**; Notification **Pending**; Maintenance record scheduled |
| `badge-accent` | in progress, car with the customer | Booking **PickedUp**; Car **Rented** |
| `badge-success` | done or ready | Booking **Completed**; Car **Available**; Invoice **Paid**; Payment **Succeeded**; Notification **Sent**; License valid |
| `badge-error` | problem, needs attention | Booking **NoShow**; "Lapsed" (outline style: `badge-outline badge-error`); Car **OutOfService**; Payment **Failed** and **NeedsRefund**; Notification **Failed**; Customer **Blacklisted**; Incident severity **High**; License expired or missing |
| `badge-neutral` (soft) | ended, no effect, archived | Booking **Cancelled**, **Expired**; Invoice **Void**; Payment **Refunded**; Incident **Closed**; Car retired; User or customer inactive; Notification "Demo seed, not sent"; severity **Low** |

Severity **Medium** is `badge-warning`. Labels that are not a status (category name, "Edited" on a template, payment method) use `badge-ghost`. Dashboard and chart colours use the same tones (overdue = error, at-risk = warning).

---

## 3. Layouts

### 3.1 Staff area (`AdminLayout`)

daisyUI `drawer lg:drawer-open`. The sidebar is on the start side (right in Arabic), `w-64`, always open from `lg`; below `lg` it is an overlay opened by the menu button in the top bar and closed by the overlay, Escape, or choosing an item.

Sidebar, top to bottom, in layered colours:
1. **Brand band** (`bg-sidebar-band text-sidebar-content`, `h-16`): company logo (32 px, rounded) + company name, links to `/admin`.
2. **Menu** (`bg-sidebar text-sidebar-content`, `menu w-full`): grouped sections, each with a `menu-title` (`text-xs font-semibold text-sidebar-muted`, no uppercase):
   - *(no title)* Dashboard
   - **Operations**: Bookings, Customers, Incidents
   - **Fleet**: Cars, Categories, Maintenance
   - **Finance**: Invoices, Reports
   - **Administration** (Admin): Users, Settings, Email templates, Notifications
   Visibility per role stays exactly as today; a section with no visible item is not rendered.
3. **Footer** (`border-t border-sidebar-content/10`): "Public site" link.

Items: 18 px icon + label, `rounded-field`, `py-2`. Hover: `bg-sidebar-content/10`. Active (`NavLink` active class mapped to `menu-active`): `bg-sidebar-active text-sidebar-active-content font-medium`, icon at full opacity; inactive icons at `/70`.

Top bar (`bg-base-100/95 backdrop-blur border-b border-base-300 sticky top-0 z-30 h-16`, the same height as the brand band): menu button (below `lg`), then at the end the language switcher (`btn btn-ghost btn-sm`) and the user menu (round `user` icon avatar in primary + name from `sm`; a popover with the name, the roles and "Sign out", which asks for confirmation). Initials are not used: a single Arabic letter reads like a Latin one. Content area `bg-base-200`.

### 3.2 Public area (`PublicLayout`)

- Header `navbar bg-base-100 border-b border-base-300`, inside `max-w-7xl`: logo + company name at the start; links (Home, Cars) next to it from `md`; at the end the account links (Login as `btn btn-ghost`, Register as `btn btn-primary btn-sm`; signed in: account dropdown) and the language switcher. Below `md` the links and account items move into a dropdown menu behind a menu button (pure CSS, works without JavaScript on Static SSR pages).
- Footer `bg-neutral text-neutral-content`: company name, phone, email, address from settings (only the ones set), links (Cars, Login/Register), language switcher. `© year company`.
- Page background `bg-base-200`; sections sit in `max-w-7xl mx-auto px-4 sm:px-6`. A page that needs a full-width band above its content (the home hero) fills the `public-hero` section (`SectionContent`).
- `main` clips sideways overflow (`overflow-x-clip`) in both layouts: only the inside of a table card may scroll sideways.

### 3.3 Auth pages (`AuthLayout`)

Centred card `max-w-md` under the public header (the header already shows the logo), title `text-2xl`, fields full width, primary button `btn-block`, secondary links (forgot password, register) as `link link-primary text-sm` under the button.

---

## 4. Page header

Every staff and account page starts with `PageHeader` (`Title`, optional `Description`, `Actions`):

```
[Title (h1, text-2xl)                    ] [secondary actions] [Primary action]
[optional one-line description, muted   ]
```

- `flex flex-wrap items-center justify-between gap-3 mb-6`. Below `sm` the actions move under the title, start-aligned.
- **At most one primary action** (`btn btn-primary`, with an icon, e.g. `plus` + "New car"). Other page actions are `btn btn-ghost` or `btn btn-outline`; more than two of them go into a "⋯" dropdown.
- Actions the role cannot use are not rendered (the service still checks).
- Popups do not use `PageHeader`; they have their own header (§6).

Filters come right under the header: a `flex flex-wrap items-end gap-3` row. Search first (`input` with a search icon, grows: `flex-1 min-w-56`), then selects (`select w-auto min-w-40`), then toggles. Below `sm`: search full width, selects two per row. Filters that are active show a "Clear filters" `btn btn-ghost btn-sm`.

---

## 5. Tables

Use `TableCard` (`Loading`, `IsEmpty` + `Empty`, `Footer` for the `Pager`); it renders:

```
card bg-base-100 border border-base-300 shadow-xs
└ overflow-x-auto
  └ table table-sm md:table-md
     thead: bg-base-200, text-xs font-semibold text-base-content/70
     rows: hover:bg-base-200/60, no zebra
└ card footer: pager (start: "1–20 of 134", end: rows-per-page selector, previous / next)
```

- **Default order (every list): newest created first** (`CreatedAt` descending, then id) when the screen opens with no sort chosen; no column shows a sort arrow then. This covers every staff list (bookings, cars, customers, categories, incidents, invoices, maintenance, email log, staff users by id) and My bookings. Exceptions (D60): reports keep a fixed order that matches their CSV; dashboard lists are ordered by urgency; the public `/cars` is customer-facing and has its own "Sort by" select (Price: low to high (default), Price: high to low, Newest) in the query string with the filters (D1). Email templates are a fixed catalogue of events, not created records, and keep the event order. Pickers and dropdown options are sorted by name. A test (`DefaultOrderTests`) checks each list.
- Paged lists (D69) inherit `ListPage`: page, size and sort live in the address (`?page=&size=&sort=&dir=`, defaults left out) and load on the server. Sortable columns use BlazorKit `SortHeader` (the title is a button; arrow on the sorted column, faint up-down mark on the others, `aria-sort`); dates and amounts start newest/largest first. The `Pager` gets `OnPageSizeChanged` for the 10/25/50/100 selector; it shows once a list has more rows than the smallest size. Card lists (My bookings) use a small "Sort by" select instead of headers. Reports keep their fixed order (the same as the CSV) and only get the size selector.

- First data column is the row's identifier (`font-medium`); secondary facts sit under it in `text-xs text-base-content/70`, so phones still see them when other columns are hidden.
- Money and counts: `text-end tabular-nums`. Dates: `whitespace-nowrap`.
- Columns hide by priority with `hidden md:table-cell` / `lg:table-cell`. At 390 px a table shows at most the identifier, one or two key columns, the status, and the actions.
- Inactive / retired rows: `text-base-content/60` plus a neutral badge, never strikethrough.

### 5.1 Row actions

- Use `RowActions` with one `RowAction` per action (`Icon`, `Label`, `OnClick`, `Danger`, `Disabled`); it applies every rule below. Last column, header empty but with a visually hidden label, cell `w-px whitespace-nowrap text-end`, content `flex justify-end gap-1`.
- Each action is an **icon button**: `btn btn-ghost btn-sm btn-square`, with `aria-label` and a daisyUI tooltip with the same text (`tooltip` + `data-tip`, placed `tooltip-top`; `tooltip-start` on the last column so it does not run off the edge).
- **At most 2 icon buttons.** With 3 or more actions: the first (the row's main action, usually View/Edit) stays an icon button, everything else goes into a "⋯" button (`ellipsis` icon) opening a `menu` dropdown (`dropdown-end`), each item icon + label.
- Order: open/view/edit first, frequent actions next, destructive last (`RowActions` moves `Danger` actions to the end whatever the declaration order). In the dropdown the destructive item sits after a divider, in `text-error`.
- Destructive icon buttons use `text-error` (ghost, not filled).
- **Below `md`** (no hover, so no tooltips): any row with more than one action shows only the "⋯" button (`btn btn-ghost btn-square`, 40 px touch target) with labelled items.
- The dropdown must not be clipped by the table's horizontal scroll (popover/top layer; checked in the screenshots).

### 5.2 Loading and empty

- Loading: 3 skeleton rows (`skeleton h-4`), not "Loading…" text.
- Empty: see §9, inside the table card.

---

## 6. Popups and confirm dialog

- One `Popup` component (D48) on daisyUI `modal` (`modal-open` while open; focus, Escape and nested popups keep working as today). `modal-box p-0` with three parts:
  - header: title `text-lg font-semibold` at the start, close `btn btn-ghost btn-sm btn-square` (`x` icon) at the end, `border-b border-base-300 px-5 py-4`;
  - body: `px-5 py-5`, scrolls inside the popup (`max-h-[calc(100dvh-10rem)] overflow-y-auto`);
  - footer: `border-t border-base-300 px-5 py-3 flex justify-end gap-2`: Cancel (`btn btn-ghost`) then the primary action (`btn btn-primary`, or `btn btn-error` for destructive).
- **Action buttons are always in view.** Buttons that do not need to be inside a form go in Popup's `Footer` (outside the scrolling body). An editor whose submit button belongs to its form puts its buttons in `PopupActions` at the end of the form: a row that sticks to the bottom of the scrolling body. Never a plain button row at the end of a long body. (`PopupTests` checks both.)
- Sizes: Small `max-w-md`, Medium `max-w-2xl`, Large `max-w-5xl`.
- Below `sm`: bottom sheet (`modal-bottom sm:modal-middle`), full width, rounded top corners only.
- Sections inside a large popup (booking details): `h3 text-sm font-semibold` + content, separated by `divider` or `bg-base-200 rounded-box p-4` panels. No cards inside popups.
- **Confirm dialog** (`ConfirmDialog`, `Tone` = `Danger` or `Primary`): Small popup with a 40 px tinted circle icon at the start (`bg-error/10 text-error` + `triangle-alert` for destructive, `bg-warning/10 text-warning` otherwise), title, one or two sentences saying what happens, errors inside the dialog. The confirm button names the action ("Delete car", "Deactivate user"), never "OK" or "Yes". Busy: button shows `loading loading-spinner loading-sm` and is disabled.

---

## 7. Forms

- Each field: `Field` (any control) or `NumberField` (with an optional `Suffix` such as "EGP" or "%"); label above (`label` text `text-sm font-medium`), control `w-full` (`input`, `select`, `textarea`), helper text below `text-xs text-base-content/70`, validation message below in `text-xs text-error`, invalid control gets `input-error` / `select-error`. No floating labels, no placeholder-only labels.
- Required fields: no asterisk noise; optional fields say "(optional)" after the label.
- Layout: `grid gap-4 sm:grid-cols-2`; long text, addresses and file areas span both columns (`sm:col-span-2`). Long forms are split into titled sections (`h3 text-sm font-semibold` + `divider`), e.g. Settings: Company, Branding, Pricing, Booking rules, Payments, Notifications. The staff editors that came from Bootstrap use a 12-column grid (`grid grid-cols-12 gap-4`, fields `col-span-12 md:col-span-6` and so on, `NumberField` defaults to `col-span-12 sm:col-span-6 lg:col-span-4`); new forms use the two-column grid above.
- Settings save on change (D70): no Save/Cancel; a short status in the page header (`role="status"`). Typed fields use the `Live*` inputs (or `NumberField Live`) and save after a pause. An option that would make an invalid combination is `disabled` with a one-line reason under the select; a setting moved automatically gets a one-line `text-info` note.
- On/off settings: `toggle toggle-primary` with the label at the start. Multi-choice lists: `checkbox checkbox-sm`. One of few: `radio` or a `join` of buttons.
- Numbers and money: `NumberField`, `text-end` only in tables, not inputs; currency shown as a `join` suffix ("EGP").
- Form-level errors (`ResultErrors`): `alert alert-soft alert-error` with icon, above the form actions.
- Buttons: the submit button is the only `btn-primary`; while saving it is disabled with a spinner.
- Dates with times (a pickup and a return): BlazorKit `DateRangePicker` (D65), never a pair of `datetime-local` inputs. Texts from `DatePickers.Texts(L)`, day states from `DatePickers.DayStatesAsync(BookingService.CarCalendarAsync(...))`; unavailable days `bg-error/10 text-error` crossed out, partly busy `bg-warning/20` with an amber dot, disabled `text-base-content/30` crossed out (past days, days before the lead time), chosen days `bg-primary`, the range between `bg-primary/15`. Pass `Now="DatePickers.Now(Clock)"` (company-local time) to every picker, and `LeadTime` / `MinDuration` from `BookingService.TimeLimitsAsync` where a booking is created, so passed times, times inside the lead time and too-short returns are disabled options in the time selects.
- Choosing a record from many (customer on a new booking, later others): BlazorKit `DataPicker<TItem>` (D65): a text field that searches on the server as you type, with a small result table (2-4 columns) under it; texts from the host's resx keys.
- Car photos for renters: BlazorKit `PhotoGallery` (D67) opened from the photo card; texts from the `Gallery_*` keys, `Rtl` from the page culture. No autoplay that cannot be stopped, none with reduced motion.
- Reusable, app-free components go in `src/BlazorKit` (D65): Tailwind/daisyUI classes only, logical utilities, every text a parameter, no reference to CarRental. The guard tests (logical utilities, whole class names) read BlazorKit too.

---

## 8. Cards and stats

- Card: `card bg-base-100 border border-base-300 shadow-xs`, `card-body p-5 gap-4`. Header row: title at the start, small actions (`btn btn-ghost btn-sm`) at the end. No cards inside cards; inside a card use `divider` or a `bg-base-200 rounded-box p-4` panel.
- Stat card (dashboard): 40 px icon tile (`rounded-box bg-primary/10 text-primary` (an icon, so 3:1 is enough), or the status tone for warning/error figures) at the start; label `text-sm text-base-content/70`; value `text-2xl font-semibold tabular-nums`; optional delta/description `text-xs`. Grid `grid gap-4 sm:grid-cols-2 xl:grid-cols-4`.
- Public car card (`CarCard`, shared by `/cars` and the home page): the whole card is one link to `/book/{slug}` with the search dates (the title link stretched over the card with `after:absolute after:inset-0`: one tab stop, `has-focus-visible:outline-2 outline-primary` and a hover border and shadow on the card, nothing interactive inside; staff also see the hint to book from the admin area); photo `aspect-[4/3] object-cover rounded-t-box` (placeholder illustration when none), body: make model + year (`text-lg font-semibold`), category `badge badge-ghost`, key specs row (seats, transmission if available) in `text-sm text-base-content/70`, price per day (`text-xl font-semibold` + "/ day"), total for the chosen period when dates are set. No "Book" button.

---

## 9. Empty states, alerts, feedback

- **Empty list** (`EmptyState`; nothing exists yet): centred in the table card, `py-12`: 48 px circle `bg-base-200` with a 24 px icon, title `font-semibold` ("No cars yet"), one sentence, and the page's primary action if the role can create.
- **No results** (filters active): same shape with `search-x` icon, "No results match your filters", and "Clear filters".
- **Alerts**: `alert alert-soft alert-{info|success|warning|error}` with a 20 px icon at the start; used for page messages and form errors. Not for status labels.
- **Toasts** (success after a save or an action on the interactive screens: staff area, customer account area): BlazorKit `ToastService.Show(text)`; the `ToastHost` in the staff layout and in the public layout (which also holds the account area) shows them at the top end corner (top-left in Arabic), fixed so they stay in view while scrolling and above popups, `alert alert-success` (the theme's success colour), about 3 seconds, a close button, several stack, `role="status" aria-live="polite"`. One short sentence ("Saved.", "Booking confirmed."); the same text again restarts it instead of stacking. Not for errors: field errors stay next to their field and other errors in the screen's `ResultErrors`.
- **Access denied**: an empty state with `lock` icon.
- Errors from Blazor (`BlazorErrorUi`, error boundary) and the reconnect dialog are restyled with the same tokens.

---

## 10. Public home page

Sections, top to bottom:

1. **Hero**: `bg-neutral text-neutral-content` with a soft primary glow (a radial gradient of `primary` at no more than 30%, so the text contrast holds in every theme; tested in `BrandThemeTests`). Start column: company name as a small label, h1 (`text-3xl md:text-5xl font-bold`), one-line intro. End column (below the text on phones): **date search card** (`card bg-base-100 text-base-content shadow-xl`): the dates as BlazorKit's `DateRangePicker` (D65; an Interactive Server island, `SearchDates`, that writes hidden `pickup` and `return` inputs; no car is chosen, so only past days and days before the lead time are greyed out), optional category select, `btn btn-primary btn-block` "Search cars". It is a plain GET form to `/cars` with the same query names as the cars page (D1, D48); the online limits are applied on `/cars` (D42).
2. **Car sections**, each a title + "All cars" link at the end and up to 6 car cards (§8) in `grid gap-6 sm:grid-cols-2 lg:grid-cols-3`, each hidden when empty. All three take only active cars that are not OutOfService and have a photo; a car may appear in more than one:
   - **Featured**: cars with the "Featured" toggle on (car editor), up to 6;
   - **Lowest price**: the 6 cheapest by daily price;
   - **Most requested**: the 6 with the most bookings that reached Confirmed or later in the last 90 days.
3. **How it works**: three steps in a row (`grid md:grid-cols-3 gap-6`), each a 48 px numbered circle in `bg-primary text-primary-content`, title and one sentence: choose dates and a car → book (and pay online when enabled) → pick up the car.
4. **Call to action** (anonymous visitors only): card with "Create an account" (`btn-primary`) and "Log in" (`btn-ghost`).
5. Footer (§3.2).

---

## 11. Phones (390 px) checklist

- Nothing scrolls sideways except the inside of a table card.
- Touch targets at least 40 px (`btn`, not `btn-sm`, for standalone buttons and the row "⋯").
- Popups are bottom sheets; their footer buttons stay visible.
- The cars filter is a drawer from the start side behind a "Filter (n)" button (D1).
- Text never smaller than `text-xs` (12 px); body in staff tables `text-sm`.

## 12. Accessibility

- WCAG AA contrast for text; every brand theme is checked by `BrandThemeTests` (D63).
- Visible focus on every control (`focus-visible:outline-2 outline-primary outline-offset-2`).
- Every icon-only control has an `aria-label`; tooltips repeat it, never replace it.
- Status is always text + colour.
- Popups keep `role="dialog"`, `aria-modal`, the labelled title and focus on open (as today).

## 13. Print

The invoice sheet prints black on white with no shadows or backgrounds; layout chrome (sidebar, top bar, header, footer, buttons) gets `print:hidden`.
