# Команды проекта Memorandum

Все команды выполняются из корня репозитория. Фронт: `http://localhost:5173`, API/Scalar: `http://localhost:5000/scalar/v1`.
В `infra/dumps/dev.dump`: админ `admin@example.ru` / `admin`, схема `01.07` (306 полей), 2 проекта и 3 валидных документа (непроизводственный, производственный, линейный).

## 1. Файл `.env` (опционально для dev, обязательно для prod)

Если создаёте `infra/.env` для dev, задайте `POSTGRES_PASSWORD=memorandum` (или используйте свой пароль в командах ниже).

**Bash:**
```bash
cp infra/.env.example infra/.env
```

**PowerShell:**
```powershell
Copy-Item infra\.env.example infra\.env
```

## 2. Dev-стек (`db`, `redis`, `api`, `web`)

**Bash:**
```bash
# запуск / в фоне
docker compose -f infra/docker-compose.dev.yml up
docker compose -f infra/docker-compose.dev.yml up -d

# статус и логи
docker compose -f infra/docker-compose.dev.yml ps
docker compose -f infra/docker-compose.dev.yml logs -f api web

# остановка / полный сброс БД
docker compose -f infra/docker-compose.dev.yml down
docker volume rm memorandum-dev_pgdata
```

**PowerShell:**
```powershell
# запуск / в фоне
docker compose -f infra/docker-compose.dev.yml up
docker compose -f infra/docker-compose.dev.yml up -d

# статус и логи
docker compose -f infra/docker-compose.dev.yml ps
docker compose -f infra/docker-compose.dev.yml logs -f api web

# остановка / полный сброс БД
docker compose -f infra/docker-compose.dev.yml down
docker volume rm memorandum-dev_pgdata
```

## 3. Миграции EF Core

### В контейнере (против запущенного `db`)

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -v "$PWD/backend:/src" \
  -v memorandum-dev_nuget:/root/.nuget/packages \
  -w /src \
  -e "ConnectionStrings__Postgres=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  bash -lc '[ -x /root/.nuget/packages/.ef-tools/dotnet-ef ] || dotnet tool install dotnet-ef --tool-path /root/.nuget/packages/.ef-tools --version 10.0.15; /root/.nuget/packages/.ef-tools/dotnet-ef database update --project src/Memorandum.Infrastructure --connection $ConnectionStrings__Postgres'
```

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -v "${PWD}/backend:/src" `
  -v memorandum-dev_nuget:/root/.nuget/packages `
  -w /src `
  -e "ConnectionStrings__Postgres=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" `
  mcr.microsoft.com/dotnet/sdk:10.0 `
  bash -lc '[ -x /root/.nuget/packages/.ef-tools/dotnet-ef ] || dotnet tool install dotnet-ef --tool-path /root/.nuget/packages/.ef-tools --version 10.0.15; /root/.nuget/packages/.ef-tools/dotnet-ef database update --project src/Memorandum.Infrastructure --connection $ConnectionStrings__Postgres'
```

### Локально (.NET 10 SDK)

**Bash:**
```bash
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum"
dotnet ef migrations add AddFeature --project backend/src/Memorandum.Infrastructure
dotnet ef migrations list --project backend/src/Memorandum.Infrastructure
dotnet ef database update --project backend/src/Memorandum.Infrastructure
```

**PowerShell:**
```powershell
$env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum"
dotnet ef migrations add AddFeature --project backend/src/Memorandum.Infrastructure
dotnet ef migrations list --project backend/src/Memorandum.Infrastructure
dotnet ef database update --project backend/src/Memorandum.Infrastructure
```

## 4. Дамп БД (`infra/dumps/dev.dump`)

### Загрузить дамп в пустую мигрированную БД

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps:ro" \
  postgres:17-alpine \
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction /dumps/dev.dump
```

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps:ro" `
  postgres:17-alpine `
  pg_restore -h db -U memorandum -d memorandum --data-only --disable-triggers --no-owner --no-privileges --single-transaction /dumps/dev.dump
```

### Создать (обновить) дамп из текущей dev-БД

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -e PGPASSWORD=memorandum \
  -v "$PWD/infra/dumps:/dumps" \
  postgres:17-alpine \
  pg_dump -h db -U memorandum -d memorandum -Fc --data-only --no-owner --no-acl '--exclude-table-data=public.__*' -f /dumps/dev.dump
```

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -e PGPASSWORD=memorandum `
  -v "${PWD}/infra/dumps:/dumps" `
  postgres:17-alpine `
  pg_dump -h db -U memorandum -d memorandum -Fc --data-only --no-owner --no-acl '--exclude-table-data=public.__*' -f /dumps/dev.dump
```

## 5. Тесты и проверки

### Фронтенд

**Bash:**
```bash
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

**PowerShell:**
```powershell
npm --prefix frontend run typecheck
npm --prefix frontend test
npm --prefix frontend run build
```

### Бэкенд (в контейнере, против `db` и `redis`)

**Bash:**
```bash
docker run --rm --network memorandum-dev_default \
  -v "$PWD/backend:/src" \
  -v memorandum-dev_nuget:/root/.nuget/packages \
  -w /src \
  -e REDIS=redis:6379 \
  -e "POSTGRES=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test /src/Memorandum.slnx -c Release
```

**PowerShell:**
```powershell
docker run --rm --network memorandum-dev_default `
  -v "${PWD}/backend:/src" `
  -v memorandum-dev_nuget:/root/.nuget/packages `
  -w /src `
  -e REDIS=redis:6379 `
  -e "POSTGRES=Host=db;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum" `
  mcr.microsoft.com/dotnet/sdk:10.0 `
  dotnet test /src/Memorandum.slnx -c Release
```

### Проверка compose-конфигов

**Bash:**
```bash
docker compose -f infra/docker-compose.dev.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

**PowerShell:**
```powershell
docker compose -f infra/docker-compose.dev.yml config -q
docker compose --env-file infra/.env.example -f infra/docker-compose.prod.yml config -q
```

## 6. Production

**Bash:**
```bash
docker build -f infra/api.Dockerfile -t memorandum-api:local .
docker build -f infra/web.Dockerfile -t memorandum-web:local .
API_IMAGE=memorandum-api WEB_IMAGE=memorandum-web IMAGE_TAG=local \
  docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d
```

**PowerShell:**
```powershell
docker build -f infra/api.Dockerfile -t memorandum-api:local .
docker build -f infra/web.Dockerfile -t memorandum-web:local .
$env:API_IMAGE = "memorandum-api"
$env:WEB_IMAGE = "memorandum-web"
$env:IMAGE_TAG = "local"
docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d
```
