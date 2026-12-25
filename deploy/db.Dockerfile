# SQL Server 2025 Express with Full-Text Search (fast catalog search) and a
# backup helper. Microsoft's image doesn't include Full-Text, so it's added here.

FROM mcr.microsoft.com/mssql/server:2025-latest AS db
USER root
# Microsoft's signing key is already in the image; only the 2025 package list is added.
RUN . /etc/os-release \
 && echo "deb [arch=amd64 signed-by=/usr/share/keyrings/microsoft-prod.gpg] https://packages.microsoft.com/ubuntu/${VERSION_ID}/mssql-server-2025 ${VERSION_CODENAME} main" \
        > /etc/apt/sources.list.d/mssql-server-2025.list \
 && apt-get update \
 && ACCEPT_EULA=Y apt-get install -y --no-install-recommends mssql-server-fts \
 && apt-get clean && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /var/opt/mssql/backup && chown mssql:mssql /var/opt/mssql/backup
USER mssql
HEALTHCHECK --interval=15s --timeout=10s --start-period=60s --retries=10 \
    CMD /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q "SELECT 1" -b -o /dev/null

# Nightly backup: same tools, plus rclone to copy each backup off the server.
FROM db AS backup
USER root
RUN apt-get update && apt-get install -y --no-install-recommends rclone tzdata gzip \
 && apt-get clean && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /root/.config/rclone && touch /root/.config/rclone/rclone.conf
COPY deploy/backup.sh /usr/local/bin/backup.sh
COPY deploy/restore.sh /usr/local/bin/restore.sh
RUN chmod +x /usr/local/bin/backup.sh /usr/local/bin/restore.sh
# The database check above doesn't apply here: the database runs in its own container.
HEALTHCHECK NONE
ENTRYPOINT ["/usr/local/bin/backup.sh"]
CMD ["schedule"]
