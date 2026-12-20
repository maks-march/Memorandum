# REST API Memorandum

**Версия API:** `1.0` — сегмент URL (`/api/v1/...`). Заголовок `X-Api-Version` игнорируется.

Документ описывает контракт сервиса формирования раздела №1 проектной документации
«Пояснительная записка»: пути, тела запросов и ответов, заголовки, коды ошибок, ограничения,
требования к данным и правам доступа.

---

## Содержание

| § | Раздел |
|---|---|
| 0 | Общие соглашения: база, cookie, CSRF, ошибки, пагинация, лимиты |
| 1 | Аутентификация, пароль, профиль |
| 2 | Организация, сотрудники, приглашения |
| 3 | Проекты и участники проекта |
| 4 | Документы |
| 5 | Проверка документа: три контура |
| 6 | Артефакт XML и выгрузка |
| 7 | Предпросмотр |
| 8 | Импорт XML |
| 9 | Вложения документа |
| 10 | Схемы: версии, загрузка XSD, каталог, администрирование |
| 11 | Справочники |
| 12 | Служебные эндпоинты |
| 13 | Коды ошибок и HTTP-статусы |
| 14 | Роли и доступ |
| 15 | Перечень маршрутов |

---

## 0. Общие соглашения

### 0.1. База и формат

- База: `/api/v1/...`. Вне версии: `/api/health`, `/openapi/v1.json`, `/scalar/v1`.
- Тела запросов и ответов — JSON UTF-8, `camelCase`. Ошибки — `application/problem+json`.
- Перечисления домена в ответах — строки: `Construction`, `NonIndustrial`, `Gip`, `OrgAdmin`.
  Исключение: `role` в ответах `POST /auth/login` и `GET /me` — число (`OrganizationRole`);
  в `GET /organizations/current/members` и `GET /admin/users` роль — строка.
- Даты — ISO-8601 с offset; значение без offset трактуется как UTC.
- Подписи для интерфейса сервер не формирует: `workType`, `objectKind`, `status`, роли и виды
  документа передаются кодами.

### 0.2. Сессия

| Тема | Правило |
|---|---|
| Аутентификация | cookie-сессия: `memo.sid` (Development), `__Host-memo.sid` (Production) |
| Флаги cookie | `HttpOnly`, `SameSite=Lax`, `Secure` в Production |
| Срок | 8 часов, без скользящего продления |
| Отзыв | `SecurityStamp` проверяется на каждом запросе: смена пароля и блокировка отзывают прежние cookie |
| Выход | `POST /auth/logout` обнуляет cookie |

### 0.3. CSRF

- Схема: cookie `XSRF-TOKEN` + заголовок `X-XSRF-TOKEN` на каждой мутации
  (POST, PUT, PATCH, DELETE).
- Токен выдаёт `GET /auth/csrf`; тот же токен приходит в ответе `POST /auth/login`
  (`xsrfToken`).
- Несоответствие или отсутствие токена → **400** `ANTIFORGERY_TOKEN_INVALID`. Сессия при этом
  остаётся действительной.

### 0.4. Ошибки

```json
{ "type": null, "title": "Конфликт состояния", "status": 409,
  "detail": "Документ с таким заголовком в проекте уже есть.",
  "instance": "/api/v1/projects/3/documents", "code": "DOCUMENT_TITLE_DUPLICATE",
  "traceId": "0HN7…", "details": { "attemptsLeft": 2 } }
```

- `code` — стабильный идентификатор для клиента; HTTP-статус определяется по `code`.
- `details` присутствует, когда ошибка несёт дополнительный контекст.
- Ошибки валидации — **400**, тело `HttpValidationProblemDetails`:
  `errors: { "Email": ["…"] }` (ключ — имя поля DTO в PascalCase) и `traceId`.
- Полный перечень кодов — §13.

### 0.5. Пагинация и сортировка

- Страница: `{ "items": [ … ], "total": 120, "page": 1, "pageSize": 20 }`.
- `page` — с 1; `pageSize` — от 1 до **100**, по умолчанию 20. Нарушение → **400**.
- Сортировка документов: `-updatedAt` (по умолчанию), `updatedAt`, `title`, `-title`, `status`.
- Сортировка админского перечня документов: `title`, `-title`, `updatedAt`, `-updatedAt`.
- Пустое значение фильтра означает «все»; неизвестное значение → **400**.

### 0.6. Лимиты

| Что | Значение | Ответ при превышении |
|---|---|---|
| Аутентификация: `register`, `accept-invite`, `login`, `change-password`, `forgot-password`, `reset-password` | 10 запросов / 60 с на IP | **429** + `Retry-After` |
| Остальной API | 300 запросов / 60 с на IP (0 — без лимита) | **429** |
| Файл схемы XSD | 16 МБ | **413** `FILE_TOO_LARGE` |
| Файл импорта XML | 10 МБ | **413** `FILE_TOO_LARGE` |
| Вложение | 20 МБ; не более 10 вложений на документ | **413** / **409** `ATTACHMENT_LIMIT` |
| Проверка по XSD | 10 с на документ | замечание `xsd_timeout` |
| Каталог схемы | 2000 полей, глубина 64, путь в XML 500 символов, `fieldId` 100 символов | лишнее не попадает в каталог |

Счётчики лимитов хранятся в памяти процесса: на нескольких репликах лимит действует на каждую
отдельно.

### 0.7. Подготовка базы данных

API не применяет EF Core migrations и не загружает seed-данные при запуске ни в Development,
ни в Production. Подготовка выполняется вручную из корня репозитория:

```bash
./infra/migrations.sh apply
./infra/seed.sh # при необходимости
```

Сначала PostgreSQL должен быть запущен. Сиды требуют готовую схему и завершаются ошибкой с
подсказкой применить миграции, если схема отсутствует или есть неприменённые миграции.
Для одного и того же подключения обоим скриптам можно передать `CONNECTION`; она имеет приоритет
над `ConnectionStrings__Postgres` и поддерживаемыми конфигурационными файлами. Для Compose
PostgreSQL, к которому обращаются с хоста, обычно используется `Host=localhost`; имя `db` доступно
только контейнерам внутри Compose-сети.

---

## 1. Аутентификация, пароль, профиль

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/auth/csrf` | анонимно | выдать токен антифоржери |
| POST | `/auth/register` | анонимно + CSRF + лимит | регистрация с организацией |
| POST | `/auth/accept-invite` | анонимно + CSRF + лимит | регистрация по коду приглашения |
| POST | `/auth/invite-code` | OrgAdmin + CSRF | выдать код приглашения |
| POST | `/auth/login` | анонимно + CSRF + лимит | вход, ставит cookie |
| POST | `/auth/logout` | любая роль + CSRF | выход |
| POST | `/auth/forgot-password` | анонимно + лимит | запрос кода смены пароля |
| POST | `/auth/change-password` | анонимно + лимит | запрос кода смены пароля |
| POST | `/auth/reset-password` | анонимно + CSRF + лимит | подтверждение кода новым паролем |
| POST | `/auth/change-password/{userId}?code=` | анонимно + CSRF + лимит | подтверждение кода новым паролем |
| GET | `/me` | любая роль | профиль |
| PATCH | `/me` | любая роль + CSRF | ФИО и телефон |

### 1.1. `GET /auth/csrf`

```json
{ "xsrfToken": "CfDJ8…" }
```

Тем же ответом ставится cookie `XSRF-TOKEN`. Ручка анонимная: токен нужен до первого POST.

### 1.2. `POST /auth/register`

```json
{ "email": "user@example.ru", "password": "Секрет-12345", "fullName": "Иванов Иван",
  "orgName": "ООО «Проект»" }
```

- **201** + `MeHttpResponse`, `Location: /api/v1/me`. Вход не выполняется — cookie ставит `login`.
- `orgName` необязателен: с ним пользователь создаёт организацию и становится её `OrgAdmin`.
- Ошибки: 400 (`errors` по полям), **409** `EMAIL_DUPLICATE`, **429**.

### 1.3. `POST /auth/accept-invite`

```json
{ "code": "A1B2C3D4", "email": "user@example.ru", "password": "…", "fullName": "Петров Пётр" }
```

Организацию и роль задаёт код. Код одноразовый, 8 символов из алфавита
`ABCDEFGHJKMNPQRSTUVWXYZ23456789`, живёт сутки, в хранилище лежит только хеш.

- **201** + профиль, `Location: /api/v1/me`.
- Ошибки: 400, **409** `EMAIL_DUPLICATE`, **422** `INVITE_CODE_INVALID` / `INVITE_CODE_EXPIRED` /
  `INVITE_CODE_MISSING`, **429**.

### 1.4. `POST /auth/invite-code`

Тело `{ "role": 2 }` — роль числом домена (`Editor` = 2, `Viewer` = 3); роль администратора
по коду не выдаётся → **400**.

```json
{ "organizationId": 5, "organizationName": "ООО «Проект»", "code": "A1B2C3D4",
  "role": "Editor", "expiresAt": "2026-10-25T09:00:00+00:00" }
