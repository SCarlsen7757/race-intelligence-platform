# syntax=docker/dockerfile:1
#
# The identity service with the admin portal it serves, plus the migration bundle for its database.
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f src/RaceIntelligence.Identity.Api/Dockerfile --target app .
#
# `app` is the service, `migrate` a one-shot image that prepares the database, for the same reasons
# as in src/RaceIntelligence.Ingest.RaceRoom/Dockerfile.

FROM node:26-slim AS portal
WORKDIR /web
# Every workspace's manifest, because the one lockfile covers them all.
COPY web/package.json web/package-lock.json ./
COPY web/packages/shared/package.json packages/shared/
COPY web/apps/admin/package.json apps/admin/
COPY web/apps/home/package.json apps/home/
COPY web/apps/raceroom/package.json apps/raceroom/
RUN npm ci
COPY web/ ./
RUN npm run build --workspace apps/admin

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS restore
WORKDIR /src
# Only what a restore reads, so that the packages stay cached when code changes. Without
# Directory.Packages.props a restore says that every package lacks a version.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY --parents src/*/*.csproj ./
RUN dotnet restore src/RaceIntelligence.Identity.Api/RaceIntelligence.Identity.Api.csproj

FROM restore AS bundle-build
COPY .config/dotnet-tools.json ./.config/
RUN dotnet tool restore
# A self-contained bundle needs the assets of one concrete runtime.
RUN dotnet restore src/RaceIntelligence.Identity/RaceIntelligence.Identity.csproj --runtime linux-x64
COPY src/ ./src/
RUN dotnet ef migrations bundle \
        --project src/RaceIntelligence.Identity/RaceIntelligence.Identity.csproj \
        --context IdentityDbContext \
        --configuration Release \
        --self-contained \
        --runtime linux-x64 \
        --output /app/efbundle \
        --verbose

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0 AS migrate
# Npgsql looks for this library on its first connection and logs an error without it.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=bundle-build /app/efbundle ./efbundle
# Compose supplies the connection string, so it never ends up in the image.
ENTRYPOINT ["/app/efbundle"]

FROM restore AS app-build
COPY src/ ./src/
RUN dotnet publish src/RaceIntelligence.Identity.Api/RaceIntelligence.Identity.Api.csproj \
        --configuration Release \
        --no-restore \
        --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS app
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

# The keys that sign login cookies. Mount a volume here, or every restart signs the admins out.
# Created and handed over before USER, because a new volume takes its owner from this folder.
RUN mkdir /login-keys && chown $APP_UID /login-keys && chmod 700 /login-keys
ENV Identity__LoginKeysPath=/login-keys

WORKDIR /app
COPY --from=app-build /app/publish ./
COPY --from=portal /web/apps/admin/dist ./wwwroot

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID

ENTRYPOINT ["dotnet", "RaceIntelligence.Identity.Api.dll"]
