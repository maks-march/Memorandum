# Инфраструктура

| Файл | Что запускает | Примечание |
|---|---|---|
| `docker-compose.dev.yml` | API, PostgreSQL, Redis и Vite | Только запускает сервисы; без миграций и изменения данных |
| `docker-compose.dev.auto.yml` | Шаги миграции и загрузки custom dump | Подключается только вместе с обычным dev compose |
| `docker-compose.prod.yml` | Nginx, API, PostgreSQL и Redis | Production-окружение |

## DEV: обычный запуск

```bash
cp infra/.env.example infra/.env
# только запуск сервисов
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml up --build
```

Обычный compose не применяет миграции и не загружает содержимое БД. Для подготовки вручную:

```bash
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml up -d db redis
dotnet ef database update --project backend/src/Memorandum.Infrastructure --startup-project backend/src/Memorandum.Infrastructure
./infra/database.sh restore   # только в пустую БД с уже применёнными миграциями
docker compose --env-file infra/.env -f infra/docker-compose.dev.yml up --build
```

## DEV: автоматическая подготовка

```bash
cp infra/.env.example infra/.env
# DEV_DATABASE_DUMP указывает на custom data-only dump, относительный к infra/
docker compose --env-file infra/.env \
  -f infra/docker-compose.dev.yml \
  -f infra/docker-compose.dev.auto.yml up --build
```

Сервис `migrate` выполняет `dotnet ef database update` до последней миграции, затем
`restore-dev-dump` загружает все данные из `infra/dumps/dev.dump` в пустую БД. Повторный запуск
пропускает уже загруженный dump; сервис отказывается применять его к БД с прикладными данными.
Включённый dump содержит только схему `01.07` с каталогом и XSD. Не используйте автоматический dev dump для production.

## PROD — первичный запуск

Текущий `prod-up.sh` требует явно указать хост и по умолчанию запускает HTTP на порту 80:

```bash
sudo ./infra/prod-up.sh --app-host memorandum.example.ru --skip-up
```

**Не публикуйте этот HTTP-стек напрямую в production:** TLS/HSTS override и автоматизация
сертификатов в текущем checkout отсутствуют (см. блокер ниже). Настройте внешний HTTPS
reverse proxy/load balancer либо сначала подготовьте и проверьте TLS-конфигурацию.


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

### TLS/HSTS — блокер текущего checkout

В этой ветке отсутствуют `infra/docker-compose.tls.yml`, `infra/nginx/tls/` и
поддержка флага `--tls` в `infra/prod-up.sh`, хотя старые инструкции ниже/в истории
могут на них ссылаться. Не выполняйте команды с этими путями и не считайте
`TLS_ENABLED=1` достаточным: текущий `docker-compose.prod.yml` сам TLS/HSTS не включает.
До появления проверенной TLS-конфигурации production должен получать HTTPS на
внешнем reverse proxy/load balancer, где принудительно включены TLS и HSTS.
Не включайте HSTS в HTTP/dev-конфигурации. Перед прямой публикацией nginx/API
необходимо добавить и проверить TLS override, сертификаты и HTTPS smoke-test.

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
├─ prod-up.sh                 подготовка сервера и первый запуск прода
├─ nginx/snippets/proxy.conf  заголовки прокси
├─ nginx/snippets/security-headers.conf заголовки безопасности текущего HTTP nginx
├─ database.sh                экспорт и восстановление PostgreSQL data-only dump
├─ docker-compose.dev.auto.yml автоматические миграции и загрузка dev dump
├─ dumps/dev.dump             custom dump для dev (добавляется отдельно)
├─ lib/database-connection.sh общий резолвер строки подключения
└─ .env.example               переменные для dev dump и production
```
