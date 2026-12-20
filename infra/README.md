# infra — два окружения

| Файл | Что поднимает | Куда смотреть |
|---|---|---|
| `docker-compose.dev.yml` | api (`dotnet watch`) + db (Postgres) + web (Vite dev-server) + redis | фронт `:5173`, API `:5000`, Scalar `:5000/scalar/v1`, База `:5432` |
| `docker-compose.prod.yml` | nginx (SPA + прокси) + api (Postgres) + db + redis + опц. certbot | `:80` (и `:443` с профилем `tls`) |

## DEV

API не применяет миграции и не загружает сиды при старте. Ручной порядок:

```bash
# 1. Запустить PostgreSQL, Redis и остальные сервисы
#    Для подготовки БД достаточно PostgreSQL; полный dev-стек поднимает API и web тоже.
docker compose -f infra/docker-compose.dev.yml up -d db redis

# 2. Применить миграции с хоста
./infra/migrations.sh apply

# 3. При необходимости вручную загрузить демо-данные
./infra/seed.sh

# 4. Запустить dev-стек/API после подготовки БД
docker compose -f infra/docker-compose.dev.yml up
```

Для локального запуска без Docker сначала запустите PostgreSQL и Redis, затем выполните те же
команды миграций и сидов, после чего запустите API из `backend`:

```bash
cd backend && dotnet run --project src/Memorandum.Api
```

Скрипты можно запускать из любого каталога репозитория. `./infra/migrations.sh` принимает команды
`add ИМЯ`, `list`, `script [ОТ..ДО] [--idempotent]`, `apply`, `remove`; `list` и `apply` требуют
доступную БД. `./infra/seed.sh [путь-к-файлу]` загружает сиды. Варианты передачи подключения одинаковы:
явная переменная `CONNECTION` имеет приоритет; также поддерживаются
`ConnectionStrings__Postgres`, `POSTGRES_DB`/`POSTGRES_USER`/`POSTGRES_PASSWORD`, значения PostgreSQL
из `infra/.env` и строка из `appsettings.Development.json`. Пример явной строки:

```bash
CONNECTION='Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum' ./infra/migrations.sh apply
CONNECTION='Host=localhost;Port=5432;Database=memorandum;Username=memorandum;Password=memorandum' ./infra/seed.sh
```

У Compose PostgreSQL при подключении с хоста обычно указывают `Host=localhost`; имя `db` разрешается
только внутри Docker-сети. Скрипты не публикуют порт БД. Для dev Compose порт 5432 уже доступен
хостовым инструментам и тестам; в других конфигурациях подключение должно быть доступно без
изменения публикации портов.

`infra/seed-data.json` содержит демо-пользователей, организацию, версии схем, проекты и документы.
Повторный запуск идемпотентен. `./infra/seed.sh [путь-к-файлу]` загружает его только после того,
как схема готова; при неприменённых миграциях утилита завершится с подсказкой выполнить
`./infra/migrations.sh apply`. Для другого файла можно задать `SEED_DATA_FILE` или передать путь
аргументом. `SEED_ENABLED=false` запрещает запуск скрипта; API эта настройка сиды не загружает.

## PROD — с нуля одной командой

```bash
./infra/prod-up.sh                                   # собрать, поднять, дождаться healthy
APP_HOST=memorandum.example.ru ./infra/prod-up.sh --tls     # + Let's Encrypt (нужен домен)
./infra/prod-up.sh --reset                           # снести данные и поднять заново
./infra/prod-up.sh --rebuild                         # пересобрать образы без кэша
```

Скрипт создаёт `infra/.env` с сгенерированным паролем БД (chmod 600), проверяет docker/compose
(не устанавливает), тянет образы и ждёт ответа `/api/health`.

Вручную:

```bash
cp infra/.env.example infra/.env && $EDITOR infra/.env && chmod 600 infra/.env
# локальная репетиция прода: собрать образы и поднять стек
docker build -f infra/api.Dockerfile -t memorandum-api:local .
docker build -f infra/web.Dockerfile -t memorandum-web:local .
API_IMAGE=memorandum-api WEB_IMAGE=memorandum-web IMAGE_TAG=local \
  docker compose -f infra/docker-compose.prod.yml --env-file infra/.env up -d
curl -fsS http://localhost/api/health
```

### Redis

Redis — отдельный сервис в прод-стеке: `redis:7-alpine` с `--requirepass`, `--maxmemory 128mb
--maxmemory-policy noeviction`, без персистентности. Порт наружу не публикуется, доступен только
`api` по имени `redis`. Пароль и соль кодов — `REDIS_PASSWORD` и `PASSWORD_RESET_PEPPER`
в `infra/.env` (генерируются `prod-up.sh`). Смена `PASSWORD_RESET_PEPPER` делает
недействительными все выданные коды.

```bash
docker compose -f infra/docker-compose.prod.yml --env-file infra/.env exec redis redis-cli ping
```

Без персистентности: тикеты живут 15 минут, при перезапуске Redis пользователь просто
запрашивает код заново — это дешевле, чем гонять AOF/RDB ради временных ключей.

TLS — `infra/docker-compose.tls.yml` поверх прод-стека. Нужен домен в `APP_HOST`
(или публичный IP) и A-запись на сервер.

