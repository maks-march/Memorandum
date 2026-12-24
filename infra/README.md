# Инфраструктура Memorandum

Все команды запуска, миграций, работы с дампами и проверок (PowerShell + Bash) собраны в [`commands.md`](commands.md).

## Dev (`docker-compose.dev.yml`)
- Запускает строго 4 сервиса приложения: `db`, `redis`, `api`, `web` (без вспомогательных контейнеров).
- Миграции EF Core, загрузка, перезаливка и снятие дампа `infra/dumps/dev.dump` выполняются одноразовыми контейнерами через `docker run --rm` (см. [`commands.md`](commands.md)).

```bash
docker compose -f infra/docker-compose.dev.yml up -d
```

## Содержимое `infra/dumps/dev.dump`
- Организация `ООО «Проект»` и сервисный администратор `admin@example.ru` (пароль `admin`).
- Справочники и скомпилированная активная схема `01.07` (`ExplanatoryNoteEstimate-4_01.xsd`, 307 полей).
- 2 проекта администратора и 3 документа на основе схемы `01.07`.

## Production (`docker-compose.prod.yml`)
- Запускает строго 4 сервиса: `db`, `redis`, `api`, `web` (без вспомогательных контейнеров и shell-обёрток).
- TLS завершается внешним HTTPS reverse proxy/load balancer; команды сборки и запуска — в [`commands.md`](commands.md).
