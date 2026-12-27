# syntax=docker/dockerfile:1
#
# The live hub — the WebSocket publish/view service the dashboard and collector both talk to.
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f src/RaceIntelligence.Web/Dockerfile .
#
# No migration stage here, unlike the ingest API: the hub holds no database credentials by design.
# Everything it serves arrives over the publishing socket, and what several hubs share is in Redis for as long as a race
# lasts, so there is no schema for it to own.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Only what a restore reads, so that the packages stay cached when code changes. Without
# Directory.Packages.props a restore says that every package lacks a version.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY --parents src/*/*.csproj ./
RUN dotnet restore src/RaceIntelligence.Web/RaceIntelligence.Web.csproj

COPY src/ ./src/
RUN dotnet publish src/RaceIntelligence.Web/RaceIntelligence.Web.csproj \
        --configuration Release \
        --no-restore \
        --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS app
WORKDIR /app
COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID

# Refuses to boot without Identity__BaseUrl and Identity__ServiceKey.
# That is deliberate — a hub that accepted every origin because a setting was forgotten would defeat
# the setting's entire purpose. See compose.raceroom.yml.
ENTRYPOINT ["dotnet", "RaceIntelligence.Web.dll"]