```bash
# одной командой: приложение → certbot → ожидание сертификата → web на 443 → smoke по https
./infra/prod-up.sh --app-host example.ru --tls

# вручную
docker compose -f infra/docker-compose.prod.yml -f infra/docker-compose.tls.yml \
  --env-file infra/.env up -d db api web
docker compose -f infra/docker-compose.prod.yml -f infra/docker-compose.tls.yml \
  --env-file infra/.env up -d certbot
docker compose -f infra/docker-compose.prod.yml -f infra/docker-compose.tls.yml \
  --env-file infra/.env logs certbot
```

Состояние режима — `TLS_ENABLED` в `infra/.env`: его ставит скрипт после успешного
smoke по https, читают и скрипт, и `deploy.yml` (иначе деплой по кнопке пересоздал бы
web без оверрайда и 443 бы пропал). Откат на HTTP — `TLS_ENABLED=0` и
`./infra/prod-up.sh` без `--tls`.

Override добавляет 443, тома `certs`/`certbot_www`, сервис `certbot` и подменяет
шаблон nginx на `infra/nginx/tls/default.conf.template` — в нём сразу и ACME на 80,
и `301` на 443, и HTTPS-блок с HSTS (`snippets/hsts.conf` в каждом location).
`/healthz` — техническая ручка для healthcheck контейнера, не публичный монитор.

Certbot: домен — `-d $APP_HOST`, renew раз в 12 ч; IP — `--ip-address $APP_HOST
--preferred-profile shortlived` (сертификаты на IP живут ~6 дней), renew раз в сутки.
Обновление само nginx не перезагружает: `--deploy-hook` трогает
`/var/www/certbot/.reload`.

Отличия прода (проверяется автоматически при старте API):
- `Database:Provider` обязан быть `Postgres`, иначе приложение не стартует;
- `ConnectionStrings:Postgres` обязательна;
- `/mock/**` → 404 (и в API, и в nginx);
- Scalar/OpenAPI выключены; включаются флагом `OpenApi__Enabled=true` — удобно на демо/стенде:

```bash
docker compose -f infra/docker-compose.prod.yml exec api printenv OpenApi__Enabled
# включить: добавить в docker-compose.prod.yml в environment: OpenApi__Enabled: "true"
```

## CD (только VPS)

Dev деплоя не требует: `docker compose -f infra/docker-compose.dev.yml up`.

Первый запуск на сервере — `prod-up.sh` (он же готовит машину):

```bash
sudo ./infra/prod-up.sh --app-host 203.0.113.10
sudo ./infra/prod-up.sh --app-host example.ru --ssh-key ~/.ssh/deploy.pub --ufw
sudo ./infra/prod-up.sh --app-host 203.0.113.10 --dry-run     # только показать команды
```

Флаги: `--app-host` (обязателен), `--web-port`, `--path` (по умолчанию `/opt/memorandum`),
`--branch`, `--user`, `--ssh-key`, `--ufw`, `--skip-up`, `--force`, `--dry-run`.
Скрипт не пушит в git и не меняет отслеживаемые файлы (кроме `infra/.env`), поэтому
последующий CD с `git reset --hard` ничего не ломает.

На VPS деплой запускается кнопкой **Actions → Deploy** (`workflow_dispatch` в Environment
`production`, требует подтверждения). Workflow делает на сервере:

1. **зависимости** — проверяет `git`, `curl`, `docker`, `docker compose`; ставит только
   недостающее (тогда нужен `sudo` без пароля), включает демон, добавляет в группу `docker`;
2. `docker login ghcr.io` — если заданы `GHCR_USER` и `GHCR_TOKEN`;
3. `git reset --hard` на **тот же** sha, что уходит в тег образа;
4. `pull` → `up -d --wait` → smoke (`/`, health, `Production`, версия = sha, mock → 404);
5. успех — `infra/.deployed_tag` и `infra/.previous_tag`; провал smoke — откат на предыдущий тег
   и повторный smoke.

Порт для smoke берётся из `WEB_PORT` в `infra/.env`.

Порядок первого запуска: `prod-up.sh` (готовит сервер, клон, `infra/.env`, стек) →
`docker login ghcr.io`, если пакеты приватные → Actions → Deploy.

Секреты workflow: `DEPLOY_HOST`, `DEPLOY_USER`, `SSH_KEY` (ed25519), `GHCR_USER`, `GHCR_TOKEN`.

## Файлы

```
infra/
├─ docker-compose.dev.yml     dev: api + vite + redis
├─ docker-compose.prod.yml    prod: web + api + db + redis
├─ api.Dockerfile             publish API, non-root (собирается в CI или вручную)
├─ web.Dockerfile             build Vite → nginx + статика (собирается в CI или вручную)
├─ nginx/default.conf.template  SPA, /api → api:8080, /mock → 404
├─ docker-compose.tls.yml     TLS поверх прода: 443, сертификаты, certbot
├─ nginx/tls/default.conf.template  подменяет HTTP-шаблон в TLS-режиме (80 → 443, HSTS, /healthz)
├─ reload-certs.sh            nginx -s reload после продления сертификата (по флагу)
├─ nginx/snippets/proxy.conf  заголовки прокси
├─ nginx/snippets/hsts.conf   HSTS для HTTPS-блоков
├─ prod-up.sh                 подготовка сервера и первый запуск прода (пакеты, клон, .env, smoke)
├─ seed-data.json             демо-данные для сидов (администратор, организация, схемы, проекты)
├─ migrations.sh              ручные миграции EF Core без Docker
├─ seed.sh                    ручная загрузка сидов без Docker
├─ lib/database-connection.sh общий резолвер строки подключения скриптов
└─ .env.example               переменные окружения для dev и prod (в т.ч. образы GHCR и сиды)
```
