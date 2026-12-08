# syntax=docker/dockerfile:1
# CI only: the container the browser journeys run in (.github/workflows/image.yml, journeys job). Playwright's own .NET
# image (Chromium and every library it needs) of the version the Microsoft.Playwright package names, plus the exact .NET
# SDK build-tests compiles with, so a journeys shard starts testing without installing an SDK first. Pushed as
# ghcr.io/wacns-ai/kingshot-ci-journeys:<playwright>-sdk<sdk>-r<hash of this file>; the workflow builds it only when that
# key is not in the registry yet. Never deployed anywhere.
ARG PLAYWRIGHT
FROM mcr.microsoft.com/playwright/dotnet:v${PLAYWRIGHT}-noble
ARG SDK
ENV DOTNET_ROOT=/usr/share/dotnet \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
# The same installer setup-dotnet runs, into the image's own .NET folder (its runtimes stay).
RUN set -eu; \
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh; \
    bash /tmp/dotnet-install.sh --version "$SDK" --install-dir "$DOTNET_ROOT" --skip-non-versioned-files; \
    rm /tmp/dotnet-install.sh; \
    ln -sf "$DOTNET_ROOT/dotnet" /usr/bin/dotnet; \
    dotnet --list-sdks; \
    dotnet --list-sdks | grep -q "^$SDK "
