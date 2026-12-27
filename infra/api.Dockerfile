# syntax=docker/dockerfile:1.7
# ─────────────────────────────────────────────────────────────────────────────
#  PROD-образ API. Контекст сборки — корень репозитория:
#  docker build -f infra/api.Dockerfile -t memorandum-api .
#
#  SOURCE_REVISION — короткий git sha. Попадает в AssemblyInformationalVersion,
#  его отдаёт /api/health в поле version: по нему smoke подтверждает, что на стенде
#  именно эта сборка. При локальной сборке остаётся "local".
# ─────────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Копируем только файлы решений и проектов — слой restore кэшируется между коммитами.
COPY backend/global.json backend/NuGet.config backend/
COPY backend/src/Memorandum.Domain/Memorandum.Domain.csproj backend/src/Memorandum.Domain/
COPY backend/src/Memorandum.Application/Memorandum.Application.csproj backend/src/Memorandum.Application/
COPY backend/src/Memorandum.Infrastructure/Memorandum.Infrastructure.csproj backend/src/Memorandum.Infrastructure/
COPY backend/src/Memorandum.Api/Memorandum.Api.csproj backend/src/Memorandum.Api/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet restore backend/src/Memorandum.Api/Memorandum.Api.csproj

COPY backend/src/ backend/src/
ARG SOURCE_REVISION=local
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish backend/src/Memorandum.Api/Memorandum.Api.csproj -c Release -o /app --no-restore \
    -p:SourceRevisionId=${SOURCE_REVISION}

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends wget \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/attachments \
    && chown "${APP_UID}:${APP_UID}" /data/attachments
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_NOLOGO=true
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Memorandum.Api.dll"]
