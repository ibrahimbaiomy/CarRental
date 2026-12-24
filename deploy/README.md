# Deployment: one Linux VPS with Docker Compose (D38)

The default for every real client site (D38): one Linux VPS (4 GB RAM) with three containers: the app, SQL Server 2022
Express and Caddy (HTTPS, Let's Encrypt). The public demo runs on shared Windows hosting instead
(`deploy/iis/README.md`, D73).

`.env.example` holds the client values: demo off, no fake payments, and required values empty until you fill them in.
To run a demo on this setup, start from `.env.demo.example` instead; only then do the demo steps below apply.

| File | Purpose |
|---|---|
| `../Dockerfile`, `../.dockerignore` | App image: .NET 10 SDK 10.0.4xx build, `aspnet:10.0` runtime, non-root, demo photos included |
| `docker-compose.yml` | `db`, `db-init` (app login), `app`, `caddy`; only Caddy publishes ports (80, 443) |
| `Caddyfile` | HTTPS for `DOMAIN`, http → https, reverse proxy with WebSockets |
| `.env.example` | Client site: every setting and secret; copy to `.env` on the server |
| `.env.demo.example` | The same for a demo on this setup (D53); never for a client site |
| `sql/init-db.sql` | Creates the `carrental_app` login (dbcreator), never sa for the app |
| `backup.sh`, `restore.sh` | Database + `volumes/data` (uploads and Data Protection keys, D38) |
| `systemd/carrental-backup.*` | Nightly backup at 02:30 Cairo time, 30 minutes before the demo reset |

## Memory budget (4 GB)

SQL Server 2 GB (`mem_limit`; Express uses at most about 1.4 GB of buffer pool), app 1 GB, Caddy 256 MB, the rest
for the OS. Add 2 GB of swap so a build or a peak never kills a container (step 1).

## 1. Server (once)

Ubuntu 24.04 LTS, root or sudo. Point the DNS A record of the domain to the server first.

```bash
# Swap
fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
echo '/swapfile none swap sw 0 0' >> /etc/fstab

# Docker Engine + Compose plugin
curl -fsSL https://get.docker.com | sh

# Firewall: SSH and the web only (the database port is never published)
ufw allow OpenSSH && ufw allow 80/tcp && ufw allow 443/tcp && ufw allow 443/udp && ufw enable

# Automatic security updates for the OS (tzdata included, D52)
apt-get install -y unattended-upgrades
```

## 2. Code, folders and settings

```bash
git clone <repository-url> /opt/carrental
cd /opt/carrental/deploy

# Host folders mounted into the containers, owned by the container users:
# SQL Server runs as uid 10001, the app as uid 1654 (APP_UID of the .NET images).
mkdir -p volumes/mssql volumes/data volumes/logs backups/db backups/files
chown -R 10001:0 volumes/mssql backups/db
chown -R 1654:1654 volumes/data volumes/logs
chmod 700 backups

cp .env.example .env && chmod 600 .env        # a demo: cp .env.demo.example .env
nano .env        # everything marked REQUIRED; docker compose names each value that is still missing
```

Client site: the client's SMTP provider gives the mail values, and `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD` are the
first Admin's login. Clear both after the first sign-in.

Demo, Mailtrap: **Email Testing → Inboxes → (inbox) → SMTP Settings** gives host `sandbox.smtp.mailtrap.io`, port 587
(STARTTLS) and the user name and password for `.env`. Every email the demo sends lands in that inbox, whatever
the address, so visitors never receive mail. New accounts are therefore confirmed at once in the demo (D53).

## 3. Start

```bash
docker compose build app                 # the image (a few minutes)
docker compose run --rm migrate          # creates the database from the migrations (D38)
docker compose up -d
docker compose logs -f app               # wait for "Now listening on: http://[::]:8080" (demo: first "Demo data seeded")
```

The demo would also migrate at startup by itself; a client deployment must run the `migrate` step, or the app
refuses to start and logs the pending migrations. The first start gets the certificate, and the demo seeds its data
(about 10 seconds). Open `https://<DOMAIN>/` and sign in: a client site as the first Admin, a demo as
`demo-admin@example.com` with `DEMO_PASSWORD`.

## 4. Nightly backup

```bash
cp systemd/carrental-backup.service systemd/carrental-backup.timer /etc/systemd/system/
systemctl daemon-reload && systemctl enable --now carrental-backup.timer
systemctl start carrental-backup.service && journalctl -u carrental-backup -n 20   # first run now
systemctl list-timers carrental-backup.timer                                       # next run
```

Each night: `backups/db/CarRental-<stamp>.bak.gz` (full backup checked with `RESTORE VERIFYONLY`) and
`backups/files/files-<stamp>.tar.gz` (`public/`, `private/`, `keys/`), kept `BACKUP_KEEP_DAYS` days.
Backups on the same server do not survive losing the server: set `BACKUP_RCLONE_REMOTE` (after
`apt-get install rclone && rclone config`) to copy them off the server each night, or download them regularly.
They contain the Data Protection keys and the renters' documents: keep them private.

Restore (stops the app, replaces the database and the files, starts it again):

```bash
ls backups/db                     # pick a stamp
bash restore.sh 20261201-003000Z
```

## 5. Nightly demo reset (D53)

Built into the app: with `DEMO_SEED=true` and `DEMO_RESET_DAILY=true`, at `DEMO_RESET_TIME` (company-local,
default 03:00 Africa/Cairo) the app drops and recreates the database from the migrations, empties the upload
folders (the Data Protection keys stay) and seeds the demo again. Visitors are signed out. It refuses a database
without the demo marker, so it can never wipe a client database. Nothing to schedule on the host; the log shows
`Demo reset: recreating the database` and `Demo reset done`. The backup timer runs 30 minutes earlier; keep that
gap if the reset time changes.

## Updating: backup, then migrate, then start (D38)

```bash
cd /opt/carrental && git pull
cd deploy
docker compose build app                 # new image; the running app is not touched yet
sudo bash backup.sh                      # 1. backup of the database and the files
docker compose stop app                  #    nothing writes while the schema changes
docker compose run --rm migrate          # 2. migrate (exits; "Database is up to date")
docker compose up -d                     # 3. start the new version
docker image prune -f
```

If the migrate step fails, the app stays stopped: fix the cause, or restore the backup (`restore.sh`) and start the
previous version. The app never migrates at startup outside Development and the demo, and refuses to start while
migrations are pending, with the step to run in its log. Rebuild every month or so even without code changes: the
runtime image brings .NET security patches and tzdata (D52).

## Useful commands

```bash
docker compose ps                         # state of the containers
docker compose logs -f app                # app log (also in volumes/logs/, 30 days)
docker compose restart app
docker compose exec db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C   # SQL prompt as sa
du -sh volumes/* backups                  # disk use (the private folder grows with handover photos, D38)
```

## Notes

- **Forwarded headers (D18).** `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` makes the app take the client IP and
  https from Caddy's `X-Forwarded-For` / `X-Forwarded-Proto`, so rate limiting counts per visitor and cookies are
  `Secure`. Caddy replaces any such headers a client sends. This is safe only because port 8080 is never
  published: never add a `ports:` entry to the `app` service.
- **Fake payments (D34).** The fake checkout posts its webhook to `https://<DOMAIN>/api/payments/webhook`;
  Caddy carries the domain as a network alias, so that call stays inside Docker.
- **Mailtrap limits.** Emails to the seeded `@example.com` addresses never go out (D53), so the resets and the seeded bookings use no quota; only emails to visitors' own addresses count. Check the
  Mailtrap plan's monthly sandbox quota against that: once it is used up, Mailtrap refuses the messages and they show as
  Failed on `/admin/notifications`. The rest of the demo is not affected. Pick a Mailtrap plan that fits, or
  accept the failed rows.
- **SQL Server Express** limits a database to 10 GB; uploads are files, not database rows, so the demo stays far
  below that.
- **Client site.** The `migrate` step is required on the first start and on every update.
