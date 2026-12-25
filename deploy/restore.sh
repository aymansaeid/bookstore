#!/usr/bin/env bash
# Puts a backup back. REPLACES the whole database.
#   restore.sh FILE.bak.gz        a backup on this server (see: backup.sh list)
#   restore.sh r2:FILE.bak.gz     a backup from R2
# Stop the API first:  docker compose stop api
set -euo pipefail

DIR=/var/opt/mssql/backup
DB=BookStoreDB
SQL=(/opt/mssql-tools18/bin/sqlcmd -C -S db -U sa -P "$DB_PASSWORD" -b)
file="${1:?Which backup? Run: backup.sh list}"

if [[ "$file" == r2:* ]]; then
    rclone copy "r2:$R2_BACKUP_BUCKET/database/${file#r2:}" "$DIR/"
    file="${file#r2:}"
fi
[[ -f "$DIR/$file" ]] || { echo "Not found: $DIR/$file" >&2; exit 1; }

bak="$DIR/restore-$$.bak"
gunzip -c "$DIR/$file" > "$bak"
chmod 644 "$bak"
trap 'rm -f "$bak"' EXIT

echo "Restoring $file over $DB..."
"${SQL[@]}" -Q "
IF DB_ID(N'$DB') IS NOT NULL ALTER DATABASE [$DB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [$DB] FROM DISK = N'$bak' WITH REPLACE, CHECKSUM, STATS = 25;
ALTER DATABASE [$DB] SET MULTI_USER;"
echo "Done. Start the API again:  docker compose start api"
