#!/usr/bin/env bash
# Database backups. backup.sh schedule | now | list
# Each backup is checked (RESTORE VERIFYONLY), compressed, and copied to
# Cloudflare R2 when R2_BACKUP_BUCKET is set: a copy that survives the server.
set -uo pipefail

DIR=/var/opt/mssql/backup
DB=BookStoreDB
SQL=(/opt/mssql-tools18/bin/sqlcmd -C -S db -U sa -P "$DB_PASSWORD" -b -h -1 -W)
log() { echo "[$(date '+%F %T')] $*"; }
fail() { log "ERROR: $*"; return 1; }

backup_now() {
    local name; name="${DB}_$(date +%Y-%m-%d_%H%M).bak"

    [[ "$("${SQL[@]}" -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM sys.databases WHERE name = N'$DB'" 2>/dev/null)" == 1 ]] \
        || fail "database $DB doesn't exist yet" || return 1

    log "Backing up to $name"
    # The path is the database server's view of the shared folder.
    "${SQL[@]}" -Q "SET NOCOUNT ON; BACKUP DATABASE [$DB] TO DISK = N'$DIR/$name' WITH CHECKSUM, INIT" >/dev/null \
        || fail "backup failed" || return 1
    "${SQL[@]}" -Q "SET NOCOUNT ON; RESTORE VERIFYONLY FROM DISK = N'$DIR/$name' WITH CHECKSUM" >/dev/null \
        || { rm -f "$DIR/$name"; fail "the backup file is damaged"; return 1; }
    gzip -6 "$DIR/$name" || fail "compressing failed" || return 1
    log "Ready: $name.gz ($(du -h "$DIR/$name.gz" | cut -f1))"

    if [[ -n "${R2_BACKUP_BUCKET:-}" ]]; then
        rclone copy "$DIR/$name.gz" "r2:$R2_BACKUP_BUCKET/database/" || fail "copying to R2 failed" || return 1
        rclone delete "r2:$R2_BACKUP_BUCKET/database/" --min-age "${KEEP_REMOTE_DAYS}d" || log "WARNING: old copies on R2 weren't removed"
        log "Copied to R2 bucket $R2_BACKUP_BUCKET"
    else
        log "WARNING: R2_BACKUP_BUCKET is empty, so this backup exists only on this server."
    fi

    find "$DIR" -name "${DB}_*.bak.gz" -mtime "+${KEEP_LOCAL_DAYS}" -delete
    date +%F > "$DIR/.last-success"
}

seconds_until() {
    local target; target=$(date -d "today $1" +%s)
    (( target <= $(date +%s) )) && target=$(date -d "tomorrow $1" +%s)
    echo $(( target - $(date +%s) ))
}

case "${1:-schedule}" in
    now) backup_now ;;
    list)
        ls -lh "$DIR"/*.bak.gz 2>/dev/null || echo "No backups on this server."
        if [[ -n "${R2_BACKUP_BUCKET:-}" ]]; then rclone lsl "r2:$R2_BACKUP_BUCKET/database/"; fi ;;
    schedule)
        log "Daily backup at $BACKUP_TIME ($TZ)."
        # No backup today yet (first start, or the server was off at backup time):
        # one as soon as the database exists.
        if [[ "$(cat "$DIR/.last-success" 2>/dev/null)" != "$(date +%F)" ]]; then
            for _ in $(seq 1 20); do backup_now && break; sleep 30; done
        fi
        while true; do
            sleep "$(seconds_until "$BACKUP_TIME")"
            for _ in 1 2 3; do backup_now && break; sleep 600; done
        done ;;
    *) echo "Usage: backup.sh schedule|now|list" >&2; exit 2 ;;
esac
