FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/AdPilot.Api/AdPilot.Api.csproj src/AdPilot.Api/packages.lock.json src/AdPilot.Api/
RUN dotnet restore src/AdPilot.Api/AdPilot.Api.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/AdPilot.Api/AdPilot.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# curl is used by the compose healthcheck only.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AdPilot.Api.dll"]
