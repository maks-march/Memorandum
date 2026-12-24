# Команды проекта Memorandum

Все команды выполняются из корня репозитория.

При запуске `infra/docker-compose.dev.yml` поднимаются только сервисы и миграции: `db`, `redis`, `web` (параллельно), одноразовый `migrate` (применяет миграции EF Core) и `api`. Загрузка и создание дампа выполняются отдельными одноразовыми контейнерами-работягами через `docker run --rm` (удаляются сразу после выполнения).

- Фронтенд: `http://localhost:5173`
- API и Scalar: `http://localhost:5000/scalar/v1`
- Содержимое `infra/dumps/dev.dump`: администратор сервиса (`admin@example.ru` / `admin`), организация «ООО «Проект»», справочники, скомпилированная схема `01.07` (`ExplanatoryNoteEstimate-4_01.xsd`, 307 полей), 2 проекта и 3 документа на основе `01.07`.

---

## 1. Подготовка `infra/.env` (опционально для dev, обязательно для prod)

Dev-стек работает и без `infra/.env` (по умолчанию: БД `memorandum`, пользователь `memorandum`, пароль `memorandum`).

**PowerShell:**
```powershell
Copy-Item infra\.env.example infra\.env
```

**Bash:**
```bash
cp infra/.env.example infra/.env
chmod 600 infra/.env
```

---

## 2. Запуск и остановка dev-стека (только запуск + миграции)

**PowerShell:**
```powershell
# Запуск (поднимает db, redis, web, применяет миграции, запускает api)
docker compose -f infra/docker-compose.dev.yml up

# Запуск в фоне
docker compose -f infra/docker-compose.dev.yml up -d

# Статус контейнеров и логи
docker compose -f infra/docker-compose.dev.yml ps -a
docker compose -f infra/docker-compose.dev.yml logs -f api web

# Остановка (данные БД сохраняются)
docker compose -f infra/docker-compose.dev.yml down
```

**Bash:**
```bash
# Запуск (поднимает db, redis, web, применяет миграции, запускает api)
docker compose -f infra/docker-compose.dev.yml up

# Запуск в фоне
docker compose -f infra/docker-compose.dev.yml up -d

# Статус контейнеров и логи
docker compose -f infra/docker-compose.dev.yml ps -a
docker compose -f infra/docker-compose.dev.yml logs -f api web

# Остановка (данные БД сохраняются)
docker compose -f infra/docker-compose.dev.yml down
```

---

## 3. Загрузка и создание дампа через контейнеры-работяги (`docker run`)

Контейнеры-работяги запускаются напрямую на базе `postgres:17-alpine` в сети `memorandum-dev_default` (при работающем `db`) и автоматически удаляются после завершения (`--rm`).

> В Git Bash на Windows перед `docker run` с путями `/dumps` выполните `export MSYS_NO_PATHCONV=1`, чтобы MSYS не переписывал Linux-пути контейнера.

### Загрузить `infra/dumps/dev.dump` в пустую мигрированную БД

Загружает данные одной транзакцией (`--data-only --disable-triggers`). Если в БД уже есть конфликтующие записи, транзакция откатывается без повреждения данных.

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps:ro" `
  postgres:17-alpine `
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps:ro" \
  postgres:17-alpine \
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

### Перезалить дамп с очисткой текущих данных (без удаления миграций)

Очищает все прикладные таблицы (`TRUNCATE ... RESTART IDENTITY CASCADE`, не трогая `__EFMigrationsHistory`), затем загружает `infra/dumps/dev.dump`.

**PowerShell:**
```powershell
@'
DO $$
DECLARE t text;
BEGIN
  SELECT string_agg(format('%I.%I', schemaname, tablename), ', ')
  INTO t
  FROM pg_tables
  WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory';
  IF t IS NOT NULL THEN
    EXECUTE 'TRUNCATE TABLE ' || t || ' RESTART IDENTITY CASCADE';
  END IF;
END $$;
'@ | docker run --rm -i --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  postgres:17-alpine `
  psql -h db -U memorandum -d memorandum -v ON_ERROR_STOP=1

docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps:ro" `
  postgres:17-alpine `
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

**Bash:**
```bash
docker run --rm -i --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  postgres:17-alpine \
  psql -h db -U memorandum -d memorandum -v ON_ERROR_STOP=1 <<'SQL'
