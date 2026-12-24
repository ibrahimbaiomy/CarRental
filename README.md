# CarRental

Car rental management web app (Blazor, .NET 10, SQL Server). Arabic (default) and English.

Project rules and decisions: `CLAUDE.md`, `docs/decisions.md`, `docs/Instructions.md`, `docs/progress.md`.
Client sites (default): a VPS with Docker Compose (app, SQL Server Express, Caddy) and backups: `deploy/README.md` (D38).
Public demo only: shared Windows IIS hosting (SmarterASP.NET): `deploy/iis/README.md` (D73).
Browser check of every screen: `docs/browser-checklist.md`.

## Quick start (development)

```
dotnet tool restore
scripts\run.bat
```

`scripts/run.bat` is the quick way to start everything on Windows:

- **smtp4dev** in its own window: a local test mail server. The app's Development settings send email to
  it on port 2525; read the messages at <http://localhost:5025>. Its mailbox is in memory and is
  cleared when you close that window.
- **The web app** with the `https` launch profile: <https://localhost:7059>.

The first build downloads the pinned Tailwind CSS standalone CLI (about 110 MB, checked against its SHA-256)
into `.tools/` and builds the stylesheet; later builds reuse it and rebuild the CSS only when markup or
styles change (D1). No Node is needed.

`dotnet tool restore` installs smtp4dev and `dotnet-ef` from the repo's tool manifest
(`.config/dotnet-tools.json`); it only needs to run once.

The connection string and the first Admin account come from user-secrets (`Seed:Admin:Email`,
`Seed:Admin:Password`), never from source files.

## Environment variables

Set them as environment variables (`__` separates sections: `Smtp__Host` is `Smtp:Host`) or in a settings file
outside source control. **Secrets** (marked 🔒) never go in `appsettings.json` or any committed file (D18); in
Development they live in user-secrets, on a server in `deploy/.env` (D38). With Docker Compose the variables are
set by `deploy/docker-compose.yml` from `deploy/.env` (see `deploy/.env.example`, or `deploy/.env.demo.example` for a demo).

**Required outside Development**

| Variable | Example | What it does |
|---|---|---|
| `ConnectionStrings__DefaultConnection` 🔒 | `Server=db,1433;Database=CarRental;User Id=carrental_app;Password=…;Encrypt=True;TrustServerCertificate=True` | SQL Server database. The login needs `dbcreator` for the first migration and, on the demo, the nightly reset (D38). |
| `App__PublicBaseUrl` | `https://cars.example.com/` | Public https address of the site, for every link and the logo in emails, also from the background worker. Startup stops if missing or not https (D18). |
| `Smtp__Host` | `smtp.example.com` (demo: `sandbox.smtp.mailtrap.io`) | Outgoing mail server (D15, D33). |
| `Smtp__FromAddress` | `no-reply@cars.example.com` | Sender address of every email. |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Anything but `Development` turns off user-secrets, dev role users and the E2E database; only Development and the demo migrate at startup (D38). |

**Usually set**

| Variable | Default | Example | What it does |
|---|---|---|---|
| `Smtp__Port` | `587` | `587` | SMTP port. |
| `Smtp__Security` | `StartTls` | `StartTls` | `None`, `Auto`, `StartTls`, `StartTlsWhenAvailable` or `SslOnConnect`. |
| `Smtp__UserName` | empty | `apikey` | SMTP login; empty = no authentication. |
| `Smtp__Password` 🔒 | empty | | SMTP password. |
| `Smtp__FromName` | empty | `Nile Cars` | Sender name. |
| `Seed__Admin__Email` | empty | `owner@cars.example.com` | First Admin, created at a start when no Admin exists (D38). Required then: startup stops without it (not in Development or the demo). Not needed afterwards. |
| `Seed__Admin__Password` 🔒 | empty | | Password of that first Admin (8+ characters, upper and lower case, digit). Change it after the first sign-in. |
| `Seed__Admin__FullName` | `Administrator` | `Ahmed Ali` | Its display name. |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `false` | `true` | Behind a reverse proxy: the client IP for rate limiting and https for cookies and HSTS (D18). Only when the proxy alone can reach the app port (D38). |
| `Storage__DataRoot` | `App_Data` (image: `/data`) | `/data` | Folder of `public/` (car images, logo), `private/` (documents, handover and incident photos) and `keys/` (Data Protection). Back it up with the database (D17, D38). |

**Optional**

| Variable | Default | What it does |
|---|---|---|
| `Storage__PublicRoot`, `Storage__PrivateRoot`, `DataProtection__KeysPath` | under `Storage__DataRoot` | Put one of the three folders elsewhere. |
| `DataProtection__UseDpapi` | `true` | Windows only: encrypts the key files for the current Windows account. `false` on shared IIS (D73). |
| `Payments__Gateway` | `None` | `Fake` only in Development or on the demo database (D34); a real gateway comes with a client (Paymob). |
| `Uploads__ImageMaxBytes`, `Uploads__DocumentMaxBytes`, `Uploads__HandoverPhotoMaxBytes` | 5 MB, 10 MB, 8 MB | Upload size limits (D17). |
| `Uploads__MaxImagesPerCar`, `Uploads__MaxPhotosPerHandover`, `Uploads__MaxFilesPerIncident` | 12 each | Upload count limits. |
| `RateLimiting__AccountForms__PermitLimit`, `RateLimiting__AccountForms__WindowSeconds` | `10`, `60` | Posts per client IP and account page in the window (D18). |
| `Notifications__DispatchIntervalSeconds` | `10` | How often the worker sends emails, expires bookings and writes reminders. |
| `Serilog__MinimumLevel__Default` | `Information` | Log level; logs go to the console and `logs/` (30 days). |

**Demo only (D53), never in a client deployment**

| Variable | Default | What it does |
|---|---|---|
| `Demo__Seed` | `false` | Fills an empty database with the demo data and migrates at startup. Needs `Payments__Gateway=Fake`. |
| `Demo__Password` 🔒 | empty | Password of every `demo-*@example.com` account; required with `Demo__Seed` outside Development. |
| `Demo__ResetDaily` | `false` | Rebuilds the demo every night (needs `Demo__Seed` and a SQL login that can create databases; not on shared hosting, D73). |
| `Demo__ResetTime` | `03:00` | Company-local time of the reset (`HH:mm`). |
| `Demo__PhotosPath` | `../../seed/demo-photos` (image: `/app/seed/demo-photos`) | Demo car photos, one folder per car. |

**Development only:** `Dev__SeedRoleUsers` and `Dev__RoleUsersPassword` 🔒 (one user per staff role), `E2E__Database`
(set by `scripts/e2e.ps1`, D37).

## Database migrations (D38)

Development and the demo migrate at startup. Every other deployment runs the one-shot step after a backup, and the
app refuses to start while migrations are pending (the log names them and the step to run):

```
dotnet CarRental.Web.dll --migrate          # or, with Docker Compose: docker compose run --rm migrate
```

On a server without a shell run `deploy/iis/migrate.sql` instead: the same migrations as one idempotent script, written by
`scripts/migration-script.ps1` after each new migration (D73).

Update procedure: backup, then migrate, then start (`deploy/README.md`).

## Other commands

```
dotnet build
dotnet test                 # Core tests and web page-flow tests, on LocalDB by default
./scripts/e2e.ps1           # browser checks on a throwaway CarRental_E2E database (D37)
```

Tests use LocalDB unless the environment variable `CARRENTAL_TEST_SQLSERVER` points to another SQL Server
(connection string without a database name).