```

- **200**; код показывается один раз, новый код отменяет прежний.
- Ошибки: 400, **403**, **503** `STORAGE_UNAVAILABLE` — хранилище кодов недоступно.

### 1.5. `POST /auth/login`

Тело `{ "email": "user@example.ru", "password": "…" }`. Ответ **200**:

```json
{ "user": { "id": 7, "email": "user@example.ru", "fullName": "Иванов Иван", "phone": null,
            "position": "ГИП", "organizationId": 5, "organizationName": "ООО «Проект»",
            "role": 1, "isServiceAdmin": false },
  "xsrfToken": "CfDJ8…" }
```

Ошибки: **401** `INVALID_CREDENTIALS` / `USER_INACTIVE` (ответ не уточняет, что именно неверно),
**429**.

### 1.6. `POST /auth/logout`

**204**; cookie обнуляется, выданный ранее токен антифоржери становится недействительным.

### 1.7. Смена пароля

Механика одна: письмо с кодом из 6 цифр, подтверждение — код плюс новый пароль. Доступна по
двум парам путей с одинаковым поведением.

**Шаг 1 — запрос кода.**

| Метод | Путь | Тело |
|---|---|---|
| POST | `/auth/forgot-password` | `{ "email": "user@example.ru" }` |
| POST | `/auth/change-password` | `{ "email": "user@example.ru" }` |

- **204** всегда, независимо от того, зарегистрирован адрес или нет.
- 400 — некорректный email.
- **429** `RESET_TOO_MANY_REQUESTS` — код уже отправлен недавно (кулдаун 60 с).
- Письмо содержит код, идентификатор пользователя и срок действия кода.
  Вне Production при незаданном SMTP письмо печатается в лог.

**Шаг 2 — подтверждение кода.**

| Метод | Путь | Тело |
|---|---|---|
| POST | `/auth/reset-password` | `{ "userId": 7, "code": "123456", "newPassword": "…" }` |
| POST | `/auth/change-password/{userId}?code=123456` | `{ "newPassword": "…" }` |

- **204**: пароль изменён, ранее выданные сессии отозваны.
- **400** с кодом и подсказкой: `RESET_CODE_INVALID` (в `details.attemptsLeft` — сколько попыток
  осталось), `RESET_CODE_EXPIRED`, `RESET_ATTEMPTS_EXHAUSTED`, `RESET_TICKET_NOT_FOUND`,
  плюс ошибки валидатора пароля.
- Параметры кода: 3 попытки, срок 15 минут, повторный запрос не чаще 60 с.

### 1.8. `GET /me`, `PATCH /me`

```json
{ "id": 7, "email": "user@example.ru", "fullName": "Иванов Иван", "phone": "+7 900 000-00-00",
  "position": "ГИП", "organizationId": 5, "organizationName": "ООО «Проект»",
  "role": 1, "isServiceAdmin": false }
```

`PATCH /me` принимает только `{ "fullName": "…", "phone": "…" }`. Email не меняется (по нему
выполняется вход), должность меняется в организации — она принадлежит участию, а не пользователю.
Ответ — профиль после изменений; 400 при некорректных полях.

---

## 2. Организация, сотрудники, приглашения

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/organizations/current` | любая роль | реквизиты своей организации |
| PATCH | `/organizations/current` | OrgAdmin + CSRF | правка реквизитов |
| GET | `/organizations/current/members` | любая роль | сотрудники организации |
| PATCH | `/organizations/current/members/{userId}` | OrgAdmin + CSRF | роль и должность сотрудника |
| DELETE | `/organizations/current/members/{userId}` | OrgAdmin + CSRF | исключить сотрудника |
| GET | `/invitations` | OrgAdmin | приглашения организации |
| POST | `/invitations` | OrgAdmin + CSRF | приглашение по email |
| DELETE | `/invitations/{id}` | OrgAdmin + CSRF | отозвать приглашение |
| POST | `/invitations/{token}/accept` | анонимно + CSRF | принять приглашение по ссылке |

### 2.1. Реквизиты организации

```json
{ "id": 3, "name": "ООО «Проект»", "inn": "6671000000", "kpp": "667101001",
  "ogrn": "1026600000000", "address": "г. Екатеринбург, ул. Ленина, 15", "isForeign": false,
  "nrsNopriz": null, "selfRegulatoryOrganization": null, "isActive": true }
```

`PATCH /organizations/current` — частичная правка тех же полей, кроме `id` и `isActive`; пустая
строка очищает необязательное значение. Ответ — реквизиты после изменений.

### 2.2. Сотрудники

```json
[ { "userId": 7, "fullName": "Иванов Иван", "email": "ivanov@example.ru",
    "role": "OrgAdmin", "position": "ГИП", "isActive": true } ]
```

- `PATCH /organizations/current/members/{userId}` — `{ "role": "Editor", "position": "…" }`,
  правка частичная. Ответ — сотрудник.
- `DELETE` — **204**. Последнего администратора организации исключить нельзя:
  **409** `LAST_ORG_ADMIN_REQUIRED`.
- `role` — строка: `OrgAdmin`, `Editor`, `Viewer`.

### 2.3. Приглашения по email

| Метод | Тело | Ответ |
|---|---|---|
| `GET /invitations` | — | `[ { "id": 1, "email": "ivanov@example.ru", "role": "Editor", "status": "Pending", "expiresAt": "2026-11-01T09:00:00Z" } ]` |
| `POST /invitations` | `{ "email": "ivanov@example.ru", "role": "Editor" }` | **201** + приглашение; на адрес уходит письмо со ссылкой на принятие |
| `DELETE /invitations/{id}` | — | **204**; повтор — **404** |
| `POST /invitations/{token}/accept` | `{ "password": "…", "fullName": "Иванов Иван" }` | **201** + `MeHttpResponse` |

Правила:

- одно активное приглашение на адрес; повторная выдача тому же адресу —
  **409** `INVITATION_ALREADY_HANDLED`;
- срок жизни приглашения 7 суток, по истечении — **422** `INVITATION_EXPIRED`;
- роль администратора организации по приглашению не выдаётся → **400**;
- токен в базе не хранится, хранится только его хеш;
- принятие приглашения не выполняет вход: cookie выдаёт `POST /auth/login`.

---

## 3. Проекты и участники проекта

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/projects?q=&archived=&responsibleId=&workType=&page=&pageSize=` | любая роль | страница проектов организации |
| GET | `/projects/{id}` | любая роль | карточка проекта и счётчики документов |
| GET | `/projects/{id}/documents/count` | любая роль | только счётчики по статусам |
| POST | `/projects` | OrgAdmin, Editor + CSRF | создать проект |
| PATCH | `/projects/{id}` | OrgAdmin, Editor + CSRF | правка карточки |
| POST | `/projects/{id}/archive` | OrgAdmin, Editor + CSRF | в архив |
| POST | `/projects/{id}/unarchive` | OrgAdmin, Editor + CSRF | из архива |
| DELETE | `/projects/{id}` | OrgAdmin + CSRF | удалить пустой проект |
| GET | `/projects/{id}/members` | любая роль | участники проекта |
| POST | `/projects/{id}/members/{userId}` | OrgAdmin, Editor + CSRF | добавить участника |
| DELETE | `/projects/{id}/members/{userId}` | OrgAdmin, Editor + CSRF | убрать участника |

### 3.1. Строка списка

```json
{ "id": 3, "name": "ЖК «Северный»", "objectName": "Многоквартирный жилой дом",
  "workType": "Construction", "objectKind": "NonIndustrial",
  "addressText": "г. Екатеринбург, ул. Ленина, 15", "regionCode": "66",
  "oktmoCode": "65701000", "oktmoName": "город Екатеринбург", "code": "1234-ПЗ",
  "responsible": { "id": 7, "fullName": "Иванов Иван" },
  "isArchived": false, "documentsCount": 4, "createdAt": "2026-10-01T09:00:00Z" }
```

| Поле | Значения |
|---|---|
| `workType` | `Construction`, `Reconstruction`, `MajorRepair`, `Demolition` |
| `objectKind` | `Linear`, `Industrial`, `NonIndustrial` |
| `regionCode` | две цифры |
| `oktmoCode` | 8 или 11 цифр |

Фильтры списка: `q` — подстрока по наименованию, `archived` — признак архива,
`responsibleId` — ответственный, `workType` — код вида работ. Неизвестный `workType` → **400**.

### 3.2. Карточка

```json
{ "project": { "…": "строка списка" },
  "documents": { "total": 4, "draft": 2, "verified": 1, "hasErrors": 1, "archived": 0 } }
