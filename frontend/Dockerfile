# syntax=docker/dockerfile:1
# frontend image (F-40). Build context: frontend/. The SPA is built once and served by unprivileged nginx,
# which also proxies /api to booking-api, so the browser only ever talks to one origin (ADR 0009, 0010).

# Static assets are platform-independent: build once on the runner's platform; only the runtime stage is per-platform (F-43).
FROM --platform=$BUILDPLATFORM node:24-alpine@sha256:c20202e30389495313c0525dea9595a486ff2b09dda6bdf40bf95706e2498a54 AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
# `npm run build` = AntD CSS extraction, type check, Vite build and the /search bundle budget.
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.31-alpine@sha256:b5047b9b76845eac124358373c6852377c52e4b05834a47647e955dd91cb8f1e AS runtime
# Alpine fixes reach the package index before a new base image is published; the Trivy gate (F-43)
# fails on any HIGH/CRITICAL that has a fix, so take them at build time (as root, then back to 101).
USER root
# nginx itself is left to the pinned base image (a newer nginx package could reset the unprivileged layout).
RUN apk upgrade --no-cache --ignore nginx
# Rendered by the image's entrypoint (envsubst) into /etc/nginx/conf.d/default.conf.
COPY docker/default.conf.template /etc/nginx/templates/default.conf.template
COPY docker/security-headers.inc /etc/nginx/snippets/security-headers.inc
COPY --chmod=0755 docker/10-validate-env.sh /docker-entrypoint.d/10-validate-env.sh
COPY --from=build /app/dist /usr/share/nginx/html
# Only these variables are substituted, so nginx's own $uri, $host, ... stay intact.
ENV NGINX_ENVSUBST_FILTER="^(HOTEL_TIME_ZONE|API_UPSTREAM)$" \
    HOTEL_TIME_ZONE=Asia/Jerusalem \
    API_UPSTREAM=http://booking-api:8080
EXPOSE 8080
USER 101
