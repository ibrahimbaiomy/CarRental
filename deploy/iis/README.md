# Shared Windows hosting (IIS, SmarterASP.NET)

For the **public demo only** (D73). Real client sites run on a VPS with Docker: `deploy/README.md` (D38).

Shared IIS can stop the app when it is idle, which delays emails, booking expiry and reminders. That is acceptable for a
demo, not for a client site. If a client insists on shared IIS, it is an exception: get the client's written acceptance
of these limits before deploying. The "client site" steps below are for that case.

## Ask the host first

These depend on the plan and are not confirmed yet:

- .NET 10 for the site, and whether its application pool is 64-bit (publish `win-x64`) or 32-bit (`win-x86`).
- A folder **outside the site folder** that the application pool can write to, with its absolute path.
- The idle timeout of the application pool, and whether it can be turned off.
- WebSockets on (Blazor Interactive Server), and outgoing SMTP on the port you use.

## Settings

Copy `appsettings.Production.example.json` to the site folder on the server as `appsettings.Production.json` and fill it
in there. It holds secrets: never put it in the repository (git ignores that name) or in `src/`. The application pool
runs as `Production` unless `ASPNETCORE_ENVIRONMENT` says otherwise. Every other setting is in the root `README.md`.

| Setting | Needed | Notes |
|---|---|---|
| `ConnectionStrings:DefaultConnection` 🔒 | always | The database made in the host's control panel. |
| `App:PublicBaseUrl` | always | Public https address; startup stops without it (D18). |
| `Smtp:Host`, `Smtp:FromAddress` | always | Startup stops without them. |
| `Smtp:Port`, `Smtp:Security`, `Smtp:UserName`, `Smtp:Password` 🔒 | as the mail provider says | |
| `Storage:DataRoot` | always on this host | Absolute path outside the site folder. Holds uploads and keys. |
| `DataProtection:UseDpapi` | `false` on this host | See "Keys". |
| `Seed:Admin:Email`, `Seed:Admin:Password` 🔒 | first start of a client site | Startup stops while no Admin exists and they are empty. Remove both after the first sign-in. |
| `Payments:Gateway` | demo: `Fake` | Client site: `None`. |
| `Demo:Seed`, `Demo:Password` 🔒 | demo only | Startup stops when the seed is on without the password. |
| `Demo:ResetDaily` | never on this host | The SQL login cannot recreate the database. |

Do not set `ASPNETCORE_FORWARDEDHEADERS_ENABLED` here: IIS already passes the client address, and visitors could forge it.

## Demo email: Mailtrap Sandbox

Only settings, no special code (D53). In Mailtrap open the inbox's SMTP settings and set `Smtp:Host` =
`sandbox.smtp.mailtrap.io`, `Smtp:Port` = `587` (or `2525` if the host blocks 587), `Smtp:Security` = `StartTls`, and
`Smtp:UserName` / `Smtp:Password` from the inbox. Mail never reaches visitors, so the demo confirms new accounts at once.

## First deployment

1. Create the database in the control panel and fill in `appsettings.Production.json`.
2. Client site: run `migrate.sql` on the database (SSMS, or the host's SQL tool). The demo migrates itself.
3. Publish and upload the output:

   ```
   dotnet publish src/CarRental.Web -c Release -r win-x64 --self-contained false -o publish
   ```

4. Demo: also upload `seed/demo-photos` and set `Demo:PhotosPath` to its absolute path, otherwise placeholders are drawn.
   Upload all eight folders: the log names each missing or empty one, and its car and some bookings are left out.
5. Open the site and sign in. Client site: the first Admin. Demo: `demo-admin@example.com`. Then clear `Seed:Admin`.

If the site does not start, read `logs/` in the site folder; for errors before logging starts, set
`stdoutLogEnabled="true"` in `web.config` for a moment.

### The demo seed stopped part way

The next start then stops with "this database has data and no finished demo seed". The app never wipes the data itself.

1. Find the first error in `logs/`, from the start that failed, and fix it.
2. In the control panel, delete the demo database and create it again empty. This removes everything in it, so check that
   it is the demo database. Update the connection string if its name or login changed.
3. Start the site: it migrates and seeds again.

## Update

1. Back up the database and the data folder.
2. Stop the site: put a file named `app_offline.htm` in the site folder.
3. Client site: run the new `migrate.sql`. It skips what is already applied.
4. Upload the new files. Do not let the upload tool delete `appsettings.Production.json`.
5. Delete `app_offline.htm`.

After adding a migration, run `scripts/migration-script.ps1` and commit `migrate.sql`; a test fails while it is out of date.

## Keys

Login cookies and private file links depend on the key files in `<DataRoot>/keys`. With `DataProtection:UseDpapi = false`
they are stored unencrypted, so only the site's account may read that folder, and backups of it are secret.

## The application pool sleeps

While it sleeps no email is sent and no booking is marked expired. The next visit starts the app and the worker catches
up; availability is right all the time (D44). A payment or return reminder is skipped if its deadline or return passed
meanwhile (D58). Turn the idle timeout off, or let an uptime monitor open the home page every few minutes.