```

`GET /projects/{id}/documents/count` возвращает только объект `documents`.

### 3.3. Создание и правка

`POST /projects` → **201** + карточка, `Location: /api/v1/projects/{id}`.
Обязательные поля: `name`, `objectName`, `workType`, `objectKind`. Необязательные: `addressText`,
`code`, `regionCode`, `oktmoCode`, `oktmoName`, `responsibleUserId`.

`PATCH /projects/{id}` — частичная правка тех же полей; пустая строка очищает необязательное.
Ответ — карточка.

Правила:

- `DELETE /projects/{id}` при наличии документов → **409** `PROJECT_HAS_DOCUMENTS`;
- архивный проект не правится, не принимает документы и участников → **409** `PROJECT_ARCHIVED`;
- `responsibleUserId` должен быть сотрудником организации → **400**;
- чужой проект неотличим от несуществующего → **404**.

### 3.4. Участники проекта

`GET /projects/{id}/members` →

```json
[ { "userId": 7, "fullName": "Иванов Иван", "role": "Editor" } ]
```

`POST /projects/{id}/members/{userId}` добавляет сотрудника организации; повторное добавление —
**409** `MEMBER_ALREADY_EXISTS`. `DELETE` убирает участника; ответ обеих ручек — список
участников после изменения. Ответственного можно назначить только из участников проекта.

---

## 4. Документы

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/documents?q=&projectId=&status=&schemaCode=&authorId=&archived=&sort=&page=&pageSize=` | любая роль | все документы организации |
| GET | `/projects/{projectId}/documents?…` | любая роль | документы проекта |
| POST | `/projects/{projectId}/documents` | OrgAdmin, Editor + CSRF | создать документ |
| GET | `/documents/{id}` | любая роль | карточка документа |
| PATCH | `/documents/{id}` | OrgAdmin, Editor + CSRF | заголовок и ответственный |
| DELETE | `/documents/{id}` | OrgAdmin, Editor + CSRF | мягкое удаление |
| POST | `/documents/{id}/restore` | OrgAdmin, Editor + CSRF | восстановить удалённый |
| GET | `/documents/{id}/sections` | любая роль | разделы с содержимым |
| PUT | `/documents/{id}/sections/{section}` | OrgAdmin, Editor + CSRF | автосохранение раздела |
| GET | `/documents/{id}/completion` | любая роль | прогресс заполнения |
| PATCH | `/documents/{id}/object` | OrgAdmin, Editor + CSRF | сведения об объекте |
| GET | `/documents/{id}/participants` | любая роль | участники документа |
| POST | `/documents/{id}/participants` | OrgAdmin, Editor + CSRF | добавить участника |
| PATCH | `/documents/{id}/participants/{kind}` | OrgAdmin, Editor + CSRF | правка участника |
| DELETE | `/documents/{id}/participants/{kind}` | OrgAdmin, Editor + CSRF | удалить участника |
| GET | `/documents/{id}/versions` | любая роль | версии, свежие первыми |
| POST | `/documents/{id}/versions` | OrgAdmin, Editor + CSRF | ручной снимок |
| GET | `/documents/{id}/versions/{number}` | любая роль | снимок целиком |
| POST | `/documents/{id}/versions/{number}/restore` | OrgAdmin, Editor + CSRF | восстановить версию |
| GET | `/documents/{id}/versions/diff?from=&to=` | любая роль | различия между версиями |
| POST | `/documents/{id}/archive` | OrgAdmin, Editor + CSRF | в архив |
| POST | `/documents/{id}/unarchive` | OrgAdmin, Editor + CSRF | из архива |

### 4.1. Документ в списке

```json
{ "id": 42, "projectId": 3, "projectName": "ЖК «Северный»", "title": "Пояснительная записка",
  "organizationName": "ООО «Проект»", "author": "Иванов Иван", "status": "has_errors",
  "schemaCode": "01.07", "updatedAt": "2026-10-20T12:30:00Z",
  "kind": "explanatory-note", "kindTitle": "Пояснительная записка" }
```

- `status`: `draft`, `verified`, `has_errors`, `archived`.
- `author` — автор последней правки, может быть `null`.
- `kind` — код вида документа, `kindTitle` — название вида, заданное при загрузке схемы.
- Фильтры: `q` — подстрока по заголовку; `projectId`; `status` (принимается и `hasErrors`);
  `schemaCode`; `authorId`; `archived`. Сортировка — §0.5.

### 4.2. Создание документа

`POST /projects/{projectId}/documents`, тело
`{ "title": "Пояснительная записка", "schemaCode": "01.07", "kind": "explanatory-note" }`:

- **201** + строка списка, `Location: /api/v1/documents/{id}`;
- статус `draft`, содержимое `{}`; версия схемы фиксируется при создании и далее не меняется —
  смена схемы означает новый документ;
- `kind` необязателен: пустое значение означает вид `explanatory-note`;
- ошибки: 400 (`errors`), 403, 404, **409** `DOCUMENT_TITLE_DUPLICATE`,
  **422** `SCHEMA_NOT_FOUND` / `SCHEMA_VERSION_INACTIVE`.

### 4.3. Карточка документа

```json
{
  "document": { "…": "строка списка §4.1" },
  "object": { "objectName": "Многоквартирный жилой дом", "workType": "Construction",
              "objectKind": "NonIndustrial", "addressText": "г. Екатеринбург, ул. Ленина, 15",
              "regionCode": "66", "oktmoCode": "65701000", "oktmoName": "город Екатеринбург" },
  "responsible": { "id": 7, "fullName": "Иванов Иван" },
  "sections": [ { "code": "explanatorynote", "title": "Пояснительная записка", "filled": true,
                  "dataJson": "{\"ExplanatoryNoteNumber\":\"01-2026\"}" } ],
  "completion": { "percent": 42,
                  "sections": [ { "code": "explanatorynote", "filled": 19, "total": 45,
                                  "required": 30 } ],
                  "filledFields": 19, "totalFields": 45 },
  "participants": [ { "kind": "Customer", "partyType": "Organization",
                      "fullName": "ООО «Застройщик»", "position": null, "snils": null,
                      "nrsNopriz": null, "order": 1 } ],
  "canDownloadXml": false
}
```

- `sections` — все разделы версии схемы, включая пустые (`filled: false`, `dataJson: null`).
  Коды разделов задаёт схема — это строки, а не фиксированный перечень; у версии без
  объявленных разделов используются десять разделов пояснительной записки: `object`,
  `participants`, `specialists`, `basis`, `tep`, `composition`, `normatives`, `surveys`,
  `climate`, `extra`.
- `completion.percent` считается по обязательным полям.
- `participants[].kind`: `Customer`, `Designer`, `Gip`, `Gap`, `Nrs`, `Surveyor`, `Contractor`;
  `partyType`: `Organization`, `Entrepreneur`, `Individual`, `Foreign`.
- `canDownloadXml` — документ проверен и проверка описывает текущую версию содержимого.
- `responsible` — `null`, если ответственный не назначен.

### 4.4. Правка метаданных и объекта

- `PATCH /documents/{id}` — `{ "title": "…", "responsibleUserId": 7 }`, правка частичная.
  Заголовок уникален внутри проекта → **409** `DOCUMENT_TITLE_DUPLICATE`; ответственный обязан
  быть участником проекта → **400** `PROJECT_MEMBER_REQUIRED`. Ответ — карточка.
- `PATCH /documents/{id}/object` — `{ objectName, workType, objectKind, addressText, regionCode,
  oktmoCode, oktmoName }`, правка частичная. Ответ — карточка.
- Обе ручки на архивном документе → **409** `DOCUMENT_ARCHIVED`.

### 4.5. Разделы и автосохранение

`GET /documents/{id}/sections` →

```json
[ { "code": "explanatorynote", "title": "Пояснительная записка", "filled": true,
    "dataJson": "{\"ExplanatoryNoteNumber\":\"01-2026\"}" } ]
```

`PUT /documents/{id}/sections/{section}`:

```
PUT /api/v1/documents/42/sections/explanatorynote
{ "dataJson": "{\"ExplanatoryNoteNumber\":\"01-2026\"}" }
```

- Меняется только указанный раздел; `null` или пустая строка очищает раздел.
- Ответ — **200** + раздел после сохранения `{ code, title, filled, dataJson }`.
- Правка возвращает документ в `draft`, если он был `verified` или `has_errors`.
- `{section}` — код раздела из версии схемы, сравнение без учёта регистра.
  Неизвестный код → **400** `SECTION_NOT_FOUND` со списком допустимых.
- Некорректный JSON в `dataJson` → **400** `INVALID_FORMAT`.
- Ошибки: 400, 403, 404, **409** `DOCUMENT_ARCHIVED`.
- `If-Match` не требуется: конфликты по версии содержимого не отслеживаются.

`dataJson` — объект, ключи которого соответствуют полям раздела: `fieldId` без префикса раздела
либо полный `fieldId` каталога. Пути и типы полей приходят в манифесте формы (§10.2).

### 4.6. Прогресс заполнения

`GET /documents/{id}/completion` →

```json
{ "percent": 42,
  "sections": [ { "code": "explanatorynote", "filled": 19, "total": 45, "required": 30 } ],
  "filledFields": 19, "totalFields": 45 }
```

Если каталог полей версии пуст, единицей прогресса становится раздел: `total` = число разделов,
`filled` — сколько разделов заполнено.

### 4.7. Участники документа

`POST /documents/{id}/participants`:

```json
{ "kind": "Gip", "partyType": "Individual", "fullName": "Иванов Иван",
  "position": "Главный инженер проекта", "snils": "123-456-789 01",
  "nrsNopriz": "П-123456", "order": 1 }
```

