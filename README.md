# CarRental

Car rental management web app (Blazor, .NET 10, SQL Server). Arabic (default) and English.

Project rules and decisions: `CLAUDE.md`, `docs/decisions.md`, `docs/Instructions.md`, `docs/progress.md`.
The full setup guide (environment variables, deployment, backups) comes with the delivery (D38).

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

## Other commands

```
dotnet build
dotnet test                 # Core tests and web page-flow tests, on LocalDB by default
./scripts/e2e.ps1           # browser checks on a throwaway CarRental_E2E database (D54)
```

Tests use LocalDB unless the environment variable `CARRENTAL_TEST_SQLSERVER` points to another SQL Server
(connection string without a database name).
