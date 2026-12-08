# syntax=docker/dockerfile:1
# The SDK runs on the build machine's own architecture and cross-publishes for the target one (arm64 for t4g
# servers, amd64 elsewhere), so a multi-platform build needs no emulation: the final stage has no RUN step.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
# NuGet packages live in a cache mount, not in a layer. Kept in the restore layer they made it about 670 MB per
# architecture: CI's build cache (type=gha) then spent 45-75 s downloading that layer on every hit (a real restore takes
# about 11 s) and up to 5 minutes uploading it again whenever the repository's 10 GB of Actions cache had evicted it.
# One mount per architecture (sharing=locked), so the two parallel builds never write the same package folder at once.
# Publish restores too (no --no-restore): when the restore layer comes from the build cache but this machine's mount is
# empty, NuGet sees the missing packages (its no-op check looks for them) and downloads them instead of failing.
COPY Kingshot-Utils/Kingshot-Utils.csproj Kingshot-Utils/
RUN --mount=type=cache,id=nuget-$TARGETARCH,target=/root/.nuget/packages,sharing=locked     dotnet restore Kingshot-Utils/Kingshot-Utils.csproj -a $TARGETARCH
COPY Kingshot-Utils/ Kingshot-Utils/
RUN --mount=type=cache,id=nuget-$TARGETARCH,target=/root/.nuget/packages,sharing=locked     dotnet publish Kingshot-Utils/Kingshot-Utils.csproj -c Release -a $TARGETARCH -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# The commit /healthz reports when nothing else says so. The Oracle server's compose file sets APP_COMMIT itself on
# every deploy (deploy/oracle/compose.yml): an image built for a pull request has that pull request's test-merge commit
# here, and is deployed unchanged once the pull request merges.
ARG GIT_SHA=unknown
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    APP_COMMIT=$GIT_SHA
EXPOSE 8080
# The probe lives in the image, not in compose, so an image built before it existed has no health check and the
# self-heal job leaves it alone. Asks the site for /healthz on 8080 (see Diagnostics/SelfCheck.cs).
HEALTHCHECK --interval=30s --timeout=10s --retries=3 --start-period=900s CMD ["dotnet", "Kingshot-Utils.dll", "--healthcheck"]
# The aspnet image ships a non-root "app" user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Kingshot-Utils.dll"]