- **201** + список участников после изменения, `Location: …/participants`.
- ГИП в документе один: повтор → **409** `PARTICIPANT_DUPLICATE_GIP`.
- СНИЛС — 11 цифр → иначе **400** `PARTICIPANT_NRS_FORMAT`; тип стороны обязателен →
  **400** `PARTICIPANT_PARTY_REQUIRED`.
- `PATCH /documents/{id}/participants/{kind}` — `{ fullName, position, snils, nrsNopriz, order }`;
  роль и тип стороны не меняются.
- `DELETE /documents/{id}/participants/{kind}` — **200** + список.

### 4.8. Версии документа

| Метод | Ответ |
|---|---|
| `GET /documents/{id}/versions` | `[ { "number": 3, "createdAt": "…", "createdBy": "Иванов Иван", "comment": "Правка ТЭП", "isAuto": false, "status": "draft" } ]`, свежие первыми |
| `POST /documents/{id}/versions` | **201** + версия, `Location: /api/v1/documents/{id}/versions/{n}`; тело `{ "comment": "…" }` необязательно |
| `GET /documents/{id}/versions/{number}` | версия + `dataJson` — снимок содержимого для чтения |
| `POST /documents/{id}/versions/{number}/restore` | **200** + карточка документа; перед восстановлением снимается снимок текущего содержимого |
| `GET /documents/{id}/versions/diff?from=2&to=5` | `[ { "fieldId": "…", "state": "added", "from": null, "to": "…" } ]` |

`state` в диффе: `added`, `removed`, `changed`. Порядок — по `fieldId`. Несуществующая версия → **404**.

### 4.9. Архив, удаление, восстановление

| Метод | Ответ | Правило |
|---|---|---|
| `POST /documents/{id}/archive` | **204** | статус `archived`, прежний статус запоминается; архивный документ не правится, не проверяется и не выгружается → **409** `DOCUMENT_ARCHIVED` |
| `POST /documents/{id}/unarchive` | **204** | возвращает прежний статус |
| `DELETE /documents/{id}` | **204** | документ исчезает из списков; версии, проверки и артефакты XML сохраняются; повторный вызов — тоже **204** |
| `POST /documents/{id}/restore` | **204** | документ возвращается в списки |

---

## 5. Проверка документа: три контура

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| POST | `/documents/{id}/validate` | OrgAdmin, Editor + CSRF | полная проверка: `fields` → `rules` → `xsd` |
| POST | `/documents/{id}/sections/{section}/validate` | OrgAdmin, Editor + CSRF | только `fields` + `rules` |
| GET | `/documents/{id}/checks` | любая роль | история проверок, свежие первыми |

### 5.1. Запрос

Тело необязательно; без тела проверяются все три контура.

```json
{ "contours": ["fields", "rules", "xsd"], "section": null, "force": false }
```

| Поле | Правило |
|---|---|
| `contours` | подмножество `fields`, `rules`, `xsd`; неизвестное значение → **400** |
| `section` | код раздела — эквивалент проверки одного раздела |
| `force` | пересчитать, не переиспользуя сохранённый результат |

Контуры идут в порядке `fields` → `rules` → `xsd`. Если полевые ошибки уже есть, контур `xsd`
не запускается. В режиме одного раздела контур `xsd` не запускается никогда.

### 5.2. Ответ — всегда **200**

Результат проверки с ошибками — нормальный ответ, а не 422.

```json
{ "id": 91, "ok": false, "schemaCode": "01.07", "checkedAt": "2026-10-24T09:15:00Z",
  "checkedBy": "Иванов Иван",
  "errors": [
    { "fieldId": "ExplanatoryNote/ExplanatoryNoteNumber", "section": "explanatorynote",
      "code": "required_missing", "severity": "Error",
      "message": "Не заполнено обязательное поле",
      "xmlPath": "/ExplanatoryNote/ExplanatoryNoteNumber", "contour": "fields" },
    { "fieldId": "", "section": "explanatorynote", "code": "xsd_incomplete", "severity": "Error",
      "message": "Элемент обязателен по схеме", "xmlPath": "/ExplanatoryNote/Signers",
      "contour": "xsd" }
  ],
  "counts": { "errors": 2, "warnings": 0 },
  "contours": ["fields", "rules", "xsd"],
  "dataVersion": 17 }
```

Правила:

- `ok: true` переводит документ в `verified` и запоминает версию содержимого, которая проверена;
  `ok: false` — в `has_errors`.
- Проверка одного раздела снимает прежнюю отметку успеха: полный документ она не подтверждает.
- `errors[].section` — код раздела из схемы, `xmlPath` — путь в собранном XML, `contour` —
  контур, в котором найдено замечание.
- `severity`: `Error`, `Warning` (предупреждения не влияют на `ok`).
- История проверок append-only: правка содержимого не удаляет прежние результаты.

Коды замечаний:

| Контур | Коды |
|---|---|
| `fields` | `required_missing`, `format_invalid`, `kind_invalid`, `value_out_of_range`, `max_length` |
| `rules` | `conditional_required`, `cross_field`, `dictionary_value`, `mutually_exclusive`, `sum_mismatch`, `attached_file_missing` |
| `xsd` | `xsd_incomplete`, `xsd_unexpected`, `xsd_pattern`, `xsd_enum`, `xsd_order`, `xsd_type`, `xsd_timeout`, `xsd_unavailable` |

### 5.3. История

`GET /documents/{id}/checks` — массив элементов того же вида, что ответ `POST …/validate`,
от новых к старым.

---

## 6. Артефакт XML и выгрузка

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| POST | `/documents/{id}/xml` | OrgAdmin, Editor + CSRF | **201** новая выгрузка / **200** повтор |
| GET | `/documents/{id}/xml` | любая роль | `text/xml` — просмотр без сохранения |
| GET | `/documents/{id}/xml/download` | любая роль | файл последней выгрузки |
| GET | `/documents/{id}/xml/{sha256}` | любая роль | файл конкретной выгрузки |

### 6.1. Сохранение артефакта

`POST /documents/{id}/xml` — без тела. Файл не собирается заново: артефакт — это тот XML,
который прошёл проверку по XSD в последней успешной проверке.

```json
{ "id": 11, "checkId": 91, "fileName": "ПЗ-01.07-42-9f2c1d3b.xml",
  "sha256": "9f2c1d3b4a5e…e7f8", "sizeBytes": 48213,
  "generatedAt": "2026-10-24T09:16:00Z", "schemaCode": "01.07",
  "serializerVersion": 2, "dataVersion": 17,
  "location": "/api/v1/documents/42/xml/9f2c1d3b4a5e…e7f8" }
```

- **201** — новая выгрузка, `Location` на `/documents/{id}/xml/{sha256}`.
- **200** — такое содержимое уже сохранялось: возвращается прежний артефакт.
- **409** `DOCUMENT_NOT_VERIFIED` — документ не проверен или проверка устарела.
- Содержимое XML в ответе не отдаётся, только описание выгрузки.
- Имя файла: `ПЗ-{схема}-{id документа}-{первые 8 символов sha256}.xml`.

### 6.2. Просмотр и скачивание

| Путь | Что отдаёт |
|---|---|
| `GET /documents/{id}/xml` | XML с `text/xml`, без `Content-Disposition`: файл не скачивается и в историю выгрузок не попадает |
| `GET /documents/{id}/xml/download` | файл последней выгрузки, `application/xml` |
| `GET /documents/{id}/xml/{sha256}` | файл с указанным хешем; неизвестный хеш → **404** |

Правила:

- `GET /documents/{id}/xml`: если проверка актуальна, отдаётся XML проверки; иначе документ
  собирается по каталогу полей, а при неудаче — **422** `XML_GENERATION_FAILED`.
- `GET /documents/{id}/xml/download` без успешной проверки текущего содержимого — **409**
  `DOCUMENT_NOT_VERIFIED`.
- Заголовки скачивания: `ETag: "<sha256>"`, `X-Schema-Version`, `X-Serializer-Version`,
  `Cache-Control: private, max-age=0`.

### 6.3. Формат XML

- Декларация `<?xml version="1.0" encoding="utf-8"?>` без BOM; отступ — два пробела;
  перевод строки `\n`; числа и даты в инвариантной культуре.
- Корневой элемент — корень схемы версии (для редакции 01.07 — `ExplanatoryNote`),
  атрибутов в корне нет.
- Порядок дочерних элементов — по `xs:sequence` схемы.
- Значение каждого поля берётся по его пути в XML (`xmlPath`) из каталога версии; поля с
  пустым значением в XML не попадают.
- Повторяющиеся элементы схемы выгружаются несколькими одноимёнными элементами в порядке строк.
- Тот же `dataJson` при той же версии сериализатора даёт тот же `sha256`.

---

## 7. Предпросмотр

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| GET | `/documents/{id}/preview` | любая роль | JSON-модель предпросмотра |
| GET | `/documents/{id}/preview.html` | любая роль | `text/html; charset=utf-8` |
| POST | `/documents/{id}/preview.pdf` | любая роль | `application/pdf` |

### 7.1. JSON-модель

