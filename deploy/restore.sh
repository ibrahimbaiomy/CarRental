#!/usr/bin/env bash
# Restores one backup made by backup.sh: the database and volumes/data (uploads + Data Protection keys).
#   sudo bash restore.sh <stamp>          e.g. sudo bash restore.sh 20261201-003000Z
#   ls backups/db                         lists the stamps
# The app is stopped meanwhile. Everything written since that backup is lost.
# On the public demo the nightly reset replaces the data again at DEMO_RESET_TIME.
set -euo pipefail
cd "$(dirname "$0")"

stamp=${1:?usage: restore.sh <stamp>   (see ls backups/db)}
db_file="backups/db/CarRental-$stamp.bak.gz"
files_file="backups/files/files-$stamp.tar.gz"
[[ -f "$db_file" ]] || { echo "missing $db_file"; exit 1; }
[[ -f "$files_file" ]] || { echo "missing $files_file"; exit 1; }

read -r -p "Replace the current database and files with the backup $stamp? Type yes: " answer
[[ "$answer" == "yes" ]] || { echo "cancelled"; exit 1; }

docker compose stop app

echo "restoring the database"
gunzip -c "$db_file" > backups/db/restore.bak
chown 10001:0 backups/db/restore.bak
docker compose exec -T db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q \
    "IF DB_ID(N'CarRental') IS NOT NULL ALTER DATABASE [CarRental] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
     RESTORE DATABASE [CarRental] FROM DISK = N'/var/opt/mssql/backup/restore.bak' WITH REPLACE, CHECKSUM;
     ALTER DATABASE [CarRental] SET MULTI_USER;"
rm -f backups/db/restore.bak
# Gives the restored database back to the app login (restored databases belong to sa).
docker compose run --rm db-init

echo "restoring the files"
rm -rf volumes/data/public volumes/data/private volumes/data/keys
tar -C volumes/data -xzf "$files_file"
chown -R 1654:1654 volumes/data

docker compose start app
echo "restored $stamp; check the app log: docker compose logs -f app"
