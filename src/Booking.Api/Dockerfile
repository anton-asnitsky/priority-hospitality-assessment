# syntax=docker/dockerfile:1
# booking-api image (F-40). Build context: the repository root (docker compose build booking-api).
# Base images are pinned by digest; Dependabot (docker) proposes updates (F-43, T-48).
# Multi-stage: the SDK restores in locked mode and publishes; the runtime is aspnet alpine as non-root.

# Build on the runner's own platform: the output is framework-dependent IL (no apphost), so one build serves
# every target platform and only the short runtime stage runs under emulation for arm64 (F-43).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine@sha256:0294f285d062afacc8b5f6d7febb0cd4ee879320e5585fa15f2f4ebf1feb9ba7 AS build
WORKDIR /src
# Restore first, from project and lock files only, so source edits keep the restore layer cached.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Booking.Domain/Booking.Domain.csproj src/Booking.Domain/packages.lock.json src/Booking.Domain/
COPY src/Booking.Application/Booking.Application.csproj src/Booking.Application/packages.lock.json src/Booking.Application/
COPY src/Booking.Contracts/Booking.Contracts.csproj src/Booking.Contracts/packages.lock.json src/Booking.Contracts/
COPY src/BuildingBlocks.Messaging/BuildingBlocks.Messaging.csproj src/BuildingBlocks.Messaging/packages.lock.json src/BuildingBlocks.Messaging/
COPY src/Booking.Infrastructure/Booking.Infrastructure.csproj src/Booking.Infrastructure/packages.lock.json src/Booking.Infrastructure/
COPY src/BuildingBlocks.Observability/BuildingBlocks.Observability.csproj src/BuildingBlocks.Observability/packages.lock.json src/BuildingBlocks.Observability/
COPY src/Booking.Api/Booking.Api.csproj src/Booking.Api/packages.lock.json src/Booking.Api/
RUN dotnet restore src/Booking.Api/Booking.Api.csproj --locked-mode
COPY src/ src/
# The approved contract is embedded for Swagger (F-31).
COPY docs/api/openapi.yaml docs/api/openapi.yaml
RUN dotnet publish src/Booking.Api/Booking.Api.csproj -c Release --no-restore -o /app /p:UseAppHost=false \
    # Development settings (documented dev key, localhost connection string) never ship in the image.
    && rm -f /app/appsettings.Development.json

# The -extra variant ships tzdata (and ICU): the hotel time zone (Hotel__TimeZone, D-09) is an IANA id
# resolved at start-up, and plain alpine has no /usr/share/zoneinfo.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra@sha256:637d05adda7e5bd9e5ee940e75ac14da9e3970518de22af748a515a1512b3c77 AS runtime
# Alpine fixes reach the package index before a new base image is published; the Trivy gate (F-43)
# fails on any HIGH/CRITICAL that has a fix, so take them at build time.
RUN apk upgrade --no-cache
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Non-root user shipped by the .NET images (uid 1654).
USER $APP_UID
ENTRYPOINT ["dotnet", "Booking.Api.dll"]
