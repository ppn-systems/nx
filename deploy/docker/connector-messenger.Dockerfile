# syntax=docker/dockerfile:1
# Native AOT image for satellites/Nx.Connector.Messenger. Build context = repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble-aot AS build
WORKDIR /src

# Restore layer: props + project files only (cached until dependencies change).
COPY Directory.Build.props Directory.Packages.props nuget.config ./
COPY contracts/ contracts/
COPY server/ server/
COPY satellites/ satellites/
RUN dotnet restore satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -r linux-x64

RUN dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64 --no-restore \
    -p:PublishAot=true -o /out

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
