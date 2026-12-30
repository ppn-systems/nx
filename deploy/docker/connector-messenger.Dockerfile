# syntax=docker/dockerfile:1
# Native AOT image for satellites/Nx.Connector.Messenger. Build context = repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble-aot AS build
WORKDIR /src

# Restore layer: props + project files only (cached until dependencies change).
COPY Directory.Build.props Directory.Packages.props nuget.config ./
COPY contracts/Directory.Build.props contracts/
COPY contracts/Nx.Contracts.Chat/Nx.Contracts.Chat.csproj contracts/Nx.Contracts.Chat/
COPY contracts/Nx.Contracts.Common/Nx.Contracts.Common.csproj contracts/Nx.Contracts.Common/
COPY contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj contracts/Nx.Contracts.Identity/
COPY contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj contracts/Nx.Contracts.Omnichannel/
COPY contracts/Nx.Contracts.Storage/Nx.Contracts.Storage.csproj contracts/Nx.Contracts.Storage/
COPY satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj satellites/Nx.Connector.Messenger/
COPY satellites/Nx.Satellites.Http/Nx.Satellites.Http.csproj satellites/Nx.Satellites.Http/
COPY satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj satellites/Nx.Satellites.Media/
COPY satellites/Nx.Satellites.Runtime/Nx.Satellites.Runtime.csproj satellites/Nx.Satellites.Runtime/
COPY server/Nx.Abstractions/Nx.Abstractions.csproj server/Nx.Abstractions/
COPY server/Nx.Domain/Nx.Domain.csproj server/Nx.Domain/
COPY server/Nx.Infrastructure/Nx.Infrastructure.csproj server/Nx.Infrastructure/
RUN dotnet restore satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -r linux-x64

# Sources (changes here do not invalidate the restore layer).
# One folder for each project of the closure, so that a change elsewhere keeps the publish cached.
COPY .editorconfig ./
COPY contracts/ contracts/
COPY satellites/Nx.Connector.Messenger/ satellites/Nx.Connector.Messenger/
COPY satellites/Nx.Satellites.Http/ satellites/Nx.Satellites.Http/
COPY satellites/Nx.Satellites.Media/ satellites/Nx.Satellites.Media/
COPY satellites/Nx.Satellites.Runtime/ satellites/Nx.Satellites.Runtime/
COPY server/Nx.Abstractions/ server/Nx.Abstractions/
COPY server/Nx.Domain/ server/Nx.Domain/
COPY server/Nx.Infrastructure/ server/Nx.Infrastructure/

# Without analyzers: CI runs them once, on every project. The errors of the AOT compiler itself stay errors.
RUN dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64 --no-restore \
    -p:PublishAot=true -p:RunAnalyzers=false -o /out

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled AS final
ARG VERSION=0.0.0
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/ppn-systems/nx" \
      org.opencontainers.image.version="$VERSION" \
      org.opencontainers.image.revision="$REVISION" \
      org.opencontainers.image.title="nx-connector-messenger"
WORKDIR /app
COPY --from=build /out/ ./
USER $APP_UID
ENTRYPOINT ["/app/Nx.Connector.Messenger"]