```json
{ "header": { "title": "Пояснительная записка", "schemaCode": "01.07",
              "schemaTitle": "Редакция 01.07", "status": "draft",
              "projectName": "ЖК «Северный»", "organizationName": "ООО «Проект»",
              "objectName": "Многоквартирный жилой дом",
              "addressText": "г. Екатеринбург, ул. Ленина, 15", "oktmoCode": "65701000",
              "workType": "Construction", "objectKind": "NonIndustrial" },
  "participants": [ { "…": "как в §4.7" } ],
  "sections": [ { "code": "explanatorynote", "title": "Пояснительная записка",
                  "fields": [ { "fieldId": "…", "label": "…", "value": "…" } ] } ] }
```

Предпросмотр строится по каталогу полей и содержимому документа; наличие проверки не требуется.
Незаполненные поля выводятся с пустым значением. Подписи берутся из каталога схемы.

### 7.2. HTML и PDF

- `GET /documents/{id}/preview.html`: если у версии схемы есть таблица преобразования XSL,
  а у последней проверки — XML, HTML строится трансформацией без обращения к сети; иначе
  используется шаблон по модели §7.1.
- `POST /documents/{id}/preview.pdf` — печатная форма по тому же HTML, имя файла
  `ПЗ-{схема}-{id}.pdf`. Повторный запрос в течение 30 с отдаёт тот же файл; превышение —
  **429** `TOO_MANY_REQUESTS`.

---

## 8. Импорт XML

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| POST | `/projects/{projectId}/documents/import` | OrgAdmin, Editor + CSRF | импорт XML в новый документ |
| GET | `/documents/{id}/imports` | любая роль | история импортов документа |
| GET | `/documents/{id}/imports/{importId}/original` | любая роль | исходный файл импорта |

### 8.1. Запрос

`multipart/form-data`:

| Поле | Правило |
|---|---|
| `file` | обязателен, `.xml`, не более 10 МБ |
| `title` | заголовок нового документа; без него берётся имя файла |
| `kind` | вид документа, если по файлу его определить однозначно нельзя |

`kind` принимается и параметром строки запроса: `?kind=explanatory-note`.

Ответ **201**, `Location: /api/v1/documents/{documentId}`:

```json
{ "documentId": 42, "importId": 7, "detectedSchemaCode": "01.07", "importedFields": 118,
  "warnings": [ { "path": "ExplanatoryNote/КадастровыйНомер",
                  "reason": "Поле не найдено в схеме документа" } ],
  "partial": true }
```

| Поле | Смысл |
|---|---|
| `documentId` | созданный документ |
| `importId` | запись истории импорта |
| `detectedSchemaCode` | распознанная версия схемы |
| `importedFields` | сколько полей перенесено |
| `warnings` | что не перенесено и почему |
| `partial` | `true`, если перенесена только часть значений |

### 8.2. Определение версии схемы

Версия определяется по файлу в таком порядке:

1. имя корневого элемента совпало с корнем версии (для 01.07 — `ExplanatoryNote`) — версия
   найдена;
2. иначе — по объявленному в файле пространству имён (`targetNamespace`), если оно есть;
3. иначе — по совпадению путей каталога: выбирается версия, у которой совпало больше
   `xmlPath` из файла, при условии, что совпала хотя бы половина его полей.

Правила:

- версия не найдена → **422** `IMPORT_UNKNOWN_VERSION`;
- подходит несколько версий разных видов и `kind` не передан → **422** `IMPORT_PARSE_FAILED`
  с указанием кодов подходящих версий.

### 8.3. Правила импорта

- Файл читается без DOCTYPE и внешних сущностей: `DOCTYPE`, внешние ссылки и «billion laughs»
  дают **422** `INVALID_XML`; файлы сервера не читаются.
- Переносятся только значения, чьи пути есть в каталоге версии; остальное возвращается
  в `warnings` и в содержимое не попадает.
- Повторяющиеся элементы схемы переносятся массивом строк.
- Заголовок уникален в проекте → **409** `DOCUMENT_TITLE_DUPLICATE`; документ не создаётся,
  исходный файл остаётся в истории импорта проекта.
- Импортированный документ создаётся в `draft`; статус проверкой не выставляется.
- Исходный файл сохраняется всегда, в том числе при частичном переносе, и доступен по
  `GET /documents/{id}/imports/{importId}/original` (`application/xml`, имя файла — как при
  загрузке).
- `GET /documents/{id}/imports` →

```json
[ { "id": 7, "fileName": "ПЗ.xml", "detectedSchemaCode": "01.07", "importedFields": 118,
    "status": "Partial", "warnings": 2, "importedAt": "2026-10-24T09:00:00Z",
    "importedBy": "Иванов Иван" } ]
```

`status`: `Success`, `Partial`.

---

## 9. Вложения документа

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| POST | `/documents/{id}/attachments` | OrgAdmin, Editor + CSRF | **201** новое / **200** уже приложено |
| GET | `/documents/{id}/attachments?section=&fieldId=` | любая роль | список + `ETag` |
| GET | `/documents/{id}/attachments/{attachmentId}` | любая роль | файл + `ETag` |
| DELETE | `/documents/{id}/attachments/{attachmentId}` | OrgAdmin, Editor + CSRF | **204** |

### 9.1. Загрузка

`multipart/form-data`, всё одним запросом:

| Поле | Правило |
|---|---|
| `file` | обязателен, не более 20 МБ |
| `section` | обязателен: код раздела версии схемы |
| `fieldId` | поле формы, к которому относится файл |
| `rowIndex` | номер строки таблицы, к которой относится файл |

```json
{ "id": 7, "fileName": "Акт обследования.pdf", "sizeBytes": 845120,
  "contentType": "application/pdf", "sha256": "9f2c1d3b…",
  "section": "explanatorynote", "fieldId": "ExplanatoryNote/…", "rowIndex": 0,
  "uploadedBy": "И. Петров", "uploadedAt": "2026-10-24T09:00:00Z" }
```

Правила:

- повторная загрузка того же файла (совпал `sha256`) к тому же документу — **200**
  с прежним вложением;
- тип файла проверяется по расширению и по `Content-Type`; допустимы `pdf`, `doc`, `docx`,
  `xls`, `xlsx`, `xml`, `jpg`, `jpeg`, `png`, `tif`, `tiff`, `zip`; исполняемые `exe`, `dll`,
  `js`, `bat`, `cmd`, `ps1`, `sh` запрещены → **415** `FILE_TYPE_NOT_ALLOWED`;
- не более 10 вложений на документ → **409** `ATTACHMENT_LIMIT`;
- `rowIndex` не может быть отрицательным → **400**;
- неизвестный раздел → **400** `SECTION_NOT_FOUND`;
- вложения не входят в XML и не снимают отметку проверки.

### 9.2. Список, файл, удаление

- `GET /documents/{id}/attachments` — свежие первыми, фильтры `section` и `fieldId`
  необязательны. `ETag` считается по составу вложений, `Cache-Control: private, max-age=0`,
  `If-None-Match` → **304**.
- `GET /documents/{id}/attachments/{attachmentId}` — файл с исходным именем и
  `ETag: "<sha256>"`. Файла нет в хранилище → **503** `STORAGE_UNAVAILABLE`.
- `DELETE /documents/{id}/attachments/{attachmentId}` — **204**, запись и файл удаляются
  безвозвратно; повторный вызов → **404**.

---

## 10. Схемы: версии, загрузка XSD, каталог, администрирование

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/schema-versions?kind=` | любая роль | активные версии для формы создания |
| GET | `/document-kinds` | любая роль | виды документа с активными версиями |
| GET | `/schema-versions/{code}/fields` | любая роль | каталог полей |
| GET | `/schema-versions/{code}/form-manifest` | любая роль | манифест формы и `ETag` |
| GET | `/schema-versions/{code}/manifest` | любая роль | манифест в формате загрузки |
| GET | `/schema-versions/{code}/sections` | любая роль | разделы версии |
| GET | `/admin/schema-versions` | ServiceAdmin | все версии, включая скрытые и снятые |
| POST | `/admin/schema-versions` | ServiceAdmin + CSRF | загрузка схемы XSD |
| PATCH | `/admin/schema-versions/{code}` | ServiceAdmin + CSRF | код реестра, срок, публичность |
| POST | `/admin/schema-versions/{code}/compile` | ServiceAdmin + CSRF | пересборка набора схем и каталога |
| GET | `/admin/schema-versions/{code}/catalog` | ServiceAdmin | состав схемы: типы, ключи, словари, элементы |
| GET | `/admin/schema-versions/{code}/files/{*path}` | ServiceAdmin | файл комплекта |
| GET | `/admin/schema-versions/{code}/manifest/diff?from=` | ServiceAdmin | различия каталогов двух версий |
| DELETE | `/admin/schema-versions/{code}?kind=` | ServiceAdmin + CSRF | удаление версии |

### 10.1. Версии для формы создания

`GET /schema-versions?kind=` → версия по умолчанию первой, затем по дате начала действия,
свежие первыми:

```json
[ { "code": "01.07", "title": "Редакция 01.07", "effectiveFrom": "2026-06-11T00:00:00Z",
    "isDefault": true, "kind": "explanatory-note", "kindTitle": "Пояснительная записка",
    "effectiveTo": null } ]
