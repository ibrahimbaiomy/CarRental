# CarRental

Car rental management web app (Blazor, .NET 10, SQL Server). Arabic (default) and English.

Project rules and decisions: `CLAUDE.md`, `docs/decisions.md`, `docs/Instructions.md`, `docs/progress.md`.
Deployment with Docker Compose (app, SQL Server Express, Caddy), backups and the demo reset: `deploy/README.md` (D61).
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

`dotnet tool restore` installs smtp4dev and `dotnet-ef` from the repo's tool manifest
(`.config/dotnet-tools.json`); it only needs to run once.

The connection string and the first Admin account come from user-secrets (`Seed:Admin:Email`,
`Seed:Admin:Password`), never from source files.

## Environment variables (outside Development)

Set these as environment variables (`__` separates sections) or in a settings file outside source control.
Secrets never go in `appsettings.json` (D18). The full list with defaults comes with the delivery guide (D38).

| Variable | Required | Meaning |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | yes | SQL Server connection string |
| `App__PublicBaseUrl` | yes | Public address of the site, an absolute **https** URL (for example `https://cars.example.com/`). Used for every link and the logo in emails, also those sent by the background worker. Startup stops if it is missing or not https (D18). |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Security`, `Smtp__UserName`, `Smtp__Password`, `Smtp__FromAddress`, `Smtp__FromName` | Host and FromAddress | Outgoing email (D15, D33) |
| `Seed__Admin__Email`, `Seed__Admin__Password` | first start | The first Admin account |
| `Storage__DataRoot` (or `Storage__PublicRoot`, `Storage__PrivateRoot`), `DataProtection__KeysPath` | no | Upload folders and Data Protection keys; back them up with the database (D17, D38) |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | behind a proxy | `true` so rate limiting sees the client IP and cookies see https (D18); only when the app port is reachable by the proxy alone (D61) |
| `Payments__Gateway` | no | `None` (default); `Fake` only in Development or on the demo (D34) |

## Other commands

```
dotnet build
dotnet test                 # Core tests and web page-flow tests, on LocalDB by default
./scripts/e2e.ps1           # browser checks on a throwaway CarRental_E2E database (D54)
```

Tests use LocalDB unless the environment variable `CARRENTAL_TEST_SQLSERVER` points to another SQL Server
(connection string without a database name).
