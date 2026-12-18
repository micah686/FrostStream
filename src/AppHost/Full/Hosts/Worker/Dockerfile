# FrostStream Worker (downloads, media fetch, yt-dlp).
# Build from the repository root:  docker build -f src/AppHost/Full/Hosts/Worker/Dockerfile -t froststream/worker .
#
# The Worker downloads its own yt-dlp/ffmpeg/ffprobe binaries at startup (YtDlpBinaryDownloader),
# so the image only needs CA certificates (present in the base image) and a writable tool
# directory; no python or distro ffmpeg required.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Packages.props Directory.Build.props ./
COPY src/Shared/Contracts/ Shared/Contracts/
COPY src/Shared/Core/Shared.csproj Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/StorageExtensions.csproj Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ServiceDefaults.csproj Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/Conduit.NATS.csproj Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/YtDlpSharpLib.csproj Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/Worker/Worker.csproj Shared/Modules/Worker/
COPY src/AppHost/Full/Hosts/Worker/WorkerHost.csproj AppHost/Full/Hosts/Worker/
COPY src/AppHost/Full/Infrastructure/ AppHost/Full/Infrastructure/
COPY src/Shared/Persistence/ Shared/Persistence/
RUN dotnet restore AppHost/Full/Hosts/Worker/WorkerHost.csproj

COPY src/Shared/Core/ Shared/Core/
COPY src/Shared/Integrations/StorageExtensions/ Shared/Integrations/StorageExtensions/
COPY src/Shared/Hosting/ServiceDefaults/ Shared/Hosting/ServiceDefaults/
COPY src/Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/ Shared/Integrations/Vendor/Conduit.NATS/Conduit.NATS/
COPY src/Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/ Shared/Integrations/Vendor/YtDlpSharpLib/YtDlpSharpLib/
COPY src/Shared/Modules/Worker/ Shared/Modules/Worker/
COPY src/AppHost/Full/Hosts/Worker/ AppHost/Full/Hosts/Worker/
RUN dotnet publish AppHost/Full/Hosts/Worker/WorkerHost.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .

ENTRYPOINT ["dotnet", "FrostStream.Full.Worker.dll"]
