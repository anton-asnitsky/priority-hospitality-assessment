# syntax=docker/dockerfile:1
# gateway image (F-50, ADR 0010). Build context: the repository root (docker compose build gateway).
# Same pattern as booking-api: digest-pinned bases (Dependabot docker), locked restore, non-root aspnet alpine.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine@sha256:044eb0d119adb0b9f8a2a9ad039742d61aa70ff17a8e9d67648464250da0193e AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BuildingBlocks.Observability/BuildingBlocks.Observability.csproj src/BuildingBlocks.Observability/packages.lock.json src/BuildingBlocks.Observability/
COPY src/Gateway/Gateway.csproj src/Gateway/packages.lock.json src/Gateway/
RUN dotnet restore src/Gateway/Gateway.csproj --locked-mode
COPY src/BuildingBlocks.Observability/ src/BuildingBlocks.Observability/
COPY src/Gateway/ src/Gateway/
RUN dotnet publish src/Gateway/Gateway.csproj -c Release --no-restore -o /app /p:UseAppHost=false

# The same runtime base as booking-api (one digest for Dependabot to move, one set of Trivy findings).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra@sha256:84b15b63c7852525262cc51a5bdd03739fb255c55e42107d8cc314740a83b36a AS runtime
RUN apk upgrade --no-cache
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Gateway.dll"]
