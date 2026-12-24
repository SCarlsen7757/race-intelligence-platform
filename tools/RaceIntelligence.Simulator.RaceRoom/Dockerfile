# The simulated races of the demo server (compose.raceroom-demo.yml).
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f tools/RaceIntelligence.Simulator.RaceRoom/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
# The channel generator reads these at compile time.
COPY channels/ ./channels/
COPY src/ ./src/
COPY tools/RaceIntelligence.Simulator.RaceRoom/ ./tools/RaceIntelligence.Simulator.RaceRoom/

RUN dotnet restore tools/RaceIntelligence.Simulator.RaceRoom/RaceIntelligence.Simulator.RaceRoom.csproj
RUN dotnet publish tools/RaceIntelligence.Simulator.RaceRoom/RaceIntelligence.Simulator.RaceRoom.csproj \
        --configuration Release \
        --no-restore \
        --output /app/publish

# Not the plain runtime, because the service defaults that it shares with the servers need ASP.NET.
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS app

# Where the demo server notes that its history is made. Handed over before USER, because a new volume
# takes its owner from this folder.
RUN mkdir /history && chown $APP_UID /history

WORKDIR /app
COPY --from=build /app/publish ./

USER $APP_UID

ENTRYPOINT ["dotnet", "RaceIntelligence.Simulator.RaceRoom.dll"]
