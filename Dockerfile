# syntax=docker/dockerfile:1
# Multi-arch build: docker buildx build --platform linux/amd64,linux/arm64 .
# The SDK stage runs on the build machine's own architecture and cross-publishes for the target.

# Base images are pinned by digest, so a build gets the same bytes until Dependabot proposes the
# next .NET 10 patch (it keeps the tag and moves the digest).
# The web app (web/) is built once, on the build machine, into the API's wwwroot.
FROM --platform=$BUILDPLATFORM node:22-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Training.Analyzers/Training.Analyzers.csproj src/Training.Analyzers/
COPY src/Training.Analyzers.CodeFixes/Training.Analyzers.CodeFixes.csproj src/Training.Analyzers.CodeFixes/
COPY src/Training.Api/Training.Api.csproj src/Training.Api/
COPY src/Training.Application/Training.Application.csproj src/Training.Application/
COPY src/Training.Domain/Training.Domain.csproj src/Training.Domain/
COPY src/Training.Infrastructure/Training.Infrastructure.csproj src/Training.Infrastructure/
RUN dotnet restore src/Training.Api/Training.Api.csproj -a $TARGETARCH
COPY .editorconfig ./
COPY src/ src/
COPY --from=web /src/src/Training.Api/wwwroot src/Training.Api/wwwroot
RUN dotnet publish src/Training.Api/Training.Api.csproj -c Release -a $TARGETARCH --no-restore -o /app/publish -p:UseAppHost=false

# Migration bundle: a single executable that applies pending migrations, run before the API starts.
FROM build AS bundle
ARG TARGETARCH
COPY .config/dotnet-tools.json .config/
RUN dotnet tool restore
# One bundle per context: the app's tables, then each feature's (see Data/ModuleDatabase.cs).
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Training.Api --configuration Release --context AppDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Training.Api --configuration Release --context BillingDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-billing
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Training.Api --configuration Release --context AiDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-ai
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Training.Api --configuration Release --context RetrievalDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-retrieval
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Training.Api --configuration Release --context MediaDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-media

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0@sha256:14ef568e29509363c849d0817d7cce71220d0c8b14d30911546320c956c09329 AS migrator
COPY --from=bundle /app/efbundle* /app/
USER $APP_UID
# The app's bundle first, then each feature's; the first that fails stops the rest.
ENTRYPOINT ["/bin/sh", "-c", "for bundle in /app/efbundle /app/efbundle-*; do \"$bundle\" || exit 1; done"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS final
# Conversions run in the API (no worker), so this image has ffmpeg, from the distribution's packages
# (Ubuntu, which the .NET images are built on): security updates come with the image, and it includes
# x264. That build is GPL: running it on your own servers asks nothing of you; shipping this image to
# others does. See docs/media.md.
RUN apt-get update \
    && apt-get install -y --no-install-recommends ffmpeg \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
# Runs as the image's non-root "app" user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Training.Api.dll"]
