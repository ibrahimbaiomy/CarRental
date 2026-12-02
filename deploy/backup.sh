#!/usr/bin/env bash
# Nightly backup (D38): the database plus both storage roots and the Data Protection keys.
# Run from the systemd timer (systemd/carrental-backup.timer) or by hand:  sudo bash backup.sh
# Output, kept BACKUP_KEEP_DAYS days:
#   backups/db/CarRental-<stamp>.bak.gz     full database backup (checked with RESTORE VERIFYONLY)
#   backups/files/files-<stamp>.tar.gz      volumes/data: public/, private/, keys/
# The keys decrypt login cookies and file links: keep the backups folder private (mode 700).
set -euo pipefail
cd "$(dirname "$0")"

env_value() { # KEY DEFAULT: a value from .env without sourcing it
    local v
    v=$(grep -E "^$1=" .env 2>/dev/null | tail -n1 | cut -d= -f2- || true)
    echo "${v:-$2}"
}

keep_days=$(env_value BACKUP_KEEP_DAYS 14)
remote=$(env_value BACKUP_RCLONE_REMOTE "")
stamp=$(date -u +%Y%m%d-%H%M%SZ)
bak="CarRental-$stamp.bak"

mkdir -p backups/db backups/files
chmod 700 backups

echo "[$(date -u +%FT%TZ)] database backup $bak"
# sqlcmd reads BAK_FILE from the environment as a scripting variable; sa's password comes from the
# container's SQLCMDPASSWORD. Express has no backup compression, so the file is gzipped afterwards.
docker compose exec -T -e BAK_FILE="/var/opt/mssql/backup/$bak" db \
    /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q \
    "BACKUP DATABASE [CarRental] TO DISK = N'\$(BAK_FILE)' WITH INIT, FORMAT, CHECKSUM; RESTORE VERIFYONLY FROM DISK = N'\$(BAK_FILE)' WITH CHECKSUM;"
gzip -f "backups/db/$bak"

echo "[$(date -u +%FT%TZ)] files backup files-$stamp.tar.gz"
# Uploads are write-once files with random names, so copying while the app runs is safe.
tar -C volumes/data -czf "backups/files/files-$stamp.tar.gz" --warning=no-file-changed public private keys

find backups/db -name 'CarRental-*.bak.gz' -mtime "+$keep_days" -delete
find backups/files -name 'files-*.tar.gz' -mtime "+$keep_days" -delete

if [[ -n "$remote" ]]; then
    echo "[$(date -u +%FT%TZ)] copying to $remote"
    rclone copy backups "$remote" --max-age 36h
fi

echo "[$(date -u +%FT%TZ)] done: $(du -sh backups | cut -f1) in backups/"
