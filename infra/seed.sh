#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────────────
#  Memorandum — ручная загрузка сидов, без изменения схемы БД.
#
#  Использование из любого каталога:
#    ./infra/seed.sh [infra/seed-data.json]
#    CONNECTION="Host=localhost;Database=...;Username=...;Password=..." ./infra/seed.sh
#
#  Строка подключения совпадает с infra/migrations.sh: явная CONNECTION имеет
#  приоритет, затем ConnectionStrings__Postgres, POSTGRES_DB/USER/PASSWORD,
#  infra/.env, затем appsettings.Development.json.
#  Для Compose PostgreSQL с хоста обычно нужен Host=localhost; имя db доступно
#  только внутри Compose-сети. Пароль подключения не выводится.
#
#  Переменные: SEED_DATA_FILE, SEED_ENABLED=true|false, DOTNET, ENVIRONMENT.
# ─────────────────────────────────────────────────────────────────────────────
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT/backend/tools/Memorandum.Seeding"
DOTNET="${DOTNET:-dotnet}"
ENVIRONMENT="${ENVIRONMENT:-Development}"

# shellcheck source=infra/lib/database-connection.sh
source "$ROOT/infra/lib/database-connection.sh"

die() {
  echo "Ошибка: $*" >&2
  exit 1
}

usage() {
  sed -n '2,16p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
}

case "${1:-}" in
  -h | --help | help)
    usage
    exit 0
    ;;
esac

if [[ -z "${SEED_ENABLED:-}" ]]; then
  SEED_ENABLED="$(read_env_value "$ROOT/infra/.env" SEED_ENABLED 2>/dev/null || true)"
fi
SEED_ENABLED="${SEED_ENABLED:-true}"
[[ "$SEED_ENABLED" == "true" ]] || die "сиды выключены: SEED_ENABLED=$SEED_ENABLED"

if [[ -z "${SEED_DATA_FILE:-}" ]]; then
  SEED_DATA_FILE="$(read_env_value "$ROOT/infra/.env" SEED_DATA_FILE 2>/dev/null || true)"
fi
FILE="${1:-${SEED_DATA_FILE:-infra/seed-data.json}}"
case "$FILE" in
  /*) ;;
  *) FILE="$ROOT/$FILE" ;;
esac
[[ -f "$FILE" ]] || die "файл сидов не найден: $FILE"
command -v "$DOTNET" >/dev/null 2>&1 \
  || die "dotnet не найден. Установите SDK 10 или задайте DOTNET=/путь/к/dotnet"

resolve_connection || die "не найдена строка подключения. Задайте CONNECTION=\"Host=localhost;Database=...;Username=...;Password=...\", ConnectionStrings__Postgres или конфигурацию в infra/.env/appsettings.Development.json"

export ASPNETCORE_ENVIRONMENT="$ENVIRONMENT"
export Seed__Enabled=true
export Seed__DataFile="$FILE"
export ConnectionStrings__Postgres="$RESOLVED_CONNECTION"

echo "Сиды: $FILE (окружение $ENVIRONMENT)"
"$DOTNET" run --project "$PROJECT" -c Release -- "$FILE"
