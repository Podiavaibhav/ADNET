FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/AdPilot.Domain/AdPilot.Domain.csproj src/AdPilot.Domain/packages.lock.json src/AdPilot.Domain/
COPY src/AdPilot.Application/AdPilot.Application.csproj src/AdPilot.Application/packages.lock.json src/AdPilot.Application/
COPY src/AdPilot.Infrastructure/AdPilot.Infrastructure.csproj src/AdPilot.Infrastructure/packages.lock.json src/AdPilot.Infrastructure/
COPY src/AdPilot.Worker/AdPilot.Worker.csproj src/AdPilot.Worker/packages.lock.json src/AdPilot.Worker/

RUN dotnet restore src/AdPilot.Worker/AdPilot.Worker.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/AdPilot.Worker/AdPilot.Worker.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "AdPilot.Worker.dll"]
