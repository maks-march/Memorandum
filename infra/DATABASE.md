# База данных: миграции и dump

Все команды выполняются из корня репозитория. API не запускает миграции и не загружает данные при старте.

## Переменные окружения

Скопируйте шаблон и укажите настройки в `infra/.env`:

```bash
cp infra/.env.example infra/.env
chmod 600 infra/.env
```

Для Compose используются `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD`. Путь dev-dump задаётся
`DEV_DATABASE_DUMP` и трактуется относительно каталога `infra/` при запуске Compose. По умолчанию:
`./dumps/dev.dump`. Для EF Core CLI задайте строку подключения через переменную окружения:
`export ConnectionStrings__Postgres='Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=...'`.
Для PostgreSQL из Compose с хоста используйте `Host=localhost`; имя `db` доступно только из контейнера в compose-сети.

## Миграции EF Core

```bash
dotnet tool install --global dotnet-ef --version 10.0.15
dotnet ef migrations add AddFeature --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef migrations list --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef migrations script --idempotent --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef database update --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef migrations remove --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
```

```bash
# После merge в main, если миграция ещё не применена:
dotnet ef database update 20261214100000_DynamicAttachmentSectionCodes --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
```

## Создать и загрузить data-only dump

Dump создаётся настоящей утилитой `pg_dump` из уже мигрированной и подготовленной базы. 
docker run --rm `
  -e PGPASSWORD=change-me-strong `
  -v D:\progs:/backup `
  postgres:17-alpine `
  pg_dump -h host.docker.internal `
          -p 5432 `
          -U memorandum `
          -d memorandum `
          -Fc `
          -f /backup/backup.dump

```bash
# Сначала запустите PostgreSQL и примените миграции.
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml up -d db
dotnet ef database update --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure

# После подготовки желаемых demo-данных экспортируйте только данные и sequences.
./infra/database.sh dump                         # DEV_DATABASE_DUMP или infra/dumps/dev.dump
./infra/database.sh dump ./dumps/review.dump     # путь относительно infra/

# Загрузить custom dump в пустую уже мигрированную БД.
./infra/database.sh restore
./infra/database.sh restore ./dumps/review.dump
```

`database.sh dump` исключает таблицу истории EF migrations и служебную таблицу маркера автоимпорта.
`restore` не удаляет существующие данные, требует применённую схему и отказывается восстанавливать dump,
если основные прикладные таблицы уже содержат записи; вся загрузка выполняется одной транзакцией. Dump имеет
формат PostgreSQL custom (`pg_dump -Fc`), не SQL-текст.

## Автоматический dev запуск

```bash
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml up --build
```

Запускайте оба compose-файла одним вызовом: `docker-compose.dev.auto.yml` — overlay и отдельно
не содержит `db`/`redis`. Compose ждёт PostgreSQL, применяет миграции, затем восстанавливает
`$DEV_DATABASE_DUMP`. Текущая конфигурация проверяет, что таблица организаций пуста, а marker исключает повторную загрузку при
последующих стартах. Автоматический режим не сбрасывает volume и не должен использоваться против
production базы.

Если требуется очистить локальную базу и применить dump заново, остановите сервисы и удалите только
dev volumes после проверки их имён:

```bash
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml \
  -f infra/docker-compose.dev.auto.yml down
# Удаляйте том PostgreSQL только если согласны потерять его локальное содержимое.
docker volume ls
```

## Dump в репозитории

`infra/dumps/dev.dump` — custom data-only dump для автоматического dev-запуска. В текущем файле одна
публичная активная версия схемы `01.07`, её XSD и 307 полей каталога; схема БД создаётся EF Core migrations.
Чтобы обновить dump после подготовки данных, выполните `./infra/database.sh dump`.
