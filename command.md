# Команды проекта Memorandum

Все команды выполняются из корня репозитория.

При обычном dev-запуске (`docker-compose.dev.yml`) поднимаются `db`, `redis`, `web` (параллельно), автоматически применяются EF Core миграции (`migrate`), затем стартует `api`. Начальные данные загружаются отдельно одноразовыми контейнерами-работягами (`db-restore` / `db-dump`), которые автоматически удаляются после завершения (`--rm`).

- Фронтенд: `http://localhost:5173`
- API и Scalar: `http://localhost:5000/scalar/v1`
- Содержимое `infra/dumps/dev.dump`: администратор сервиса (`admin@example.ru` / `admin`), организация «ООО «Проект»», скомпилированная схема `01.07` (`ExplanatoryNoteEstimate-4_01.xsd`, 307 полей), 2 проекта и 3 документа на основе `01.07`.

---

## 1. Подготовка `infra/.env` (опционально для dev, обязательно для prod)

Dev-стек работает и без `infra/.env` (используются значения по умолчанию: БД `memorandum`, пользователь `memorandum`, пароль `memorandum`).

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

## 3. Контейнеры-работяги для загрузки и создания дампа (`--rm`)

Контейнеры `db-restore` и `db-dump` описаны в профиле `tools`, не запускаются при обычном `up` и удаляются автоматически после выполнения.

### Загрузить дамп `infra/dumps/dev.dump` в пустую БД

`db-restore` проверяет наличие применённых миграций (`__EFMigrationsHistory`), затем загружает данные одной транзакцией (`--data-only --disable-triggers`) прямо в `db` (не перезапуская `migrate` и не мешая работающему `api`). Если БД не пуста — завершается с защитной ошибкой.

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml run --rm db-restore
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml run --rm db-restore
```

### Перезалить дамп с очисткой текущих данных (`FORCE_RESTORE=1`)

Очищает прикладные таблицы (`TRUNCATE ... RESTART IDENTITY CASCADE`, не трогая `__EFMigrationsHistory`) и загружает дамп заново.

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml run --rm -e FORCE_RESTORE=1 db-restore
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml run --rm -e FORCE_RESTORE=1 db-restore
```

### Загрузить конкретный файл дампа из `infra/dumps/`

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml run --rm -e DUMP_FILE=review.dump db-restore
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml run --rm -e DUMP_FILE=review.dump db-restore
```

### Создать (обновить) дамп из текущей dev-БД

Снимает custom data-only дамп (`pg_dump -Fc --data-only`) без `__EFMigrationsHistory` и служебного маркера, сохраняет атомарно в `infra/dumps/dev.dump`.

**PowerShell:**
```powershell
# Сохранить в infra/dumps/dev.dump
docker compose -f infra/docker-compose.dev.yml run --rm db-dump

# Сохранить в отдельный файл infra/dumps/backup.dump
docker compose -f infra/docker-compose.dev.yml run --rm -e DUMP_FILE=backup.dump db-dump
```

**Bash:**
```bash
# Сохранить в infra/dumps/dev.dump
docker compose -f infra/docker-compose.dev.yml run --rm db-dump

# Сохранить в отдельный файл infra/dumps/backup.dump
docker compose -f infra/docker-compose.dev.yml run --rm -e DUMP_FILE=backup.dump db-dump
```

---

## 4. Полный автозапуск dev-стека одной командой (миграции + дамп в пустую БД)

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml up -d
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml up -d
```

### Полный сброс dev-БД и повторный чистый старт с дампом

Удаляет только том БД (`memorandum-dev_pgdata`), сохраняя кэши `nuget` и `node_modules` для быстрого повторного старта.

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml down --remove-orphans
docker volume rm memorandum-dev_pgdata
docker compose -f infra/docker-compose.dev.yml up -d
docker compose -f infra/docker-compose.dev.yml run --rm db-restore
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml down --remove-orphans
docker volume rm memorandum-dev_pgdata
docker compose -f infra/docker-compose.dev.yml up -d
docker compose -f infra/docker-compose.dev.yml run --rm db-restore
```

---

## 5. Миграции EF Core

### Применить миграции одноразовым контейнером

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml run --rm migrate
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml run --rm migrate
```

### Создать / посмотреть / удалить миграцию локально (требуется .NET 10 SDK)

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

## 6. Тесты и проверки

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

### Бэкенд (в контейнере, против запущенных `db` и `redis` dev-стека)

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
docker compose --env-file infra/.env.example -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

---

## 7. Production сборка и запуск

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

**Bash (серверный деплой через готовый скрипт):**
```bash
./infra/prod-up.sh
# с выпуском TLS-сертификата:
./infra/prod-up.sh --tls
```