```

- отдаются только активные версии;
- требуется организация: пользователь без организации получает **403**;
- `kind` — код вида документа, `kindTitle` — название вида; `effectiveTo` — последняя дата
  действия редакции или `null`;
- `?kind=` сужает выдачу до одного вида; без параметра приходят версии всех видов, поэтому
  там, где нужна одна линейка, фильтр по виду обязателен.

`GET /document-kinds` →

```json
[ { "code": "explanatory-note", "title": "Пояснительная записка" } ]
```

Встроенные виды идут первыми, загруженные администратором — по коду. Вид без активной версии
в перечень не попадает. Название вида — то, что задано при загрузке схемы (`kindTitle`).

### 10.2. Каталог полей и манифест формы

`GET /schema-versions/{code}/fields` →

```json
[ { "fieldId": "ExplanatoryNote/ExplanatoryNoteNumber", "section": "explanatorynote",
    "label": "Номер пояснительной записки", "kind": "String", "required": true,
    "dictionary": null, "format": null, "hint": null, "group": null,
    "xmlPath": "/ExplanatoryNote/ExplanatoryNoteNumber", "sortOrder": 1 } ]
```

| Поле | Смысл |
|---|---|
| `fieldId` | идентификатор поля в каталоге, уникален в версии |
| `section` | код раздела — ветвь схемы, строка |
| `label` | подпись поля из описания в схеме |
| `kind` | виджет: `String`, `Text`, `Number`, `Date`, `Boolean`, `Reference`, `Table` |
| `required` | поле обязательно для проверки |
| `dictionary` | код словаря для `Reference` и `Table` |
| `format` | формат значения: `digits`, `inn`, `snils`, `date` |
| `hint` | подсказка под полем |
| `group` | группа полей внутри раздела |
| `xmlPath` | путь значения в XML |
| `sortOrder` | порядок поля в разделе |

Порядок выдачи: по разделу, затем `sortOrder`. Пустой массив, если каталог не собран.

`GET /schema-versions/{code}/form-manifest` — то же плюс разделы и хеши:

```json
{ "schemaCode": "01.07", "schemaTitle": "Редакция 01.07", "version": "<sha256 файла схемы>",
  "manifestSha256": "<sha256 манифеста>",
  "sections": [ { "code": "explanatorynote", "title": "Пояснительная записка", "order": 1,
                  "fields": [ "…поля раздела…" ] } ],
  "fields": [ "…все поля версии…" ] }
```

- `ETag: "<manifestSha256>"`, `Cache-Control: private, max-age=0, must-revalidate`;
  `If-None-Match` → **304** без тела. Комплект версии неизменяем, поэтому форма может жить
  в кеше клиента всё время жизни версии.
- Разделы берутся из каталога версии: ветви схемы в порядке объявления, включая пустые.
- Если у версии разделов нет, отдаются десять разделов пояснительной записки: `object`,
  `participants`, `specialists`, `basis`, `tep`, `composition`, `normatives`, `surveys`,
  `climate`, `extra`.
- `GET /schema-versions/{code}/sections` →

```json
[ { "code": "explanatorynote", "title": "Пояснительная записка", "order": 1 } ]
```

- `GET /schema-versions/{code}/manifest` — каталог и разделы в структуре запроса загрузки (§10.3).

### 10.3. Загрузка схемы

`POST /admin/schema-versions`, `multipart/form-data` (не JSON). Единственный источник шаблона —
файл XSD: каталог полей, разделы и словари сервер строит по структуре схемы. Архив и отдельный
файл манифеста не принимаются.

| Поле | Правило |
|---|---|
| `xsd` | обязателен: файл `.xsd`, не более 16 МБ; компилируется без обращения к сети |
| `zip` | не принимается: наличие поля даёт **400** с подсказкой загрузить файл XSD |
| `code` | обязателен, до 20 символов, например «01.07»; уникален в пределах вида |
| `kind` | код вида: строчная латиница, цифры, дефис, от 3 до 50 символов; пусто — `explanatory-note` |
| `kindTitle` | название вида для списков, до 200 символов |
| `title` | обязателен, до 300 символов |
| `rootSection` | имя корневого элемента схемы, от которого строится каталог; пусто — все глобальные `xs:element` верхнего уровня |
| `effectiveFrom` | необязателен, по умолчанию текущий момент |
| `effectiveTo` | последняя дата действия редакции |
| `isActive` | доступность для новых документов, по умолчанию `true` |
| `isDefault` | версия по умолчанию, по умолчанию `false`; в пределах вида версия по умолчанию одна |
| `registryCode` | до 20 символов, код версии в реестре Минстроя |
| `isPublic` | видимость для организаций, по умолчанию `true` |

Ответ — `SchemaVersionDetailsHttpResponse` (§10.5): **201** новая версия, **200** существующая.

| Состояние версии | Поведение |
|---|---|
| тот же хеш файла | **200**, ничего не меняется |
| версия опубликована или скомпилирована | **409** `SCHEMA_IMMUTABLE` |
| по версии есть документы | **409** `SCHEMA_IN_USE` |
| иначе | файл перезаписывается, каталог и словари пересобираются |

`rootSection`: если имя или подпись совпали с глобальным элементом схемы, каталог строится
от него; если такого элемента нет, сервер не отказывает — возвращает предупреждение
в `warnings` и берёт все глобальные элементы верхнего уровня. Выбранный корень сохраняется
у версии и применяется при пересборке (§10.4).

Разделы формы в запросе не передаются: их назначает сервер по ветвям схемы.

| Код | HTTP | Когда |
|---|---|---|
| `SCHEMA_NO_XSD` | 422 | в форме нет файла `xsd` |
| `SCHEMA_COMPILE_FAILED` | 422 | набор схем не собрался; текст ошибки — в `detail` |
| `MANIFEST_INVALID` | 422 | каталог не собрался: нет глобального `xs:element` или ни одного простого поля |
| `SCHEMA_MULTIPLE_ROOTS` | 422 | в схеме несколько корней, а `rootSection` не указан и выбрать по умолчанию нельзя |
| `SCHEMA_IMMUTABLE`, `SCHEMA_IN_USE` | 409 | см. таблицу состояний |
| `INVALID_FORMAT` | 400 | `kind` не соответствует форме кода вида |
| `FILE_TOO_LARGE` | 413 | файл больше 16 МБ |

### 10.4. Правка, пересборка, состав, файлы, сравнение, удаление

**`PATCH /admin/schema-versions/{code}`** — `multipart/form-data` (JSON → **415**). Правимые
поля: `registryCode`, `effectiveTo`, `isPublic`; `kind` уточняет версию, если код общий
у нескольких видов. Файл схемы и каталог так не меняются. Ответ — версия (§10.5).

**`POST /admin/schema-versions/{code}/compile?kind=`** — пересборка набора схем и каталога
полей с тем же `rootSection`, что был при загрузке:

```json
{ "ok": true, "compileMessage": null, "compiledAt": "2026-10-24T09:00:00Z",
  "serializerVersion": 2 }
```

Неудача → **422** `SCHEMA_COMPILE_FAILED` с текстом компиляции; ранее собранная версия
остаётся рабочей.

**`GET /admin/schema-versions/{code}/catalog`** — состав схемы:

```json
{ "complexTypes": ["tAuthor", "tSigners"], "simpleTypes": ["tNotEmptyString", "tYear"],
  "keys": 18,
  "dictionaries": [ { "code": "land-categories", "name": "Категории земель", "values": 7 } ],
  "elements": ["ExplanatoryNote"] }
```

**`GET /admin/schema-versions/{code}/files/{*path}`** — файл комплекта как есть. Неизвестный
путь → **404**; попытка выйти за пределы комплекта → **400** `ZIP_UNSAFE_PATH`.

**`GET /admin/schema-versions/{code}/manifest/diff?from={code}&kind=`** — сравнение каталогов
двух версий одного вида:

```json
[ { "fieldId": "ExplanatoryNote/Signers/Gip", "state": "changed",
    "from": "Signers/Gip · обязательное", "to": "Signers/Gip · необязательное" } ]
```

`state`: `added`, `removed`, `changed`; `from` и `to` — описания поля в исходной и сравниваемой
версиях (`null`, если поля в этой версии нет).

**`DELETE /admin/schema-versions/{code}?kind=`** — **204**. Отказы: **409** `SCHEMA_IN_USE`
(по версии есть документы), `REFERENCE_IN_USE` (на версию ссылаются словари или документы),
`SCHEMA_AMBIGUOUS` (код есть у нескольких видов, `kind` не передан).

### 10.5. Ответы админки схем

`SchemaVersionDetailsHttpResponse`:

```json
{ "code": "01.07", "title": "Редакция 01.07", "kind": "explanatory-note",
  "kindTitle": "Пояснительная записка", "effectiveFrom": "2026-06-11T00:00:00Z",
  "effectiveTo": null, "publishedAt": null, "isActive": true, "isDefault": true,
  "sha256": "…", "entryPoint": "schema.xsd", "targetNamespace": null,
  "rootSection": "ExplanatoryNote", "compileMessage": null,
  "compiledAt": "2026-10-24T08:00:00Z",
  "files": [ { "kind": "Xsd", "path": "schema.xsd", "sizeBytes": 586987, "sha256": "…" } ],
  "fieldCount": 2000, "registryCode": "П9.5", "isPublic": true,
  "warnings": [] }
