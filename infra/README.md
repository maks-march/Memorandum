# Инфраструктура Memorandum

Полный справочник команд запуска, миграций и работы с дампами (PowerShell + Bash) — в [`command.md`](../command.md).

## Dev-стек (`docker-compose.dev.yml`)
- Запускает только сервисы и миграции: `db`, `redis`, `web` (параллельно), одноразовый `migrate` (EF Core `dotnet ef database update`), затем `api`.
- Загрузка и создание PostgreSQL data-only дампа `infra/dumps/dev.dump` выполняются отдельными одноразовыми контейнерами `postgres:17-alpine` через `docker run` (см. [`command.md`](../command.md)).

```bash
docker compose -f infra/docker-compose.dev.yml up -d
```

## Содержимое `infra/dumps/dev.dump`
- Организация `ООО «Проект»` и сервисный администратор `admin@example.ru` (пароль `admin`).
- Справочники и скомпилированная активная схема `01.07` (`ExplanatoryNoteEstimate-4_01.xsd`, 307 полей).
- 2 проекта администратора и 3 документа на основе схемы `01.07`.

## Production (`docker-compose.prod.yml`)
См. [`command.md`](../command.md) и `infra/prod-up.sh`.
