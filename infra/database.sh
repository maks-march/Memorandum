#!/usr/bin/env bash
# Экспорт и загрузка data-only PostgreSQL dump для локальной разработки.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck source=infra/lib/database-connection.sh
source "$ROOT/infra/lib/database-connection.sh"

die() { echo "Ошибка: $*" >&2; exit 1; }

command_name="${1:-}"
if [[ "$command_name" == "-h" || "$command_name" == "--help" || "$command_name" == "help" ]]; then
  cat <<'HELP'
Использование:
  ./infra/database.sh dump [файл]     создать custom data-only dump текущей БД
  ./infra/database.sh restore [файл]  загрузить dump в пустую уже мигрированную БД

По умолчанию файл задаётся DEV_DATABASE_DUMP (infra/.env); иначе infra/dumps/dev.dump.
Для восстановления сначала примените миграции командой `dotnet ef database update`; подключение настраивается через `ConnectionStrings__Postgres` или `infra/.env`.
HELP
  exit 0
fi
shift || true
resolve_connection || die "не найдена строка подключения; задайте CONNECTION, ConnectionStrings__Postgres или infra/.env"
file="${1:-}"
if [[ -z "$file" ]]; then
  file="${DEV_DATABASE_DUMP:-$(read_env_value "$ROOT/infra/.env" DEV_DATABASE_DUMP 2>/dev/null || true)}"
fi
file="${file:-./dumps/dev.dump}"
case "$file" in
  /*) ;;
  *) file="$ROOT/infra/${file#./}" ;;
esac

case "$command_name" in
  dump)
    command -v pg_dump >/dev/null 2>&1 || die "pg_dump не найден (нужны PostgreSQL client tools)"
    mkdir -p "$(dirname "$file")"
    temp_file="${file}.tmp"
    trap 'rm -f "$temp_file"' EXIT
    pg_dump --format=custom --data-only --no-owner --no-acl \
      --exclude-table-data='public."__EFMigrationsHistory"' \
      --exclude-table-data=public._infra_dev_dump_state \
      --file="$temp_file" "$RESOLVED_CONNECTION"
    mv "$temp_file" "$file"
    trap - EXIT
    echo "Дамп данных записан: $file"
    ;;
  restore)
    [[ -s "$file" ]] || die "дамп не найден или пуст: $file"
    command -v pg_restore >/dev/null 2>&1 || die "pg_restore не найден (нужны PostgreSQL client tools)"
    command -v psql >/dev/null 2>&1 || die "psql не найден (нужны PostgreSQL client tools)"
    migrated="$(psql "$RESOLVED_CONNECTION" -tAqc "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL")"
    [[ "$migrated" == "t" ]] || die "сначала примените миграции: dotnet ef database update (команды — infra/DATABASE.md)"
    nonempty="$(psql "$RESOLVED_CONNECTION" -tAqc "SELECT EXISTS (SELECT 1 FROM organizations LIMIT 1) OR EXISTS (SELECT 1 FROM users LIMIT 1) OR EXISTS (SELECT 1 FROM dictionaries LIMIT 1) OR EXISTS (SELECT 1 FROM schema_versions LIMIT 1) OR EXISTS (SELECT 1 FROM projects LIMIT 1) OR EXISTS (SELECT 1 FROM documents LIMIT 1)")"
    [[ "$nonempty" != "t" ]] || die "отказ: база уже содержит прикладные данные; восстановление рассчитано на пустую базу"
    pg_restore --data-only --no-owner --no-privileges --single-transaction \
      --dbname="$RESOLVED_CONNECTION" "$file"
    echo "Данные восстановлены из: $file"
    ;;
  *) die "укажите команду dump или restore (см. --help)" ;;
esac
