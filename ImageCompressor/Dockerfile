# syntax=docker/dockerfile:1
#
# One build, three images. Build from the repository root:
#
#   docker build -f ImageCompressor/Dockerfile --target api      -t image-compressor-api .
#   docker build -f ImageCompressor/Dockerfile --target worker   -t image-compressor-worker .
#   docker build -f ImageCompressor/Dockerfile --target migrator -t image-compressor-migrator .
#
# api      - ASP.NET Core API serving the built SPA from wwwroot (port 8080).
# worker   - ImageCompressor.Worker, the standalone image processing host.
# migrator - EF Core migrations bundle; runs once and exits (needs ConnectionStrings__ImageCompressorDb).
#
# The SDK and Node stages run on the build machine's platform and cross-publish for the target one,
# so multi-platform builds (linux/amd64, linux/arm64) need no emulation.

ARG DOTNET_VERSION=9.0
ARG NODE_VERSION=22

# ---------- SPA ----------
FROM --platform=$BUILDPLATFORM node:${NODE_VERSION}-alpine AS client
WORKDIR /src/ClientApp
COPY ClientApp/package.json ClientApp/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY ClientApp/ ./
# vite.config.ts writes the build to ../ImageCompressor/wwwroot.
RUN npm run build

# ---------- .NET restore + build ----------
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json ./
# Project files first: the restore layer is reused until a project file changes.
COPY ImageCompressor/ImageCompressor.csproj ImageCompressor/
COPY ImageCompressor.Authorization/ImageCompressor.Authorization.csproj ImageCompressor.Authorization/
COPY ImageCompressor.Caching/ImageCompressor.Caching.csproj ImageCompressor.Caching/
COPY ImageCompressor.Core/ImageCompressor.Core.csproj ImageCompressor.Core/
COPY ImageCompressor.EntityFramework/ImageCompressor.EntityFramework.csproj ImageCompressor.EntityFramework/
COPY ImageCompressor.Exceptions/ImageCompressor.Exceptions.csproj ImageCompressor.Exceptions/
COPY ImageCompressor.Messaging/ImageCompressor.Messaging.csproj ImageCompressor.Messaging/
COPY ImageCompressor.Models/ImageCompressor.Models.csproj ImageCompressor.Models/
COPY ImageCompressor.Processing/ImageCompressor.Processing.csproj ImageCompressor.Processing/
COPY ImageCompressor.Storage/ImageCompressor.Storage.csproj ImageCompressor.Storage/
COPY ImageCompressor.Worker/ImageCompressor.Worker.csproj ImageCompressor.Worker/
RUN dotnet restore ImageCompressor/ImageCompressor.csproj -a $TARGETARCH \
 && dotnet restore ImageCompressor.Worker/ImageCompressor.Worker.csproj -a $TARGETARCH
COPY . .

FROM build AS publish-api
ARG TARGETARCH
COPY --from=client /src/ImageCompressor/wwwroot ImageCompressor/wwwroot/
RUN dotnet publish ImageCompressor/ImageCompressor.csproj -c Release -a $TARGETARCH --no-restore \
    -o /out /p:UseAppHost=false

FROM build AS publish-worker
ARG TARGETARCH
RUN dotnet publish ImageCompressor.Worker/ImageCompressor.Worker.csproj -c Release -a $TARGETARCH --no-restore \
    -o /out /p:UseAppHost=false

FROM build AS publish-migrator
ARG TARGETARCH
# Same major as EF Core in the projects (AGENTS.md: packages follow net9.0).
ARG DOTNET_EF_VERSION=9.0.23
ENV PATH="$PATH:/root/.dotnet/tools"
RUN dotnet tool install --global dotnet-ef --version $DOTNET_EF_VERSION
# A self-contained bundle: the final image needs no .NET runtime.
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
 && dotnet ef migrations bundle \
    --project ImageCompressor.EntityFramework --startup-project ImageCompressor \
    --configuration Release --target-runtime "$RID" --self-contained --output /out/efbundle

# ---------- Images ----------
FROM mcr.microsoft.com/dotnet/runtime-deps:${DOTNET_VERSION} AS migrator
WORKDIR /app
COPY --from=publish-migrator /out/efbundle .
USER $APP_UID
# Applies pending migrations (idempotent) and exits.
ENTRYPOINT ["sh", "-c", "exec ./efbundle --connection \"$ConnectionStrings__ImageCompressorDb\""]

# FFmpeg compresses videos. The API has it too, because it can host the processing itself (Worker:Enabled).
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime
RUN apt-get update \
 && apt-get install -y --no-install-recommends ffmpeg \
 && rm -rf /var/lib/apt/lists/*

FROM runtime AS worker
WORKDIR /app
COPY --from=publish-worker /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "ImageCompressor.Worker.dll"]

FROM runtime AS api
WORKDIR /app
COPY --from=publish-api /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ImageCompressor.dll"]
