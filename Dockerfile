# syntax=docker/dockerfile:1
# The SDK runs on the build machine's own architecture and cross-publishes for the target one (arm64 for t4g
# servers, amd64 elsewhere), so a multi-platform build needs no emulation: the final stage has no RUN step.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY Kingshot-Utils/Kingshot-Utils.csproj Kingshot-Utils/
RUN dotnet restore Kingshot-Utils/Kingshot-Utils.csproj -a $TARGETARCH
COPY Kingshot-Utils/ Kingshot-Utils/
RUN dotnet publish Kingshot-Utils/Kingshot-Utils.csproj -c Release -a $TARGETARCH -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
ARG GIT_SHA=unknown
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    APP_COMMIT=$GIT_SHA
EXPOSE 8080
# The probe lives in the image, not in compose, so an image built before it existed has no health check and the
# self-heal job leaves it alone. Asks the site for /healthz on 8080 (see Diagnostics/SelfCheck.cs).
HEALTHCHECK --interval=30s --timeout=10s --retries=3 --start-period=180s CMD ["dotnet", "Kingshot-Utils.dll", "--healthcheck"]
# The aspnet image ships a non-root "app" user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Kingshot-Utils.dll"]
