#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────────────
#  Memorandum — наполнение базы демонстрационными данными.
#
#  Читает infra/seed-data.json: организация, пользователи (admin/admin),
#  версии схем, проекты и документы. Повторный запуск безопасен — записи
#  ищутся по естественным ключам и не создаются второй раз.
#
#  Использование:
#    ./infra/seed.sh                          # файл из SEED_DATA_FILE или по умолчанию
#    ./infra/seed.sh infra/seed-data.json     # свой файл
#    CONNECTION="Host=...;Database=..." ./infra/seed.sh
#
#  Переменные (их же задаёт infra/.env.example):
#    SEED_DATA_FILE — путь к файлу сидов, по умолчанию infra/seed-data.json
#    SEED_ENABLED   — флаг сидов, по умолчанию true: инструмент всегда включает
#                     их явно, в каком бы окружении его ни запустили
#    CONNECTION     — строка подключения; без неё берётся из конфигурации API
#                     (appsettings.Development.json или ConnectionStrings__Postgres)
#    DOTNET         — путь к dotnet, по умолчанию из PATH
#    ENVIRONMENT    — окружение, по умолчанию Development (в нём сиды и так включены;
#                     инструмент работает и в других — флаг он выставляет сам)
# ─────────────────────────────────────────────────────────────────────────────
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT/backend/tools/Memorandum.Seeding"
DOTNET="${DOTNET:-dotnet}"
ENVIRONMENT="${ENVIRONMENT:-Development}"

die() {
  echo "Ошибка: $*" >&2
  exit 1
}

usage() {
  sed -n '2,20p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
}

case "${1:-}" in
  -h | --help | help)
    usage
    exit 0
    ;;
esac

# Файл из infra/.env читается так же, как его читает compose: значения
# переменных окружения важнее.
if [[ -f "$ROOT/infra/.env" ]]; then
  set -a
  # shellcheck disable=SC1091
  . "$ROOT/infra/.env"
  set +a
fi

FILE="${1:-${SEED_DATA_FILE:-infra/seed-data.json}}"

# Относительный путь считается от корня репозитория: SEED_DATA_FILE в .env
# задан именно так — и для скрипта, и для контейнера.
case "$FILE" in
  /*) ;;
  *) FILE="$ROOT/$FILE" ;;
esac

[[ -f "$FILE" ]] || die "файл сидов не найден: $FILE"
command -v "$DOTNET" >/dev/null 2>&1 \
  || die "dotnet не найден. Установите SDK 10 или задайте DOTNET=/путь/к/dotnet"

export ASPNETCORE_ENVIRONMENT="$ENVIRONMENT"

# Флаг из .env включает сиды в контейнере; инструменту они нужны всегда.
if [[ "${SEED_ENABLED:-true}" != "true" ]]; then
  die "сиды выключены: в infra/.env SEED_ENABLED=$SEED_ENABLED"
fi

export Seed__Enabled=true

# Строка подключения из окружения важнее файла настроек — так же, как в API.
if [[ -n "${CONNECTION:-}" ]]; then
  export ConnectionStrings__Postgres="$CONNECTION"
fi

echo "Сиды: $FILE (окружение $ENVIRONMENT)"

"$DOTNET" run --project "$PROJECT" -c Release -- "$FILE"