DO $$
DECLARE t text;
BEGIN
  SELECT string_agg(format('%I.%I', schemaname, tablename), ', ')
  INTO t
  FROM pg_tables
  WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory';
  IF t IS NOT NULL THEN
    EXECUTE 'TRUNCATE TABLE ' || t || ' RESTART IDENTITY CASCADE';
  END IF;
END $$;
SQL

docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps:ro" \
  postgres:17-alpine \
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

### Создать (обновить) дамп `infra/dumps/dev.dump` из текущей dev-БД

Снимает custom data-only дамп (`pg_dump -Fc --data-only`), исключая `__EFMigrationsHistory`. Чтобы сохранить в другой файл, замените `/dumps/dev.dump` на `/dumps/backup.dump`.

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps" `
  postgres:17-alpine `
  pg_dump -h db -U memorandum -d memorandum -Fc --data-only --no-owner --no-acl '--exclude-table-data=public.__*' -f /dumps/dev.dump
```

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps" \
  postgres:17-alpine \
  pg_dump -h db -U memorandum -d memorandum -Fc --data-only --no-owner --no-acl '--exclude-table-data=public.__*' -f /dumps/dev.dump
```

### Полный сброс dev-БД и чистый старт с дампом

Удаляет только том БД (`memorandum-dev_pgdata`), сохраняя кэши `nuget` и `node_modules`.

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml down
docker volume rm memorandum-dev_pgdata
docker compose -f infra/docker-compose.dev.yml up -d
docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps:ro" `
  postgres:17-alpine `
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml down
docker volume rm memorandum-dev_pgdata
docker compose -f infra/docker-compose.dev.yml up -d
docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps:ro" \
  postgres:17-alpine \
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction --exit-on-error /dumps/dev.dump
```

---

## 4. Миграции EF Core

При запуске dev-стека миграции применяются автоматически сервисом `migrate`.

### Применить миграции повторно без перезапуска всего стека

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml up migrate
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml up migrate
```

### Создать / посмотреть / применить миграцию локально (требуется .NET 10 SDK)

**PowerShell:**
```powershell
dotnet tool install --global dotnet-ef --version 10.0.15
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum"
dotnet ef migrations add AddFeature --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef migrations list --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef database update --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
```

**Bash:**
```bash
dotnet tool install --global dotnet-ef --version 10.0.15
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum"
dotnet ef migrations add AddFeature --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef migrations list --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
dotnet ef database update --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
```

---

## 5. Тесты и проверки

### Фронтенд

**PowerShell:**
```powershell
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

**Bash:**
```bash
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

### Бэкенд (в одноразовом контейнере, против запущенных `db` и `redis` dev-стека)

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -v "${PWD}/backend:/src" `
  -v memorandum-dev_nuget:/root/.nuget/packages `
  -w /src `
  -e REDIS=redis:6379 `
  -e "POSTGRES=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" `
  mcr.microsoft.com/dotnet/sdk:10.0 `
  sh -c "dotnet restore /src/Memorandum.slnx --verbosity quiet && dotnet build /src/Memorandum.slnx --no-restore -c Release && dotnet test /src/Memorandum.slnx --no-build -c Release"
```

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -v "$PWD/backend:/src" \
  -v memorandum-dev_nuget:/root/.nuget/packages \
  -w /src \
  -e REDIS=redis:6379 \
  -e "POSTGRES=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  sh -c "dotnet restore /src/Memorandum.slnx --verbosity quiet && dotnet build /src/Memorandum.slnx --no-restore -c Release && dotnet test /src/Memorandum.slnx --no-build -c Release"
```

### Проверка Compose-конфигов

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

---

## 6. Production сборка и запуск

**PowerShell (локальная сборка и проверка прод-стека):**
```powershell
docker build -f infra/api.Dockerfile -t memorandum-api:local .
docker build -f infra/web.Dockerfile -t memorandum-web:local .
$env:API_IMAGE = "memorandum-api"
$env:WEB_IMAGE = "memorandum-web"
$env:IMAGE_TAG = "local"
docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d
```

**Bash (локальная сборка и проверка прод-стека):**
```bash
docker build -f infra/api.Dockerfile -t memorandum-api:local .
docker build -f infra/web.Dockerfile -t memorandum-web:local .
API_IMAGE=memorandum-api WEB_IMAGE=memorandum-web IMAGE_TAG=local \
  docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d
```

**Bash (серверный деплой через скрипт):**
```bash
sudo ./infra/prod-up.sh --app-host <IP или домен>
```
