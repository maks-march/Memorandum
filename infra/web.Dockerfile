# syntax=docker/dockerfile:1.7
# ─────────────────────────────────────────────────────────────────────────────
#  PROD-образ фронта: сборка Vite → раздача nginx + прокси /api на api:8080
#  docker build -f infra/web.Dockerfile -t memorandum-web .
#
#  APP_VERSION — короткий git sha, попадает в бандл как VITE_APP_VERSION и
#  показывается бейджем: smoke видит, какая статика реально раздаётся.
# ─────────────────────────────────────────────────────────────────────────────
FROM node:26-alpine AS build
WORKDIR /app
COPY frontend/package*.json ./
RUN --mount=type=cache,id=npm,target=/root/.npm \
    npm ci --no-audit --no-fund
COPY frontend/ ./
ARG APP_VERSION=local
ENV VITE_APP_VERSION=${APP_VERSION}
RUN npm run build \
    && find dist/assets -type f \( -name '*.js' -o -name '*.css' -o -name '*.svg' \) -exec gzip -9 -k {} +

FROM nginx:1.31-alpine-slim
RUN rm -f /etc/nginx/conf.d/default.conf
COPY infra/nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY infra/nginx/snippets /etc/nginx/snippets
COPY --from=build /app/dist /usr/share/nginx/html
ENV APP_HOST=localhost
EXPOSE 80 443