```

`kind` файла: `Xsd`, `Xsl`, `Other`. `warnings` — замечания сборки каталога, например
о не найденном `rootSection` или о превышении пределов каталога.

`GET /admin/schema-versions` — массив строк того же смысла со сводными полями:

```json
[ { "code": "01.07", "title": "Редакция 01.07", "kind": "explanatory-note",
    "kindTitle": "Пояснительная записка", "effectiveFrom": "…", "effectiveTo": null,
    "publishedAt": null, "uploadedByName": "Администратор", "isActive": true,
    "isPublic": true, "registryCode": "П9.5", "isRunnable": true, "compileMessage": null,
    "documentsCount": 2 } ]
```

`isRunnable` — набор схем собран и проверка по XSD возможна. Фильтры: `kind`, `isActive`.

### 10.6. Документы, организации, пользователи, журналы

| Метод | Путь | Ответ |
|---|---|---|
| GET | `/admin/documents?status=&kind=&projectId=&orgId=&schemaCode=&q=&sort=&page=&pageSize=` | страница документов всех организаций |
| GET | `/admin/organizations` | организации со счётчиками |
| GET | `/admin/users?q=&orgId=&role=&isActive=&page=&pageSize=` | страница пользователей сервиса |
| PATCH | `/admin/users/{userId}` | блокировка и разблокировка учётной записи |
| GET | `/admin/audit?entity=&entityId=&userId=&page=&pageSize=` | журнал действий |
| GET | `/admin/errors?level=&from=&to=&page=&pageSize=` | журнал ошибок |
| GET | `/admin/stats` | сводные счётчики |

**`GET /admin/documents`** — страница `{ items, total, page, pageSize }`; строка — как §4.1.
Фильтры: `status` (код статуса), `kind` (код вида), `projectId`, `orgId`, `schemaCode`,
`q` (поиск по заголовку), `sort` (§0.5). Неизвестный статус или вид → **400** `INVALID_FORMAT`.

**`GET /admin/organizations`** →

```json
[ { "id": 3, "name": "ООО «Проект»", "adminName": "Петров Пётр", "isActive": true,
    "membersCount": 12, "projectsCount": 4, "documentsCount": 37 } ]
```

**`GET /admin/users`** → страница пользователей:

```json
{ "items": [ { "id": 17, "fullName": "Иванов Иван", "email": "ivanov@example.ru",
               "organizationId": 3, "organizationName": "ООО «Проект»", "role": "OrgAdmin",
               "isActive": true, "isServiceAdmin": false,
               "createdAt": "2026-02-01T09:00:00Z" } ],
  "total": 17, "page": 1, "pageSize": 20 }
```

- `q` — подстрока по ФИО и адресу, `orgId` — организация, `role` — код роли,
  `isActive` — состояние учётной записи;
- `organizationId` и `organizationName` равны `null` у администратора сервиса;
- `role` — строка, `isServiceAdmin` — отдельный признак.

**`PATCH /admin/users/{userId}`** — `{ "isActive": false }`, JSON, CSRF. Ответ — **200**
и пользователь в том же виде. Блокировка не удаляет учётную запись: документы и записи журнала
остаются за сотрудником. Свою учётную запись закрыть нельзя → **409**; пользователя нет → **404**.

**`GET /admin/audit`** →

```json
{ "items": [ { "id": 981, "entity": "Document", "entityId": 42, "action": "DocumentUpdated",
               "userName": "Иванов Иван", "organizationName": "ООО «Проект»",
               "createdAt": "2026-10-24T08:12:00Z" } ],
  "total": 120, "page": 1, "pageSize": 20 }
```

Записи от новых к старым. Фильтры: `entity` — тип сущности, `entityId` — её идентификатор,
`userId` — автор изменения.

**`GET /admin/errors`** →

```json
{ "items": [ { "id": 55, "level": "Error", "code": "SCHEMA_COMPILE_FAILED",
               "message": "Набор схем не собрался: …",
               "path": "/api/v1/admin/schema-versions", "traceId": "0HN7…",
               "repeatCount": 3, "lastOccurredAt": "2026-10-24T07:55:00Z" } ],
  "total": 8, "page": 1, "pageSize": 20 }
```

Фильтры: `level` (`Error`, `Warning`), `from` и `to` — границы по времени. Одинаковые записи
схлопываются: `repeatCount` — сколько раз повторилась, `lastOccurredAt` — последний раз.

**`GET /admin/stats`** →

```json
{ "organizations": 3, "users": 17, "projects": 9, "documents": 37, "schemas": 3 }
```

---

## 11. Справочники

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/dictionaries` | любая роль | каталог словарей |
| GET | `/dictionaries/{code}?schemaCode=` | любая роль | значения словаря и `ETag` |
| GET | `/dictionaries/regions?q=` | любая роль | субъекты РФ |
| GET | `/dictionaries/oktmo?q=&region=` | любая роль | муниципальные образования |
| GET | `/dictionaries/units?q=` | любая роль | единицы измерения |
| GET | `/dictionaries/tep-catalog?q=&objectKind=` | любая роль | каталог показателей ТЭП |

### 11.1. Каталог словарей

```json
[ { "code": "regions", "name": "Субъекты РФ", "source": "service", "itemsCount": 89 },
  { "code": "work-types", "name": "Виды работ", "source": "domain", "itemsCount": 4 },
  { "code": "land-categories", "name": "Категории земель", "source": "xsd", "itemsCount": 7 } ]
```

| Источник | Что содержит | Чем меняется |
|---|---|---|
| `service` | `regions`, `oktmo`, `units`, `tep-catalog` | правкой данных |
| `domain` | `work-types`, `object-kinds` | новой версией сервиса |
| `xsd` | `land-categories`, `transport-infrastructure`, `document-types`, `participant-roles`, `nrs-positions`, `financing-sources`, `normative-documents` | загрузкой новой схемы |

### 11.2. Значения словаря

`GET /dictionaries/{code}?schemaCode=01.07` →

```json
[ { "code": "65701000", "name": "город Екатеринбург", "parentCode": "66", "sortOrder": 1 } ]
```

- `ETag` — хеш состава значений (`private, max-age=0, must-revalidate`), `If-None-Match` → **304**.
- Для словарей из схемы версия важна: `schemaCode` отдаёт значения указанной редакции; без
  параметра берётся редакция по умолчанию, а если её значений нет — все наполненные.
  Перезагрузка комплекта меняет состав значений и `ETag`.
- Пустой набор значений → **404** `NOT_FOUND`.
- Неизвестный код словаря → **404**.

`GET /dictionaries/regions|oktmo|units|tep-catalog` — сокращённый вид, без `sortOrder` и без
`ETag`:

```json
[ { "code": "66", "name": "Свердловская область", "parentCode": null } ]
```

Фильтры: `q` — подстрока по коду и наименованию; `region` (код субъекта РФ) — для ОКТМО;
`objectKind` (`Linear`, `Industrial`, `NonIndustrial`) — для каталога ТЭП.

---

## 12. Служебные эндпоинты

| Метод | Путь | Описание |
|---|---|---|
| GET | `/api/health` | диагностика: всегда **200**, без обращения к базе, версия API не требуется |
| GET | `/api/v1/system/info` | поддерживаемые версии API и версия сборки |
| GET | `/openapi/v1.json` | спецификация OpenAPI, по документу на версию |
| GET | `/scalar/v1` | интерактивная документация |

`/api/health` →

```json
{ "status": "ok", "mode": "api", "environment": "Production", "database": "Postgres",
  "version": "1.0.0+a3f9c21", "machine": "api-7c9f", "timeUtc": "2026-10-24T09:00:00Z" }
```

`version` — версия сборки с коротким хешем ревизии; `mode` — `api`.

`/api/v1/system/info` →

```json
{ "apiVersions": ["1.0"], "appVersion": "1.0.0+a3f9c21", "environment": "Production",
  "requestedVersion": "1.0" }
```

### 12.1. Заглушки `/api/v1/mocks/*`

Подключаются только при `Mock:Enabled = true` (Development). В Production контроллеры заглушек
не регистрируются: маршруты дают **404**, а не **403**.

| Путь | Что отдаёт |
|---|---|
| `/mocks/documents`, `/{id}`, `/{id}/sections`, `/{id}/completion`, `/{id}/versions`, `/{id}/imports`, `/{id}/xml`, `/{id}/checks` | документ в четырёх статусах |
| `/mocks/documents/{id}/participants` | участники документа |
| `/mocks/projects`, `/{id}`, `/{id}/documents` | проекты |
| `/mocks/schema-versions`, `/{code}/fields`, `/{code}/form-manifest` | схема 01.07 |
| `/mocks/dictionaries/regions`, `/oktmo`, `/units`, `/tep-catalog` | справочники |
| `/mocks/invitations` | приглашения |
| `/mocks/admin/audit`, `/mocks/admin/errors` | журналы |

