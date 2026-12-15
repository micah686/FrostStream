# FrostStream DataBridge (persistence, migrations, download orchestration).
# Build from the repository root:  docker build -f src/AppHost/Full/Hosts/DataBridge/Dockerfile -t froststream/databridge .
#
# Scheduled backups run in the dedicated BackupService container.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Packages.props Directory.Build.props ./
COPY src/Shared/Contracts/ Shared/Contracts/
COPY src/Shared/Core/Shared.csproj Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/StorageExtensions.csproj Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ServiceDefaults.csproj Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/Conduit.NATS.csproj Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/YtDlpSharpLib.csproj Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/DataBridge/DataBridge.csproj Shared/Modules/DataBridge/
COPY src/AppHost/Full/Hosts/DataBridge/DataBridgeHost.csproj AppHost/Full/Hosts/DataBridge/
COPY src/AppHost/Full/Infrastructure/ AppHost/Full/Infrastructure/
COPY src/Shared/Persistence/ Shared/Persistence/
COPY src/Shared/Integrations/Typesense/ Shared/Integrations/Typesense/
RUN dotnet restore AppHost/Full/Hosts/DataBridge/DataBridgeHost.csproj

COPY src/Shared/Core/ Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/ Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/ Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/ Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/DataBridge/ Shared/Modules/DataBridge/
COPY src/AppHost/Full/Hosts/DataBridge/ AppHost/Full/Hosts/DataBridge/
RUN dotnet publish AppHost/Full/Hosts/DataBridge/DataBridgeHost.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .

ENTRYPOINT ["dotnet", "FrostStream.Full.DataBridge.dll"]
