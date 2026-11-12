# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Kingshot-Utils/Kingshot-Utils.csproj Kingshot-Utils/
RUN dotnet restore Kingshot-Utils/Kingshot-Utils.csproj
COPY Kingshot-Utils/ Kingshot-Utils/
RUN dotnet publish Kingshot-Utils/Kingshot-Utils.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# The aspnet image ships a non-root "app" user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Kingshot-Utils.dll"]
