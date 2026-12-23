# База данных: миграции и dump

Полный перечень команд для PowerShell и Bash находится в [`command.md`](../command.md).

## Принцип работы в dev
- `docker compose -f infra/docker-compose.dev.yml up` запускает `db`, `redis`, `web` (параллельно), применяет EF Core миграции через контейнер `migrate`, затем запускает `api`.
- Начальные данные загружаются и выгружаются отдельными одноразовыми контейнерами-работягами `db-restore` и `db-dump` (профиль `tools`), которые автоматически удаляются после выполнения (`--rm`).

## Основные команды
```bash
# 1. Поднять dev-стек (только сервисы + миграции)
docker compose -f infra/docker-compose.dev.yml up -d

# 2. Загрузить дамп infra/dumps/dev.dump в пустую БД (работяга удалится сам)
docker compose -f infra/docker-compose.dev.yml run --rm db-restore

# 3. Перезалить дамп с очисткой прикладных таблиц
docker compose -f infra/docker-compose.dev.yml run --rm -e FORCE_RESTORE=1 db-restore

# 4. Сохранить текущую dev-БД в infra/dumps/dev.dump (data-only, без __EFMigrationsHistory)
docker compose -f infra/docker-compose.dev.yml run --rm db-dump
```

Также доступен автозапуск с загрузкой дампа в пустую БД одной командой:
```bash
docker compose -f infra/docker-compose.dev.yml -f infra/docker-compose.dev.auto.yml up -d
```

## Содержимое `infra/dumps/dev.dump`
- Организация `ООО «Проект»` и сервисный администратор `admin@example.ru` (пароль `admin`).
- Активная версия схемы по умолчанию `01.07` (`explanatory-note`) на основе `ExplanatoryNoteEstimate-4_01.xsd` (скомпилированный XSD-комплект, 307 полей, разделы и справочники).
- 2 проекта администратора и 3 документа на основе схемы `01.07` (включая заполненный черновик и архивный документ).
