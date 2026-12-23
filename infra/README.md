# Инфраструктура Memorandum

Полный справочник команд запуска, миграций и работы с дампами (PowerShell + Bash) — в [`command.md`](../command.md), подробности по БД — в [`DATABASE.md`](DATABASE.md).

## Dev-стек (`docker-compose.dev.yml`)
- `db`, `redis`, `web` стартуют параллельно (`web` кэширует `package-lock.json` в volume `node_modules`).
- `migrate` применяет миграции EF Core при запуске; `api` стартует после `migrate`.
- `db-dump` и `db-restore` (профиль `tools`) — одноразовые контейнеры для снятия и загрузки PostgreSQL custom data-only дампа `infra/dumps/dev.dump` (удаляются по `--rm`).

```bash
docker compose -f infra/docker-compose.dev.yml up -d
docker compose -f infra/docker-compose.dev.yml run --rm db-restore
docker compose -f infra/docker-compose.dev.yml run --rm db-dump
```

## Автозапуск с дампом (`docker-compose.dev.auto.yml`)
```bash
docker compose -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml up -d
```

## Production (`docker-compose.prod.yml`)
См. [`command.md`](../command.md) и `infra/prod-up.sh`.