Заглушки анонимны и отдают фиксированные данные. Рабочие маршруты — §1–§11.

---

## 13. Коды ошибок и HTTP-статусы

HTTP-статус определяется по `code`; код вне таблицы даёт **400**.

| HTTP | Коды |
|---|---|
| **401** | `INVALID_CREDENTIALS`, `USER_INACTIVE` |
| **403** | `FORBIDDEN` |
| **404** | `NOT_FOUND` |
| **413** | `FILE_TOO_LARGE` |
| **415** | `FILE_TYPE_NOT_ALLOWED` |
| **409** | `EMAIL_DUPLICATE`, `REFERENCE_IN_USE`, `MEMBER_ALREADY_EXISTS`, `ORGANIZATION_INACTIVE`, `LAST_ORG_ADMIN_REQUIRED`, `PROJECT_ARCHIVED`, `PROJECT_HAS_DOCUMENTS`, `DOCUMENT_ARCHIVED`, `DOCUMENT_NOT_EDITABLE`, `DOCUMENT_TITLE_DUPLICATE`, `DOCUMENT_NOT_VERIFIED`, `SCHEMA_IN_USE`, `SCHEMA_IMMUTABLE`, `SCHEMA_AMBIGUOUS`, `PARTICIPANT_DUPLICATE_GIP`, `STALE_VERSION`, `ATTACHMENT_LIMIT` |
| **422** | `SCHEMA_NOT_FOUND`, `SCHEMA_INACTIVE`, `SCHEMA_MISMATCH`, `SCHEMA_VERSION_INACTIVE`, `IMPORT_UNKNOWN_VERSION`, `SCHEMA_COMPILE_FAILED`, `MANIFEST_NOT_FOUND`, `MANIFEST_INVALID`, `SCHEMA_NO_XSD`, `SCHEMA_MULTIPLE_ROOTS`, `SCHEMA_XSL_INVALID`, `ZIP_UNSAFE_PATH`, `INVALID_XML`, `IMPORT_PARSE_FAILED`, `INVITE_CODE_INVALID`, `INVITE_CODE_EXPIRED`, `INVITE_CODE_MISSING`, `INVITATION_EXPIRED`, `INVITATION_ALREADY_HANDLED` |
| **429** | `TOO_MANY_REQUESTS`, `RESET_TOO_MANY_REQUESTS` |
| **503** | `STORAGE_UNAVAILABLE` |
| **400** | `VALIDATION`, `VALIDATION_FAILED`, `REQUIRED`, `TOO_LONG`, `INVALID_FORMAT`, `ANTIFORGERY_TOKEN_INVALID`, `SECTION_NOT_FOUND`, `SECTION_DUPLICATE`, `SECTION_REQUIRED`, `XML_GENERATION_FAILED`, `PARTIAL_CHECK`, `PARTICIPANT_NRS_FORMAT`, `PARTICIPANT_PARTY_REQUIRED`, `FORCE_REQUIRED`, `INVITE_TOO_MANY_ATTEMPTS`, `RESET_CODE_INVALID`, `RESET_CODE_EXPIRED`, `RESET_TICKET_NOT_FOUND`, `RESET_ATTEMPTS_EXHAUSTED`, `IMPORT_PARTIAL` |

Замечания проверки (`errors[].code`, §5.2) статус не меняют: `POST /documents/{id}/validate`
отвечает **200** и при ошибках.

Заголовки ответов об ошибке: `WWW-Authenticate`-схема не используется, аутентификация —
cookie; при **429** дополнительно `Retry-After`.

---

## 14. Роли и доступ

| Роль | Что может |
|---|---|
| **Viewer** | читать данные своей организации: проекты, документы, разделы, прогресс, проверки, XML, предпросмотр, вложения, схемы, справочники |
| **Editor** | то же и создание, правка, удаление: проекты, документы, разделы, участники, версии, архив, проверка, выгрузка XML, импорт, вложения |
| **OrgAdmin** | то же и управление организацией: реквизиты, сотрудники, коды приглашений, приглашения, удаление проектов |
| **ServiceAdmin** | всё выше в рамках своей организации и маршруты `/admin/*`: версии схем, документы и организации сервиса, пользователи, журналы, сводка |

Правила:

- права проверяются по участию в организации и признаку администратора сервиса;
- данные другой организации неотличимы от несуществующих: ответ **404**, а не **403**;
- пользователь без организации получает **403** на все маршруты, кроме `/me` и `/auth/*`;
- роль проверяется до валидации тела запроса: **403** приходит раньше **400**.

---

## 15. Перечень маршрутов

| Метод | Путь |
|---|---|
| GET | `/api/health` |
| GET | `/api/v1/system/info` |
| GET | `/auth/csrf` |
| POST | `/auth/register` |
| POST | `/auth/accept-invite` |
| POST | `/auth/invite-code` |
| POST | `/auth/login` |
| POST | `/auth/logout` |
| POST | `/auth/forgot-password` |
| POST | `/auth/change-password` |
| POST | `/auth/change-password/{userId}` |
| POST | `/auth/reset-password` |
| GET | `/me` |
| PATCH | `/me` |
| GET | `/organizations/current` |
| PATCH | `/organizations/current` |
| GET | `/organizations/current/members` |
| PATCH | `/organizations/current/members/{userId}` |
| DELETE | `/organizations/current/members/{userId}` |
| GET | `/invitations` |
| POST | `/invitations` |
| DELETE | `/invitations/{id}` |
| POST | `/invitations/{token}/accept` |
| GET | `/projects` |
| POST | `/projects` |
| GET | `/projects/{id}` |
| PATCH | `/projects/{id}` |
| DELETE | `/projects/{id}` |
| GET | `/projects/{id}/documents/count` |
| POST | `/projects/{id}/archive` |
| POST | `/projects/{id}/unarchive` |
| GET | `/projects/{id}/members` |
| POST | `/projects/{id}/members/{userId}` |
| DELETE | `/projects/{id}/members/{userId}` |
| GET | `/projects/{projectId}/documents` |
| POST | `/projects/{projectId}/documents` |
| POST | `/projects/{projectId}/documents/import` |
| GET | `/documents` |
| GET | `/documents/{id}` |
| PATCH | `/documents/{id}` |
| DELETE | `/documents/{id}` |
| POST | `/documents/{id}/restore` |
| GET | `/documents/{id}/sections` |
| PUT | `/documents/{id}/sections/{section}` |
| GET | `/documents/{id}/completion` |
| PATCH | `/documents/{id}/object` |
| GET | `/documents/{id}/participants` |
| POST | `/documents/{id}/participants` |
| PATCH | `/documents/{id}/participants/{kind}` |
| DELETE | `/documents/{id}/participants/{kind}` |
| GET | `/documents/{id}/versions` |
| POST | `/documents/{id}/versions` |
| GET | `/documents/{id}/versions/{number}` |
| POST | `/documents/{id}/versions/{number}/restore` |
| GET | `/documents/{id}/versions/diff` |
| POST | `/documents/{id}/archive` |
| POST | `/documents/{id}/unarchive` |
| POST | `/documents/{id}/validate` |
| POST | `/documents/{id}/sections/{section}/validate` |
| GET | `/documents/{id}/checks` |
| POST | `/documents/{id}/xml` |
| GET | `/documents/{id}/xml` |
| GET | `/documents/{id}/xml/download` |
| GET | `/documents/{id}/xml/{sha256}` |
| GET | `/documents/{id}/preview` |
| GET | `/documents/{id}/preview.html` |
| POST | `/documents/{id}/preview.pdf` |
| GET | `/documents/{id}/imports` |
| GET | `/documents/{id}/imports/{importId}/original` |
| POST | `/documents/{id}/attachments` |
| GET | `/documents/{id}/attachments` |
| GET | `/documents/{id}/attachments/{attachmentId}` |
| DELETE | `/documents/{id}/attachments/{attachmentId}` |
| GET | `/schema-versions` |
| GET | `/document-kinds` |
| GET | `/schema-versions/{code}/fields` |
| GET | `/schema-versions/{code}/form-manifest` |
| GET | `/schema-versions/{code}/manifest` |
| GET | `/schema-versions/{code}/sections` |
| GET | `/admin/schema-versions` |
| POST | `/admin/schema-versions` |
| PATCH | `/admin/schema-versions/{code}` |
| POST | `/admin/schema-versions/{code}/compile` |
| GET | `/admin/schema-versions/{code}/catalog` |
| GET | `/admin/schema-versions/{code}/files/{*path}` |
| GET | `/admin/schema-versions/{code}/manifest/diff` |
| DELETE | `/admin/schema-versions/{code}` |
| GET | `/admin/documents` |
| GET | `/admin/organizations` |
| GET | `/admin/users` |
| PATCH | `/admin/users/{userId}` |
| GET | `/admin/audit` |
| GET | `/admin/errors` |
| GET | `/admin/stats` |
| GET | `/dictionaries` |
| GET | `/dictionaries/{code}` |
| GET | `/dictionaries/regions` |
| GET | `/dictionaries/oktmo` |
| GET | `/dictionaries/units` |
| GET | `/dictionaries/tep-catalog` |

Всего 99 маршрутов.
