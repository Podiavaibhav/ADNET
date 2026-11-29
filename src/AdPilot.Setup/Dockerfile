FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/AdPilot.Domain/AdPilot.Domain.csproj src/AdPilot.Domain/packages.lock.json src/AdPilot.Domain/
COPY src/AdPilot.Application/AdPilot.Application.csproj src/AdPilot.Application/packages.lock.json src/AdPilot.Application/
COPY src/AdPilot.Infrastructure/AdPilot.Infrastructure.csproj src/AdPilot.Infrastructure/packages.lock.json src/AdPilot.Infrastructure/
COPY src/AdPilot.Setup/AdPilot.Setup.csproj src/AdPilot.Setup/packages.lock.json src/AdPilot.Setup/

RUN dotnet restore src/AdPilot.Setup/AdPilot.Setup.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/AdPilot.Setup/AdPilot.Setup.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "AdPilot.Setup.dll"]
