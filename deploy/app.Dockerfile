# The shop: storefront files (web), the API (api) and the database updater (migrator).
# Built by docker-compose.yml; see deploy/README.md.

ARG DOTNET_VERSION=10.0

# ---------- storefront ----------
FROM node:22-alpine AS web-build
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
# Must match the API's Storefront:Languages.
ARG VITE_LANGUAGES=ar
ENV VITE_LANGUAGES=${VITE_LANGUAGES}
RUN npm run build

# ---------- API ----------
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS api-build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY BookStore.slnx Directory.Build.props ./
COPY src/ src/
RUN dotnet restore src/BookStore.Api/BookStore.Api.csproj -r linux-x64

# ImageSharp checks its licence while building. The file is passed as a build
# secret, so it never ends up inside an image layer.
ARG CONFIGURATION=Release
# The licence check only searches the project folder, so point it at the secret.
ENV SixLaborsLicenseFile=/src/sixlabors.lic
RUN --mount=type=secret,id=sixlabors,target=/src/sixlabors.lic,required=false \
    dotnet publish src/BookStore.Api/BookStore.Api.csproj -c ${CONFIGURATION} -r linux-x64 --self-contained false \
        --no-restore -o /out \
 && rm -rf /out/wwwroot/uploads

# One file that brings any database up to date, run before each start.
RUN dotnet tool install --global dotnet-ef --version 10.0.16
ENV PATH="${PATH}:/root/.dotnet/tools"
RUN --mount=type=secret,id=sixlabors,target=/src/sixlabors.lic,required=false \
    dotnet ef migrations bundle --project src/BookStore.Infrastructure --startup-project src/BookStore.Api \
        --configuration ${CONFIGURATION} --target-runtime linux-x64 --self-contained -o /efbundle

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS api
WORKDIR /app
COPY --from=api-build /out ./
COPY --from=web-build /web/dist/index.html ./web/index.html
# Folders the app writes to, owned by the non-root user the app runs as.
RUN mkdir -p wwwroot/uploads logs && chown -R app:app wwwroot logs
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Storefront__IndexHtmlPath=/app/web/index.html \
    DOTNET_gcServer=0
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health/live HTTP/1.0\r\n\r\n" >&3 && head -1 <&3 | grep -q " 200 "'
ENTRYPOINT ["dotnet", "BookStore.Api.dll"]

FROM mcr.microsoft.com/dotnet/runtime-deps:${DOTNET_VERSION} AS migrator
WORKDIR /app
COPY --from=api-build /efbundle ./efbundle
COPY --from=api-build /out/appsettings.json ./
USER app
ENV ASPNETCORE_ENVIRONMENT=Production DOTNET_ENVIRONMENT=Production
ENTRYPOINT ["./efbundle"]

# ---------- web server ----------
FROM caddy:2-alpine AS web
COPY deploy/Caddyfile deploy/client-ip-*.caddy /etc/caddy/
COPY --from=web-build /web/dist /srv/web
