# syntax=docker/dockerfile:1
# notification-worker image (F-52). Build context: the repository root (docker compose build notification-worker).
# Same base images, digests and hardening as booking-api (F-40, F-43): locked restore, framework-dependent publish,
# non-root runtime. Dependabot (docker) proposes digest updates.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine@sha256:0294f285d062afacc8b5f6d7febb0cd4ee879320e5585fa15f2f4ebf1feb9ba7 AS build
WORKDIR /src
# Restore first, from project and lock files only, so source edits keep the restore layer cached.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Booking.Contracts/Booking.Contracts.csproj src/Booking.Contracts/packages.lock.json src/Booking.Contracts/
COPY src/BuildingBlocks.Messaging/BuildingBlocks.Messaging.csproj src/BuildingBlocks.Messaging/packages.lock.json src/BuildingBlocks.Messaging/
COPY src/BuildingBlocks.ServiceClients/BuildingBlocks.ServiceClients.csproj src/BuildingBlocks.ServiceClients/packages.lock.json src/BuildingBlocks.ServiceClients/
COPY src/BuildingBlocks.Observability/BuildingBlocks.Observability.csproj src/BuildingBlocks.Observability/packages.lock.json src/BuildingBlocks.Observability/
COPY src/Notification.Worker/Notification.Worker.csproj src/Notification.Worker/packages.lock.json src/Notification.Worker/
RUN dotnet restore src/Notification.Worker/Notification.Worker.csproj --locked-mode
COPY src/Booking.Contracts/ src/Booking.Contracts/
COPY src/BuildingBlocks.Messaging/ src/BuildingBlocks.Messaging/
COPY src/BuildingBlocks.ServiceClients/ src/BuildingBlocks.ServiceClients/
COPY src/BuildingBlocks.Observability/ src/BuildingBlocks.Observability/
COPY src/Notification.Worker/ src/Notification.Worker/
RUN dotnet publish src/Notification.Worker/Notification.Worker.csproj -c Release --no-restore -o /app /p:UseAppHost=false \
    && rm -f /app/appsettings.Development.json

# Plain e-mail text needs no tzdata or ICU (ISO dates, invariant amounts), but the -extra variant keeps one runtime
# image for every service, so Trivy and Dependabot track a single base.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine-extra@sha256:637d05adda7e5bd9e5ee940e75ac14da9e3970518de22af748a515a1512b3c77 AS runtime
RUN apk upgrade --no-cache
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Notification.Worker.dll"]
