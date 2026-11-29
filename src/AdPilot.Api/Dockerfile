FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/AdPilot.Domain/AdPilot.Domain.csproj src/AdPilot.Domain/packages.lock.json src/AdPilot.Domain/
COPY src/AdPilot.Application/AdPilot.Application.csproj src/AdPilot.Application/packages.lock.json src/AdPilot.Application/
COPY src/AdPilot.Infrastructure/AdPilot.Infrastructure.csproj src/AdPilot.Infrastructure/packages.lock.json src/AdPilot.Infrastructure/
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
CMD ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} dotnet AdPilot.Api.dll"]
