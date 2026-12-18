# FrostStream Scheduler (Quartz; serves the /quartz dashboard).
# Build from the repository root:  docker build -f src/AppHost/Full/Hosts/Scheduler/Dockerfile -t froststream/scheduler .

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Packages.props Directory.Build.props ./
COPY src/Shared/Contracts/ Shared/Contracts/
COPY src/Shared/Core/Shared.csproj Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/StorageExtensions.csproj Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ServiceDefaults.csproj Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/Conduit.NATS.csproj Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/YtDlpSharpLib.csproj Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/Scheduler/Scheduler.csproj Shared/Modules/Scheduler/
COPY src/AppHost/Full/Hosts/Scheduler/SchedulerHost.csproj AppHost/Full/Hosts/Scheduler/
COPY src/AppHost/Full/Infrastructure/ AppHost/Full/Infrastructure/
COPY src/Shared/Persistence/ Shared/Persistence/
RUN dotnet restore AppHost/Full/Hosts/Scheduler/SchedulerHost.csproj

COPY src/Shared/Core/ Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/ Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/ Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/ Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/Scheduler/ Shared/Modules/Scheduler/
COPY src/AppHost/Full/Hosts/Scheduler/ AppHost/Full/Hosts/Scheduler/
RUN dotnet publish AppHost/Full/Hosts/Scheduler/SchedulerHost.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "FrostStream.Full.Scheduler.dll"]
