#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────────────
#  Memorandum — ручные миграции EF Core.
#
#  Использование из любого каталога:
#    ./infra/migrations.sh add AddProjects
#    ./infra/migrations.sh list
#    ./infra/migrations.sh script [ОТ..ДО] [--idempotent] [--output file.sql]
#    ./infra/migrations.sh apply
#    ./infra/migrations.sh remove
#
#  dotnet-ef устанавливается локально в backend/.tools. Команды add/script/remove
#  работают без БД; list/apply требуют доступную PostgreSQL.
#  Строка подключения: CONNECTION (приоритет), ConnectionStrings__Postgres,
#  POSTGRES_DB/USER/PASSWORD, infra/.env или appsettings.Development.json.
#  Для Compose PostgreSQL с хоста обычно нужен Host=localhost; имя db доступно
#  только контейнерам в Compose-сети.
# ─────────────────────────────────────────────────────────────────────────────
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BACKEND="$ROOT/backend"
INFRA="$BACKEND/src/Memorandum.Infrastructure"
MIGRATIONS="$INFRA/Persistence/Migrations"
TOOLS="$BACKEND/.tools"
DOTNET="${DOTNET:-dotnet}"
EF_VERSION="${EF_VERSION:-10.0.15}"
EF="$TOOLS/dotnet-ef"

# shellcheck source=infra/lib/database-connection.sh
source "$ROOT/infra/lib/database-connection.sh"

die() {
  echo "Ошибка: $*" >&2
  exit 1
}

usage() {
  sed -n '2,18p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
}

ensure_ef() {
  command -v "$DOTNET" >/dev/null 2>&1 || die "dotnet не найден. Установите SDK 10 или задайте DOTNET=/путь/к/dotnet"
  [[ -f "$INFRA/Memorandum.Infrastructure.csproj" ]] || die "не найден backend-проект: $INFRA"
  [[ -d "$MIGRATIONS" ]] || die "не найден каталог миграций: $MIGRATIONS"

  if [[ -x "$EF" ]]; then
    return
  fi

  mkdir -p "$TOOLS"
  echo "Ставлю dotnet-ef $EF_VERSION в backend/.tools …"
  "$DOTNET" tool install dotnet-ef --tool-path "$TOOLS" --version "$EF_VERSION" >/dev/null
}

run_ef() {
  "$EF" "$@" --project "$INFRA" --startup-project "$INFRA"
}

require_connection() {
  resolve_connection || die "не найдена строка подключения. Задайте CONNECTION=\"Host=localhost;Database=...;Username=...;Password=...\", ConnectionStrings__Postgres или конфигурацию в infra/.env/appsettings.Development.json"
}

command="${1:-}"
[[ -n "$command" ]] || { usage; exit 1; }
shift

case "$command" in
  add)
    name="${1:-}"
    [[ -n "$name" ]] || die "укажите имя миграции: ./infra/migrations.sh add AddProjects"
    [[ "$name" =~ ^[A-Za-z][A-Za-z0-9]*$ ]] \
      || die "имя миграции — латиница и цифры, с заглавной буквы (например AddProjects)"
    ensure_ef
    run_ef migrations add "$name" --output-dir Persistence/Migrations
    echo
    echo "Готово. Проверьте $MIGRATIONS — файлы нужно закоммитить."
    ;;

  list)
    require_connection
    ensure_ef
    run_ef migrations list --connection "$RESOLVED_CONNECTION"
    ;;

  script)
    ensure_ef
    run_ef migrations script "$@"
    ;;

  apply)
    require_connection
    ensure_ef
    run_ef database update --connection "$RESOLVED_CONNECTION"
    ;;

  remove)
    ensure_ef
    run_ef migrations remove --force
    ;;

  -h | --help | help)
    usage
    ;;

  *)
    die "неизвестная команда «$command». Доступно: add, list, script, apply, remove"
    ;;
esac
