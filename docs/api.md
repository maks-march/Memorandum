# REST API Memorandum

**Версия API:** `1.0` — сегмент URL (`/api/v1/...`).

Документ описывает контракт сервиса: пути, тела запросов и ответов, заголовки, коды ошибок,
ограничения и требования к данным.

---

## Содержание

| § | Раздел |
|---|---|
| 0 | Общие соглашения: версия, ошибки, cookie, CSRF, пагинация, лимиты |
| 1 | Аутентификация и профиль |
| 2 | Организация, сотрудники, приглашения |
| 3 | Проекты и участники проекта |
| 4 | Документы: список, карточка, разделы, объект, участники, версии, архив |
| 5 | Проверка документа: три контура |
| 6 | Артефакт XML и выгрузка |
| 7 | Предпросмотр |
| 8 | Импорт XML |
| 9 | Вложения документа |
| 10 | Версии схем и виды документов: чтение, каталог полей, манифесты, разделы |
| 11 | Администрирование сервиса: загрузка схем, перечни, пользователи, журналы |
| 12 | Справочники |
| 13 | Служебные эндпоинты и заглушки |
| 14 | Справочник кодов ошибок и HTTP-статусов |
| 15 | Конфигурация окружения и fail-fast в Production |
| 16 | Матрица доступа по ролям |
| 17 | Модель данных и миграции |
| 18 | Приложение: ограничения и особенности |
| 19 | Правила эволюции контракта |
| 20 | Приложение: коды домена |

---

## 0. Общие соглашения

### 0.1. База, версия, формат

- Базовый путь: `/api/v1/...`. Версия — **сегмент URL** (`UrlSegmentApiVersionReader`).
- Формат: JSON UTF-8. Multipart — загрузка файлов и правка сведений версии схемы: `POST /admin/schema-versions` (файл XSD + метаданные), `PATCH /admin/schema-versions/{code}`, `POST /projects/{id}/documents/import`, `POST /documents/{id}/attachments`.
- `/api/health` помечен `[ApiVersionNeutral]`: без сегмента версии, одинаков для всех версий.
- Путь без сегмента (`/api/system/info`) и неизвестная версия (`/api/v9/...`) → **404** + `ProblemDetails`.
- Заголовок `X-Api-Version` **не используется** и игнорируется намеренно: старые клиенты со своим заголовком получают обычный ответ, а не 400.
- Ответ несёт `api-supported-versions: 1.0` (`ReportApiVersions = true`).
- OpenAPI: один документ на версию — `/openapi/v1.json`; интерактивная документация — `/scalar/v1`.

### 0.2. Ошибки

Любая ошибка — `application/problem+json`:

```json
{
  "type": null,
  "title": "Конфликт состояния",
  "status": 409,
  "detail": "Документ в архиве.",
  "instance": "/api/v1/documents/42/sections/tep",
  "code": "DOCUMENT_ARCHIVED",
  "traceId": "0HN7…",
  "details": { "key": 42 }
}
```

| Поле | Всегда | Смысл |
|---|---|---|
| `status`, `title`, `detail`, `instance` | да | человекочитаемое описание; `detail` — текст для пользователя |
| `code` | да (кроме ошибок валидации DTO) | стабильный код из §14, по нему клиент строит поведение |
| `traceId` | да | для обращения в поддержку и поиска в логах |
| `details` | нет | дополнительные данные: `key` у 404, `attemptsLeft` у неверного кода сброса |

Ошибки валидации полей — `HttpValidationProblemDetails` со статусом **400** и словарём `errors`:

```json
{ "title": "Ошибка валидации", "status": 400,
  "errors": { "pageSize": ["Размер страницы — от 1 до 100."] }, "traceId": "…" }
```

Сбой антифоржери — **400** с `code: ANTIFORGERY_TOKEN_INVALID` и одним из трёх текстов
(заголовок не передан / cookie отсутствует или истекла / заголовок не совпал с cookie);
клиент по этому коду перевыпускает токен через `GET /auth/csrf` и повторяет запрос один раз.

Необработанное исключение — **500** с `traceId`; текст исключения виден только в Development.

### 0.3. Аутентификация и CSRF

| Что | Значение |
|---|---|
| Схема | cookie-сессия `CookieAuthenticationDefaults.AuthenticationScheme` |
| Cookie | dev — `memo.sid`, prod — `__Host-memo.sid`; `HttpOnly`, `SameSite=Lax`, `Secure` — по схеме запроса (`SameAsRequest`, иначе локальный HTTP не сохранит cookie) |
| Срок | 8 часов, **без** sliding expiration |
| Проверка на каждом запросе | `OnValidatePrincipal` сверяет `SecurityStamp` из БД: смена пароля или блокировка отзывают сессии |
| 401 / 403 | вместо редиректа — `ProblemDetails` («Требуется вход» / «Недостаточно прав») |
| CSRF | токен выдаёт `GET /api/v1/auth/csrf` (доступен анонимно) в теле `{xsrfToken}` и в cookie `XSRF-TOKEN`; мутации требуют заголовок `X-XSRF-TOKEN` |
| Мутации | все `POST/PATCH/PUT/DELETE` требуют `[RequireAntiforgeryToken]` — исключений нет |
| Перевыпуск токена | вход и выход возвращают новый токен: после смены принципала cookie антифоржери привязана к другому пользователю |

### 0.4. Роли и изоляция

- Роль внутри организации: `OrgAdmin` = 1, `Editor` = 2, `Viewer` = 3. Отдельного признака «администратор сервиса» — `user.IsServiceAdmin` (глобальный, даёт админку схем).
- Права: `CanRead` — все три роли; `CanWrite` — `OrgAdmin` и `Editor`; приглашения и роли сотрудников — только `OrgAdmin`.
- Изоляция: всё под `/projects`, `/documents` неявно ограничено организацией пользователя. **Чужой объект → 404**, не 403 (существование не раскрывается).
- Пользователь без организации: `403` (`FORBIDDEN`, «Пользователь не состоит в организации»).

### 0.5. Пагинация и сортировка

```json
{ "items": [ … ], "total": 137, "page": 1, "pageSize": 20 }
```

| Параметр | Правило |
|---|---|
| `page` | с 1, по умолчанию 1; `≤ 0` → 400 |
| `pageSize` | 1…100, по умолчанию 20; иначе 400 |
| `sort` (только документы) | `-updatedAt` (по умолчанию), `updatedAt`, `title`, `-title`, `status`; другое значение → 400 |
| `sort` (проекты) | **не поддерживается**: порядок фиксирован на сервере |
| Отсутствие параметра | не равно нулю: умолчания подставляются на сервере (`ToRequest`) |

### 0.6. Лимит частоты запросов

`AddRateLimiter`, фиксированное окно по IP (реальный адрес восстанавливается из `X-Forwarded-For`
только от доверенных сетей nginx).

| Политика | Где включена | Параметры |
|---|---|---|
| `auth` | `POST /auth/register`, `/auth/accept-invite`, `/auth/login`, `POST /auth/change-password`, `POST /auth/change-password/{userId}` | `RateLimit:AuthPermitLimit` = 10 за `AuthWindowSeconds` = 60 |
| `global` | не применяется: политика зарегистрирована, но ни к одной ручке не привязана | `GlobalPermitLimit` = 300 / `GlobalWindowSeconds` = 60 |

При превышении — **429** с `code: TOO_MANY_REQUESTS`, заголовком `Retry-After` и текстом
«Повторите запрос через N с.». Счётчики живут в памяти процесса: на нескольких репликах лимит
действует на каждую отдельно (для общего счётчика нужен Redis). Lockout учётной записи по числу
неудачных входов не реализован — защита только по IP.

### 0.7. CORS, прокси, монтирование

| Что | Development | Production |
|---|---|---|
| CORS | включён для `Cors:AllowedOrigins` (`http://localhost:5173;http://127.0.0.1:5173`) — браузер обращается к API напрямую | не включается: статика и API отдаются с одного origin через nginx |
| `X-Forwarded-For` / `-Proto` | принимаются от `Proxy:TrustedNetworks`, по умолчанию `172.16.0.0/12` | обязателен явный CIDR (`Proxy__TrustedNetworks__0`), иначе старт падает |
| Адрес API | dev-сервер статики проксирует `/api` и `/mock` на `VITE_API_TARGET` (по умолчанию `http://localhost:5000`) | относительные пути через nginx |

### 0.8. Что клиенту **нельзя** присылать

- `Content-Type: application/json` для `PATCH /admin/schema-versions/{code}`: ручка объявлена как
  `[Consumes("multipart/form-data")]` и читает поля формы, JSON даст 415.
- Тело у `POST /documents/{id}/xml`, `/archive`, `/unarchive`, `/restore`: тела нет, лишнее игнорируется.
- `publishedAt`, `effectiveFrom`, `isActive`, `kind`, `kindTitle`, `title` в `PATCH` версии схемы:
  этих полей в форме правки нет, они приходят только при загрузке схемы (§11.2).
- Архив схемы (`zip`) и `manifest.json` в `POST /admin/schema-versions`: шаблон формы строится только
  по файлу XSD, архив даёт 400 с подсказкой.

---

## 1. Аутентификация и профиль

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/auth/csrf` | анонимно | выдать токен антифоржери |
| POST | `/auth/register` | анонимно + CSRF + лимит | регистрация по email, с `orgName` создаёт организацию |
| POST | `/auth/accept-invite` | анонимно + CSRF + лимит | регистрация сотрудника по коду приглашения |
| POST | `/auth/invite-code` | OrgAdmin + CSRF | выдать код приглашения |
| POST | `/auth/login` | анонимно + CSRF + лимит | вход, ставит cookie |
| POST | `/auth/logout` | любая роль + CSRF | выход |
| POST | `/auth/change-password` | анонимно + лимит | код смены пароля на email |
| POST | `/auth/change-password/{userId}?code=` | анонимно + CSRF + лимит | подтвердить код новым паролем |
| GET | `/me` | любая роль | профиль |
| PATCH | `/me` | любая роль + CSRF | ФИО и телефон |

### 1.1. `GET /auth/csrf`

```json
{ "xsrfToken": "CfDJ8…" }
```

Тем же ответом ставится cookie `XSRF-TOKEN`. Токен нужен до первого POST, поэтому ручка анонимная.

### 1.2. `POST /auth/register`

```json
{ "email": "user@example.ru", "password": "Секрет-12345", "fullName": "Иванов Иван", "orgName": "ООО «Проект»" }
```

- **201** + `MeHttpResponse` (плоский профиль, без обёртки), `Location: /api/v1/me`.
- `orgName` необязателен. С ним пользователь создаёт организацию и становится её `OrgAdmin` — это
  единственный путь получить организацию без кода приглашения.
- Входа не выполняет: cookie ставит `login`. ФИО показывается в таблицах колонкой «Автор», поэтому обязательно.
- Ошибки: 400 (`errors` по полям), **409** `EMAIL_DUPLICATE`, 429.

### 1.3. `POST /auth/accept-invite`

```json
{ "code": "A1B2C3D4", "email": "user@example.ru", "password": "…", "fullName": "Петров Пётр" }
```

Организацию и роль задаёт код, код одноразовый. **201** + профиль.
Ошибки: 400, 409 `EMAIL_DUPLICATE`, **422** `INVITE_CODE_INVALID` / `INVITE_CODE_EXPIRED` / `INVITE_CODE_MISSING`, 429.

Код — 8 символов из алфавита `ABCDEFGHJKMNPQRSTUVWXYZ23456789`, живёт сутки, в Redis лежит только хеш.

### 1.4. `POST /auth/invite-code`

```json
{ "role": 2 }
```

`role` — **число** домена (`Editor` = 2, `Viewer` = 3); роль администратора по коду не выдаётся (400).

```json
{ "organizationId": 5, "organizationName": "ООО «Проект»", "code": "A1B2C3D4", "role": "Editor",
  "expiresAt": "2026-10-25T09:00:00+00:00" }
```

Код показывается **один раз**. Ошибки: 400 (нельзя выдать такую роль), 403, **503** `STORAGE_UNAVAILABLE` (Redis недоступен).

### 1.5. `POST /auth/login`

```json
{ "email": "user@example.ru", "password": "…" }
```

Ответ **200**:

```json
{ "user": { "id": 7, "email": "…", "fullName": "…", "phone": null, "position": "ГИП",
            "organizationId": 5, "organizationName": "ООО «Проект»", "role": 1, "isServiceAdmin": false },
  "xsrfToken": "CfDJ8…" }
```

`role` в этом ответе — **число** (`OrganizationRole` сериализуется как enum), а в
`GET /organizations/current/members` — **строка** `"OrgAdmin"`; подробности в §18.2, п. 1.
Ошибки: **401** `INVALID_CREDENTIALS` / `USER_INACTIVE` (ответ не уточняет, что именно неверно), 400, 429.

### 1.6. `POST /auth/logout` → 204

Ставит cookie в ноль; токен антифоржери после выхода недействителен — клиент берёт новый.

### 1.7. Сброс пароля

Шаг 1 — `POST /auth/change-password`, тело `{ "email": "user@example.ru" }`:

- **204** всегда, независимо от того, зарегистрирован адрес или нет (перечислить пользователей нельзя).
- 400 на некорректный email, **429** `RESET_TOO_MANY_REQUESTS` — код уже отправлен недавно (кулдаун 60 с).

Шаг 2 — `POST /auth/change-password/{userId}?code=XXXXXX`, тело `{ "newPassword": "…" }`:

- **204**, пароль изменён, ранее выданные сессии отозваны сменой `SecurityStamp`.
- **400** с кодом и подсказкой: `RESET_CODE_INVALID` («Неверный код. Осталось попыток: 2.» +
  `details.attemptsLeft`), `RESET_CODE_EXPIRED`, `RESET_ATTEMPTS_EXHAUSTED`, `RESET_TICKET_NOT_FOUND`,
  плюс ошибки валидатора пароля.
- Параметры тикета (`PasswordReset:*`): `MaxAttempts` = 3, `CodeTimeToLive` = 15 мин, `ResendCooldown` = 60 с.
  Вне Production при пустом `Smtp:Host` письмо печатается в лог (`ConsoleEmailSender`); в Production
  такой подмены нет — без SMTP приложение не стартует.

### 1.8. `GET /me`, `PATCH /me`

```json
{ "id": 7, "email": "user@example.ru", "fullName": "Иванов Иван", "phone": "+7 900 000-00-00",
  "position": "ГИП", "organizationId": 5, "organizationName": "ООО «Проект»",
  "role": 1, "isServiceAdmin": false }
```

`PATCH /me` принимает только `{ "fullName": "…", "phone": "…" }`. **Email не меняется** (по нему вход),
**должность** меняется не здесь, а в организации — она принадлежит участию, а не пользователю.
Ответ — профиль после изменений, 400 при некорректных полях.

---

## 2. Организация, сотрудники, приглашения

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/organizations/current` | любая роль | реквизиты своей организации |
| PATCH | `/organizations/current` | OrgAdmin + CSRF | правка реквизитов |
| GET | `/organizations/current/members` | любая роль | сотрудники организации |
| PATCH | `/organizations/current/members/{userId}` | OrgAdmin + CSRF | роль и должность |
| DELETE | `/organizations/current/members/{userId}` | OrgAdmin + CSRF | исключить сотрудника из организации |

### 2.1. `GET /organizations/current`

```json
{ "id": 5, "name": "ООО «Проект»", "inn": "6671000000", "kpp": "667101001", "ogrn": "1026600000000",
  "address": "г. Екатеринбург, ул. Ленина, 15", "isForeign": false,
  "nrsNopriz": "П-123456", "selfRegulatoryOrganization": "Ассоциация «Союзпроект»", "isActive": true }
```

### 2.2. `PATCH /organizations/current`

Поля: `name`, `inn`, `kpp`, `ogrn`, `address`, `isForeign`, `nrsNopriz`, `selfRegulatoryOrganization`.
Правка частичная: незаданное поле остаётся прежним. Ответ — реквизиты целиком.
Ошибки: 400 (`errors`), 403 (не OrgAdmin), 409 `ORGANIZATION_INACTIVE`.

### 2.3. `GET /organizations/current/members`

```json
[{ "userId": 7, "fullName": "Иванов Иван", "email": "user@example.ru", "role": "OrgAdmin",
   "position": "ГИП", "isActive": true }]
```

`role` — **строка** (`"OrgAdmin" | "Editor" | "Viewer"`). Список нужен формам выбора ответственного
за проект и документ; отдаются только активности.

### 2.4. `PATCH /organizations/current/members/{userId}`

```json
{ "role": "Viewer", "position": "Инженер" }
```

`role` — строка, регистр не важен; неизвестная роль → 400. Пустая строка в `position` очищает должность.
Ответ — сотрудник после изменений. **409** `LAST_ORG_ADMIN_REQUIRED` при попытке понизить последнего администратора.

`DELETE /organizations/current/members/{userId}` — **204**: участие помечается неактивным
(`is_active = false`), учётная запись, документы и подписи остаются за сотрудником; он может
вернуться в организацию по новому приглашению. Повторное удаление идемпотентно — тоже **204**;
**404** — если активного участия нет; **409** `LAST_ORG_ADMIN_REQUIRED` — для последнего администратора.
После исключения активная организация пользователя очищается: он перестаёт видеть документы
этой организации.

Поля `isActive` в теле `PATCH` нет: оно игнорируется (ответ 200, участие не меняется). Закрыть
учётную запись целиком может только администратор сервиса — `PATCH /admin/users/{id}` (§9).

---

## 3. Проекты и участники проекта

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/projects?q=&archived=&responsibleId=&workType=&page=&pageSize=` | любая роль | страница проектов организации |
| POST | `/projects` | OrgAdmin, Editor + CSRF | создать проект |
| GET | `/projects/{id}` | любая роль | карточка + счётчики документов |
| GET | `/projects/{id}/documents/count` | любая роль | только счётчики по статусам |
| PATCH | `/projects/{id}` | OrgAdmin, Editor + CSRF | правка карточки |
| DELETE | `/projects/{id}` | OrgAdmin + CSRF | удалить пустой проект |
| POST | `/projects/{id}/archive` \| `/unarchive` | OrgAdmin, Editor + CSRF | архив проекта |
| GET | `/projects/{id}/members` | любая роль | участники проекта |
| POST | `/projects/{id}/members/{userId}` | OrgAdmin, Editor + CSRF | добавить участника |
| DELETE | `/projects/{id}/members/{userId}` | OrgAdmin, Editor + CSRF | убрать участника |

### 3.1. Проект в списке и в карточке

```json
{ "id": 3, "name": "ЖК «Северный»", "objectName": "Многоквартирный жилой дом",
  "workType": "Construction", "objectKind": "NonIndustrial",
  "addressText": "г. Екатеринбург, ул. Ленина, 15", "regionCode": "66",
  "oktmoCode": "65701000", "oktmoName": "город Екатеринбург", "code": "П-2026-01",
  "responsible": { "id": 7, "fullName": "Иванов Иван" },
  "isArchived": false, "documentsCount": 4, "createdAt": "2026-09-01T10:00:00Z" }
```

`workType` — `Construction | Reconstruction | MajorRepair | Demolition`,
`objectKind` — `Linear | Industrial | NonIndustrial`. Подписи строит интерфейс.
`responsible` денормализован: `{id, fullName}` или `null`.

Карточка:

```json
{ "project": { … }, "documents": { "total": 4, "draft": 2, "verified": 1, "hasErrors": 1, "archived": 0 } }
```

### 3.2. Фильтры списка

| Параметр | Правило |
|---|---|
| `q` | подстрока по названию и объекту |
| `archived` | `true` — только архивные, `false` — только активные, нет — все |
| `responsibleId` | `> 0`, иначе 400 |
| `workType` | `Construction / Reconstruction / MajorRepair / Demolition`; пустая строка = все; иное — 400 |

Порядок фиксирован на сервере, `sort` для проектов **не поддерживается**.

### 3.3. Создание и правка

`POST /projects`:

```json
{ "name": "ЖК «Северный»", "objectName": "Многоквартирный жилой дом",
  "workType": "Construction", "objectKind": "NonIndustrial",
  "addressText": "…", "code": "П-2026-01", "regionCode": "66",
  "oktmoCode": "65701000", "oktmoName": "город Екатеринбург", "responsibleUserId": 7 }
```

- Обязательны `name` и `objectName`; `workType` и `objectKind` — из перечня домена.
- Длины: `name` и `objectName` — 200 и 500, `addressText` и `oktmoName` — по 500 и 200,
  `code` — 50, `regionCode` — 2 символа, `oktmoCode` — до 11. Превышение → 400 `TOO_LONG` / `errors`.
- Создатель становится участником проекта. Ответственный необязателен, но если указан — это должен
  быть активный сотрудник организации, иначе 400: ответственным может быть только участник, иначе
  он не увидит документы проекта.
- **201** + `{project, documents}`, `Location: /api/v1/projects/{id}`.
- Ошибки: 400 (`errors`), 403, **409** `REFERENCE_IN_USE` («Проект «…» в организации уже есть»).

`PATCH /projects/{id}` — те же поля, правка частичная; пустая строка очищает необязательное значение.
Организация и архив меняются отдельными путями. Ответ — карточка.

### 3.4. Удаление и архив

| Действие | Правило |
|---|---|
| `DELETE /projects/{id}` | **204**; **409** `PROJECT_HAS_DOCUMENTS`, если в проекте есть документы (документы хранят версии, проверки и XML). Участники удаляются вместе с проектом |
| `POST /archive` | **200** + карточка; в архивном проекте нельзя создавать документы и менять участников |
| `POST /unarchive` | **200** + карточка |

### 3.5. Участники проекта

`GET /projects/{id}/members` → `[{ "userId": 7, "fullName": "…", "role": "Editor", "isResponsible": true }]`.

- `POST /projects/{id}/members/{userId}` — **200** + список участников после изменения.
  Чужой сотрудник → 400 `ORGANIZATION_MISMATCH`; повтор → 409 `MEMBER_ALREADY_EXISTS`; архив → 409.
- `DELETE /projects/{id}/members/{userId}` — **200** + список. Если сотрудник был ответственным,
  проект остаётся без ответственного: выбывший не должен сохранять доступ. Повторное удаление → 404.

---

## 4. Документы

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/documents?q=&projectId=&status=&schemaCode=&authorId=&archived=&sort=&page=&pageSize=` | любая роль | все документы организации |
| GET | `/admin/documents?status=&kind=&projectId=&orgId=&schemaCode=&q=&sort=&page=&pageSize=` | ServiceAdmin | документы всех организаций (§11.6) |
| GET | `/projects/{projectId}/documents?…` | любая роль | документы проекта, фильтры те же |
| POST | `/projects/{projectId}/documents` | OrgAdmin, Editor + CSRF | создать документ |
| GET | `/documents/{id}` | любая роль | карточка: метаданные, объект, разделы, прогресс, участники |
| PATCH | `/documents/{id}` | OrgAdmin, Editor + CSRF | заголовок и ответственный |
| GET | `/documents/{id}/sections` | любая роль | разделы с содержимым |
| **PUT** | `/documents/{id}/sections/{section}` | OrgAdmin, Editor + CSRF | автосохранение раздела |
| GET | `/documents/{id}/completion` | любая роль | прогресс заполнения |
| PATCH | `/documents/{id}/object` | OrgAdmin, Editor + CSRF | снимок сведений об объекте |
| GET | `/documents/{id}/participants` | любая роль | участники документа |
| POST | `/documents/{id}/participants` | OrgAdmin, Editor + CSRF | добавить участника |
| PATCH | `/documents/{id}/participants/{kind}` | OrgAdmin, Editor + CSRF | правка участника |
| DELETE | `/documents/{id}/participants/{kind}` | OrgAdmin, Editor + CSRF | удалить участника |
| GET | `/documents/{id}/versions` | любая роль | версии, свежие первыми |
| POST | `/documents/{id}/versions` | OrgAdmin, Editor + CSRF | ручной снапшот |
| GET | `/documents/{id}/versions/{number}` | любая роль | снапшот целиком |
| POST | `/documents/{id}/versions/{number}/restore` | OrgAdmin, Editor + CSRF | восстановить версию |
| POST | `/documents/{id}/archive` \| `/unarchive` | OrgAdmin, Editor + CSRF | архив |
| DELETE | `/documents/{id}` | OrgAdmin, Editor + CSRF | мягкое удаление |
| POST | `/documents/{id}/restore` | OrgAdmin, Editor + CSRF | восстановить удалённый |

### 4.1. Документ в списке

```json
{ "id": 42, "projectId": 3, "projectName": "ЖК «Северный»", "title": "Пояснительная записка",
  "organizationName": "ООО «Проект»", "author": "Иванов Иван", "status": "has_errors",
  "schemaCode": "01.07", "updatedAt": "2026-10-20T12:30:00Z",
  "kind": "explanatory-note", "kindTitle": "Пояснительная записка" }
```

`status`: `draft` | `verified` | `has_errors` | `archived`. `author` — автор последней правки (или `null`).
`kind` — код вида документа, `kindTitle` — его название: из `kindTitle` версии схемы (§11.2),
а если он не задан — название встроенного вида (§10.1), иначе сам код.

### 4.2. Фильтры и сортировка

| Параметр | Правило |
|---|---|
| `q` | подстрока по заголовку |
| `projectId` | в `/documents` сужает выборку; в `/projects/{id}/documents` берётся из пути |
| `status` | `draft / verified / has_errors / archived`, терпит и `hasErrors`; пустая строка = все |
| `schemaCode` | код версии схемы |
| `authorId` | `> 0` |
| `archived` | `true / false` |
| `sort` | `title`, `-title`, `updatedAt`, `-updatedAt`, `status`, по умолчанию `-updatedAt`; другое значение → 400 со списком допустимых |

Фильтра по виду документа в списках документов организации нет: `kind` принимает только админский
перечень `GET /admin/documents` (§11.6).

### 4.3. Создание документа

`POST /projects/{projectId}/documents`, тело
`{ "title": "Пояснительная записка", "schemaCode": "01.07", "kind": "explanatory-note" }`:

- **201** + строка списка, `Location: /api/v1/documents/{id}`.
- Статус `draft`, `data = {}`. Версия схемы фиксируется при создании и **дальше не меняется**:
  смена схемы — это новый документ.
- Ошибки: 400 (`errors`), 403, 404 (проекта нет/чужой), **409** `DOCUMENT_TITLE_DUPLICATE`,
  **422** `SCHEMA_NOT_FOUND` (версии нет) / `SCHEMA_VERSION_INACTIVE` (снята с действия).

`kind` необязателен: пустое значение — вид по умолчанию `explanatory-note` (старый клиент поля
не передаёт). Версия ищется по паре `(kind, schemaCode)`: код `01.07` бывает у разных видов,
и без вида документ не создать. Неверная форма кода вида → 400 `INVALID_FORMAT`; нет активной
версии с таким кодом у этого вида → 422 `SCHEMA_NOT_FOUND`. Вид документа фиксируется при создании
вместе с версией и дальше не меняется.

### 4.4. Карточка документа

```json
{
  "document": { "id": 42, "…": "строка списка §4.1" },
  "object": { "objectName": "Многоквартирный жилой дом", "workType": "Construction",
              "objectKind": "NonIndustrial", "addressText": "…", "regionCode": "66",
              "oktmoCode": "65701000", "oktmoName": "город Екатеринбург" },
  "responsible": { "id": 7, "fullName": "Иванов Иван" },
  "sections": [ { "code": "object", "title": "Сведения об объекте", "filled": true,
                  "dataJson": "{\"objectName\":\"…\"}" } ],
  "completion": { "percent": 42,
                  "sections": [ { "code": "object", "filled": 4, "total": 6, "required": 5 } ],
                  "filledFields": 19, "totalFields": 45 },
  "participants": [ { "kind": "Customer", "partyType": "Organization", "fullName": "ООО «Застройщик»",
                      "position": null, "snils": null, "nrsNopriz": null, "order": 1 } ],
  "canDownloadXml": false
}
```

- `sections` — **все** разделы домена (`object, participants, specialists, basis, tep, composition,
  normatives, surveys, climate, extra`), пустые тоже: `filled: false`, `dataJson: null`.
- `completion.percent` — по обязательным полям.
- `participants[].kind` и `partyType` — **строки домена** (`Customer, Designer, Gip, Gap, Nrs,
  Surveyor, Contractor`; `Organization, Entrepreneur, Individual, Foreign`), плюс `order`:
  в карточке и в предпросмотре это один и тот же DTO.
- `canDownloadXml` — статус `verified` **и** `verifiedDataVersion == dataVersion` (выгрузка описывает
  именно текущее содержимое).

Поле `responsible` в ответе присутствует, но сервер заполняет его всегда `null` (`Responsible: null`
в маппинге), хотя `PATCH /documents/{id}` ответственного принимает — см. §18.2, п. 2.

### 4.5. Правка метаданных и объекта

`PATCH /documents/{id}` — `{ "title": "…", "responsibleUserId": 7 }`, оба необязательны.
Ответственный должен быть участником проекта.

`PATCH /documents/{id}/object` — `{ "objectName", "workType", "objectKind", "addressText",
"regionCode", "oktmoCode", "oktmoName" }`, правка частичная. Ответ — карточка целиком.

### 4.6. Автосохранение раздела — `PUT`, не `PATCH`

```
PUT /api/v1/documents/42/sections/tep
{ "dataJson": "{\"rows\":[…]}" }
```

- Меняется **только указанный раздел**: остальные остаются как были; `null` или пустая строка очищает раздел.
- Ответ — **200** + раздел после сохранения `{code, title, filled, dataJson}`.
- Правка снимает отметку проверки: документ возвращается в `draft`, если был `verified`/`has_errors`.
- Ошибки: 400 (неизвестный раздел `SECTION_NOT_FOUND` / некорректный JSON `INVALID_FORMAT`),
  403, 404, **409** `DOCUMENT_ARCHIVED`.
- `If-Match` не требуется: конфликтов по версии сервер не отслеживает (§18.1, п. 4).

### 4.7. Секции, которые принимаются

| Вид | Разделы |
|---|---|
| Встроенный (`explanatory-note`, `conclusion`) | `object, participants, specialists, basis, tep, composition, normatives, surveys, climate, extra` |
| Загруженный администратором (§10.2) | коды, объявленные схемой версии: `GET /schema-versions/{code}/sections?kind=` |

Неизвестный для версии код → 400 `SECTION_NOT_FOUND` со списком допустимых. Раздел обязан быть
объявлен версией схемы: у второго вида документа свои коды, и запись в неизвестный раздел потерялась
бы в прогрессе и предпросмотре.

### 4.8. Участники документа

`POST /documents/{id}/participants`:

```json
{ "kind": "Gip", "partyType": "Individual", "fullName": "Иванов Иван",
  "position": "Главный инженер проекта", "snils": "123-456-789 01", "nrsNopriz": "П-123456", "order": 1 }
```

- **201** + список участников после изменения, `Location: /api/v1/documents/{id}/participants`.
- ГИП в документе один: повтор → 409 `PARTICIPANT_DUPLICATE_GIP`.
- СНИЛС — 11 цифр, иначе 400 `PARTICIPANT_NRS_FORMAT`.

`PATCH /documents/{id}/participants/{kind}` — `{ fullName, position, snils, nrsNopriz, order }`;
роль и тип стороны не меняются. `DELETE …/{kind}` — **200** + список. `kind` — строка домена.

### 4.9. Версии документа

| Метод | Ответ |
|---|---|
| `GET /documents/{id}/versions` | `[{ "number": 3, "createdAt": "…", "createdBy": "Иванов Иван", "comment": "Правка ТЭП", "isAuto": false, "status": "draft" }]`, свежие первыми |
| `POST /documents/{id}/versions` | **201** + версия, `Location: /documents/{id}/versions/{n}`; тело `{ "comment": "…" }` необязательно |
| `GET /documents/{id}/versions/{number}` | версия + `dataJson` — снимок содержимого для read-only редактора |
| `POST /documents/{id}/versions/{number}/restore` | **200** + карточка документа; перед восстановлением снимается автоснапшот текущего содержимого, правки не теряются |

### 4.10. Архив, удаление, восстановление

| Метод | Ответ | Правило |
|---|---|---|
| `POST /documents/{id}/archive` | **204** | статус `archived`, прежний статус запоминается; архивный документ не правится, не проверяется и не выгружается (409 `DOCUMENT_ARCHIVED`) |
| `POST /documents/{id}/unarchive` | **204** | возвращает прежний статус |
| `DELETE /documents/{id}` | **204** | мягкое удаление: документ исчезает из списков, версии/проверки/артефакты остаются; повтор — тоже 204 |
| `POST /documents/{id}/restore` | **204** | возвращает удалённый документ в список |

---

## 5. Проверка документа: три контура

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| POST | `/documents/{id}/validate` | OrgAdmin, Editor + CSRF | полная проверка |
| POST | `/documents/{id}/sections/{section}/validate` | OrgAdmin, Editor + CSRF | только `fields` + `rules` |
| GET | `/documents/{id}/checks` | любая роль | история проверок, свежие первыми (элементы — как ответ `validate`, §5.2) |

### 5.1. Запрос

Тело необязательно — без него проверяются все три контура:

```json
{ "contours": ["fields", "rules", "xsd"], "section": null, "force": false }
```

| Поле | Правило |
|---|---|
| `contours` | подмножество `fields, rules, xsd`; неизвестное значение → 400 |
| `section` | код раздела для проверки одного раздела (эквивалент `/sections/{section}/validate`) |
| `force` | пересчитать, не переиспользуя сохранённый результат |

### 5.2. Ответ — всегда **200**

Ошибки проверки — **нормальный результат**, а не 422:

```json
{ "id": 91, "ok": false, "schemaCode": "01.07", "checkedAt": "2026-10-24T09:15:00Z",
  "checkedBy": "Иванов Иван",
  "errors": [
    { "fieldId": "object.landCategories", "section": "object", "code": "required_missing",
      "severity": "Error", "message": "Не заполнено обязательное поле",
      "xmlPath": "/ExplanatoryNote/Object/LandCategories", "contour": "fields" },
    { "fieldId": "", "section": "composition", "code": "xsd_incomplete", "severity": "Error",
      "message": "Отсутствует обязательный элемент", "xmlPath": "/ExplanatoryNote/Composition/Sections",
      "contour": "xsd" }
  ],
  "counts": { "errors": 2, "warnings": 1 },
  "contours": ["fields", "rules", "xsd"], "dataVersion": 17 }
```

| Поле | Смысл |
|---|---|
| `ok` | ошибок нет (предупреждения не считаются) |
| `errors[].contour` | контур замечания: `fields`, `rules` или `xsd` |
| `errors[].severity` | `"Error"` / `"Warning"` (строка домена, с заглавной) |
| `errors[].code` | стабильный код из §5.3 |
| `errors[].fieldId` | путь поля в каталоге; **пустая строка** у замечаний `xsd` |
| `errors[].section` | код раздела; **пустая строка**, если замечание вне раздела |
| `errors[].xmlPath` | адрес в XML: у `fields` — из манифеста, у `xsd` — из позиции валидатора |
| `counts` | `{errors, warnings}` — итоговые счётчики по всем контурам |
| `contours` | чем реально проверяли |
| `dataVersion` | номер правки содержимого, к которой относится результат |

Порядок замечаний — по контурам (`fields` → `rules` → `xsd`), клиент не сортирует.

### 5.3. Коды замечаний

| Контур | Код | Когда |
|---|---|---|
| `fields` | `required_missing` | пустое обязательное поле |
| `fields` | `format_invalid` | значение не соответствует `format` (`digits`, `inn`, `snils`, `date`) |
| `fields` | `kind_invalid` | значение не соответствует типу (`Number`, `Date`, `Boolean`) |
| `fields` | `value_out_of_range` | число вне `min`/`max` манифеста |
| `fields` | `max_length` | строка длиннее `maxLength` |
| `rules` | `conditional_required` | не заполнено поле, обязательное по условию `rules[].when` |
| `rules` | `cross_field` | связанные поля не согласованы |
| `rules` | `dictionary_value` | значения нет в справочнике версии схемы |
| `rules` | `mutually_exclusive` | заполнены взаимоисключающие поля |
| `rules` | `sum_mismatch` | сумма строк таблицы не совпадает с итогом |
| `rules` | **`attached_file_missing`** | к обязательному полю-файлу не приложен документ (вложения — §9) |
| `xsd` | `xsd_incomplete` / `xsd_unexpected` | нет обязательного элемента / пришёл лишний |
| `xsd` | `xsd_pattern` / `xsd_enum` / `xsd_type` | значение не проходит ограничение, перечисление, тип |
| `xsd` | `xsd_order` | нарушен порядок `xs:sequence` |
| `xsd` | `xsd_timeout` | схема не уложилась в лимит времени |

Служебные: `PARTIAL_CHECK` (**Warning**) — у раздела или у схемы нет каталога полей;
`XML_GENERATION_FAILED` — XML не собирается по каталогу; `SCHEMA_UNAVAILABLE` — схема версии не
загружена или не компилируется.

### 5.4. Побочные эффекты

| Событие | Статус документа |
|---|---|
| проверка без ошибок | `verified`, фиксируется `verifiedDataVersion = dataVersion` |
| проверка с ошибками | `has_errors` |
| правка любого раздела | `draft` (если был `verified` / `has_errors`) |
| загрузка вложения | статус **не меняется** (вложение не входит в XML) |
| архив | `archived`; проверка архивного — **409** `DOCUMENT_ARCHIVED` |

Если контур `fields` вернул ошибки, `xsd` не запускается: собирать заведомо неполный XML нечего.
Результат append-only пишется в историю; правка содержимого прежние результаты не удаляет.

### 5.5. Проверка одного раздела

`POST /documents/{id}/sections/{section}/validate` — тело как §5.1, ответ как §5.2, но контуры
ограничены `fields` + `rules`, `xsd` не запускается, и **документ целиком не подтверждается**:
выгрузка XML остаётся закрытой. Раздел вне версии схемы (§10.4) → **400** `SECTION_NOT_FOUND`
со списком допустимых.

---

## 6. Артефакт XML и выгрузка

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| POST | `/documents/{id}/xml` | OrgAdmin, Editor + CSRF | **201** новая выгрузка / **200** повтор |
| GET | `/documents/{id}/xml` | любая роль | `text/xml` — просмотр, без сохранения |
| GET | `/documents/{id}/xml/download` | любая роль | файл последней выгрузки |
| GET | `/documents/{id}/xml/{sha256}` | любая роль | файл конкретной выгрузки |

### 6.1. Сохранение артефакта

`POST /documents/{id}/xml` — без тела. Файл **не собирается здесь**: артефакт — это ровно тот XML,
который прошёл XSD в последней успешной проверке.

```json
{ "id": 11, "checkId": 91, "fileName": "ПЗ-01.07-42-9f2c1d3b.xml",
  "sha256": "9f2c1d3b4a5e…e7f8", "sizeBytes": 48213,
  "generatedAt": "2026-10-24T09:16:00Z", "schemaCode": "01.07",
  "serializerVersion": 2, "dataVersion": 17,
  "location": "/documents/42/xml/9f2c1d3b4a5e…e7f8" }
```

- **201** — новая выгрузка, `Location` на `/documents/{id}/xml/{sha256}`.
- **200** — такое содержимое уже сохранялось: возвращается прежний артефакт, новой выгрузки нет.
- **409** `DOCUMENT_NOT_VERIFIED` — документ не `verified` или проверка устарела (`verifiedDataVersion != dataVersion`).
- Содержимое XML в ответе **не отдаётся**: только описание выгрузки.
- Имя файла — `ПЗ-{схема}-{id документа}-{первые 8 символов sha256}.xml`, из заголовка документа
  вычищаются разделители пути и служебные символы.

### 6.2. Просмотр и скачивание

| Путь | Что делает |
|---|---|
| `GET /xml` | `text/xml; charset=utf-8`, **без** `Content-Disposition`. Если проверка актуальна — XML проверки, иначе документ собирается по каталогу полей. **422** `XML_GENERATION_FAILED`, если не собирается |
| `GET /xml/download` | `application/xml` + `Content-Disposition: attachment; filename="…"`. **409** `DOCUMENT_NOT_VERIFIED`, если проверка не описывает текущее содержимое или XML ещё не сохранён |
| `GET /xml/{sha256}` | именно та выгрузка; **404**, если такого артефакта нет. Артефакт неизменяем |

Заголовки файла: `ETag: "<sha256>"`, `X-Schema-Version: 01.07`, `X-Serializer-Version: 2`,
`Cache-Control: private, max-age=0`.

### 6.3. Требования к сериализации (часть контракта, не «где-то в коде»)

| Требование | Значение |
|---|---|
| Корневой элемент | берётся из `xmlPath` каталога (`/Документ/ТЭП/Площадь` → корень `Документ`); если путей нет — `Документ` |
| Пространство имён | `SchemaVersion.TargetNamespace` схемы; у схем без `targetNamespace` `xmlns` не выводится |
| Атрибуты корня | **не выводятся**: схема Минстроя их не объявляет, лишний атрибут — ошибка XSD. Версия схемы уходит в заголовки и в артефакт |
| Декларация | `<?xml version="1.0" encoding="utf-8"?>`, **без BOM** |
| Отступы | 2 пробела, `NewLineChars = "\n"`, `NewLineHandling = Replace` |
| Порядок | строго по `xs:sequence` скомпилированной схемы; порядок каталога описывает форму, а не выгрузку |
| Сборка | `XDocument`/`XmlWriter` только; строковая склейка запрещена |
| Пустые значения | необязательное незаполненное поле **не выводится** |
| Детерминизм | одинаковые `data` + `serializerVersion` → одинаковый `sha256` (проверяется тестом) |
| `serializerVersion` | сейчас **2**; растёт при любом изменении правил выгрузки, пишется в артефакт |

### 6.4. Хранение

Таблица `xml_artifacts`: `id`, `document_id`, `content` (bytea/текст), `sha256`, `size_bytes`,
`schema_code`, `schema_version_id`, `serializer_version`, `data_version`, `created_at`, `created_by`.
Артефакт неизменяем и удаляется вместе с документом.

---

## 7. Предпросмотр

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| GET | `/documents/{id}/preview` | любая роль | JSON-модель предпросмотра |
| GET | `/documents/{id}/preview.html` | любая роль | `text/html; charset=utf-8` |
| POST | `/documents/{id}/preview.pdf` | — | не реализовано: маршрут отсутствует (§18.1, п. 2) |

### 7.1. JSON-модель

```json
{ "header": { "title": "Пояснительная записка", "schemaCode": "01.07", "schemaTitle": "Редакция 01.07",
              "status": "draft", "projectName": "ЖК «Северный»", "organizationName": "ООО «Проект»",
              "objectName": "Многоквартирный жилой дом", "addressText": "…", "oktmoCode": "65701000",
              "workType": "Construction", "objectKind": "NonIndustrial" },
  "participants": [ { "kind": "Customer", "partyType": "Organization", "fullName": "…", "position": null,
                      "snils": null, "nrsNopriz": null, "order": 1 } ],
  "sections": [ { "code": "object", "title": "Сведения об объекте", "filled": true,
                  "fields": [ { "fieldId": "object.name", "label": "Наименование",
                                "value": "Многоквартирный жилой дом", "group": null,
                                "xmlPath": "/Документ/Объект/Наименование" } ] } ] }
```

- Подписи полей — из каталога версии схемы, заголовки разделов — домена.
- Пустое поле приходит с пустым `value`, а не отсутствует: форма показывает «—».
- Доступно при любом статусе, в том числе до проверки: данные берутся из содержимого, не из артефакта.

### 7.2. HTML

`GET /documents/{id}/preview.html` — `text/html; charset=utf-8`.

- Если у версии сохранён XSL — применяется он.
- Иначе — серверный шаблон по каталогу полей. Схема загружается только файлом XSD, поэтому XSL
  есть лишь у версий, пришедших из прежних наборов; новые версии рендерятся шаблоном.
- Внешние ресурсы не подключаются, значения экранируются: HTML можно показывать в `iframe`
  без риска выполнить чужой скрипт.
- PDF-предпросмотр (`POST /preview.pdf`) объявлен в планах, но **не реализован**.

---

## 8. Импорт XML

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| POST | `/projects/{projectId}/documents/import` | OrgAdmin, Editor + CSRF | импорт XML в новый документ |
| GET | `/documents/{id}/imports` | — | не реализовано: маршрут отсутствует (§18.1, п. 3). Данные импорта отдаёт заглушка `/mocks/documents/{id}/imports` (dev) |
| GET | `/documents/{id}/imports/{importId}/original` | — | не реализовано: маршрут отсутствует (§18.1, п. 3) |

### 8.1. Запрос

`multipart/form-data`: `file` (≤ **10 МБ**, `413` при превышении), необязательный `title`
(без него заголовком становится имя файла) и необязательный `kind` — код вида документа. `kind`
принимается и полем формы, и параметром запроса `?kind=`; поле формы приоритетнее. Нужен, когда
пространство имён корня совпадает у версий разных видов.

### 8.2. Ответ — 201

```json
{ "documentId": 42, "importId": 7, "detectedSchemaCode": "01.07", "importedFields": 118,
  "warnings": [ { "path": "СведенияОбОбъекте/КадастровыйНомер",
                  "reason": "Поле не найдено в схеме документа" } ],
  "partial": true }
```

| Поле | Смысл |
|---|---|
| `importId` | идентификатор импорта (имя поля в прежнем контракте — `originalFileId`) |
| `detectedSchemaCode` | распознанная версия схемы |
| `importedFields` | сколько полей перенесено |
| `warnings` | что не перенесено и почему (`path`, `reason`) |
| `partial` | `true`, если перенесена только часть полей |

### 8.3. Правила

- Версия схемы определяется **по пространству имён корня** файла среди активных версий; чужая
  редакция → **422** `IMPORT_UNKNOWN_VERSION` («неизвестная версия»), не 415.
- Если пространство имён подходит версиям нескольких видов, а `kind` не передан → **422**
  `INVALID_XML` с текстом «Не удалось определить вид документа: … Укажите вид параметром kind.».
  С `kind` разбор сужается до версий этого вида.
- XML читается без DOCTYPE и внешних сущностей: XXE и «billion laughs» → **422** `INVALID_XML`,
  файлы сервера не читаются (`DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersFromEntities = 0`).
- Не-XML или битый XML → **422** `INVALID_XML` (код `IMPORT_PARSE_FAILED` объявлен, но в разборе
  не выставляется: используйте `INVALID_XML`).
- Предел запроса `[RequestSizeLimit(MaxFileBytes + 1 МБ)]`: файл на 10 МБ + заголовок проходят,
  запрос на 12 МБ отсекается сервером ещё до сценария → **413**.
- Файл больше 10 МБ (после чтения в память) → **413** `FILE_TOO_LARGE`; нет файла в форме → 400.
- Документ создаётся в `draft` с видом найденной версии; повторяющийся заголовок →
  409 `DOCUMENT_TITLE_DUPLICATE`.
- Переносятся только значения по путям каталога полей версии (`xmlPath`); элемент вне каталога
  попадает в `warnings` и в содержимое не проходит.

---

## 9. Вложения документа

`/documents/{id}/attachments` — файлы-справки к разделу или к конкретному полю формы
(«Документы-основания», приложения).

| Метод | Путь | Доступ | Ответ |
|---|---|---|---|
| POST | `/documents/{id}/attachments` | OrgAdmin, Editor + CSRF | **201** новое / **200** уже приложено |
| GET | `/documents/{id}/attachments?section=&fieldId=` | любая роль | список + `ETag` |
| GET | `/documents/{id}/attachments/{attachmentId}` | любая роль | файл + `ETag: sha256` |
| DELETE | `/documents/{id}/attachments/{attachmentId}` | OrgAdmin, Editor + CSRF | **204** |

### 9.1. Загрузка

`multipart/form-data`: `file` (обязателен), `section` (обязателен), `fieldId?`, `rowIndex?` —
всё одним запросом, без промежуточного «создать вложение, потом приложить файл».

```json
{ "id": 7, "fileName": "Акт обследования.pdf", "sizeBytes": 845120, "contentType": "application/pdf",
  "sha256": "9f2c1d3b…", "section": "basis", "fieldId": "basis.documents.file", "rowIndex": 0,
  "uploadedBy": "И. Петров", "uploadedAt": "2026-10-24T09:00:00Z" }
```

Повторная загрузка того же файла к тому же документу возвращает **прежнее** вложение со статусом **200**
(уникальный ключ `ux_attachments_document_id_sha256`).

### 9.2. Правила

| Правило | Значение | Ошибка |
|---|---|---|
| Размер файла | ≤ 20 МБ | **413** `FILE_TOO_LARGE` |
| Количество | ≤ 10 на документ | **409** `ATTACHMENT_LIMIT` |
| Типы | `pdf, doc, docx, xls, xlsx, xml, jpg, jpeg, png, tif, tiff, zip` — проверяются расширение **и** `Content-Type` | **415** `FILE_TYPE_NOT_ALLOWED` |
| Исполняемые | `exe, dll, js, bat, cmd, ps1, sh` запрещены всегда | **415** `FILE_TYPE_NOT_ALLOWED` |
| Имя | санитайз (без `/ \ .. NUL`, ≤ 255 символов) — имя попадает в заголовок ответа | — |
| Хранение | ключ `{organizationId}/{documentId}/{sha256}`, дедупликация по хешу | — |
| Неизвестный раздел | `section` не из перечня разделов (§4.7): у вложений — коды `DocumentSectionCode` | **400** `SECTION_NOT_FOUND` |
| Влияние на проверку | статус документа **не меняется**; обязательность файла — правило `attached_file_missing` в контуре `rules` | — |
| Изоляция | чужой документ | **404** |
| Аудит | каждая загрузка и удаление пишутся в `audit_entries` | — |
| Антивирус | не проверяется (вне объёма), поэтому и запрещены исполняемые расширения | — |

### 9.3. Список и скачивание

- `GET …/attachments` — свежие первыми, `ETag` считается по составу вложений и меняется при
  загрузке и удалении; `Cache-Control: private, max-age=0`. Неизвестный `section` в фильтре →
  **400** `SECTION_NOT_FOUND`.
- `GET …/attachments/{id}` — исходное имя в `Content-Disposition`, `ETag: "<sha256>"`;
  **503** `STORAGE_UNAVAILABLE`, если файла нет в хранилище (запись есть, тома нет).

---

## 10. Версии схем

Публичные ручки — чтение версий, каталога и манифестов. Загрузка, правка и удаление версий —
в §11. Вид документа (`kind`) — код вида; код версии уникален **внутри вида**, поэтому
`/schema-versions/{code}/…` принимает необязательный `?kind=`: если код есть у нескольких видов,
без него ответ — **409** `SCHEMA_AMBIGUOUS` со списком видов.

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/document-kinds` | любая роль | виды документов для фильтров и формы создания |
| GET | `/schema-versions?kind=` | любая роль | активные версии для формы создания |
| GET | `/schema-versions/{code}/fields?kind=` | любая роль | каталог полей |
| GET | `/schema-versions/{code}/sections?kind=` | любая роль | разделы формы |
| GET | `/schema-versions/{code}/form-manifest?kind=` | любая роль | манифест формы + `ETag` |
| GET | `/schema-versions/{code}/manifest?kind=` | любая роль | манифест в формате загрузки |

Все ручки раздела требуют организацию: пользователь без неё получает **403** `FORBIDDEN`.

### 10.1. Виды документов

`GET /document-kinds` — **массив**, не страница: видов единицы, нужны все сразу.

```json
[{ "code": "explanatory-note", "title": "Пояснительная записка" },
 { "code": "conclusion",        "title": "Заключение экспертизы" },
 { "code": "assignment",        "title": "Задание на проектирование" },
 { "code": "estimate",          "title": "Сметный расчёт" }]
```

- Собирается по **активным** версиям схем: вид попадает в перечень, если у него есть хотя бы одна
  активная версия.
- `code` — код вида: строчная латиница, цифры и дефис, от 3 до 50 символов (`^[a-z][a-z0-9-]{2,49}$`),
  например `explanatory-note`. Встроенные виды — `explanatory-note` (по умолчанию),
  `conclusion`, `assignment`; остальные появляются загрузкой схемы (§11.2).
- `title` — название вида: у встроенных из домена, у загруженных — `kindTitle` версии схемы;
  без названия в версии подставляется код.
- Порядок: встроенные виды (`explanatory-note`, `conclusion`, `assignment`), затем загруженные по коду.

### 10.2. Публичный список версий

`GET /schema-versions` — **массив, не страница**: версий единицы, нужны все сразу.

```json
[{ "code": "01.07", "title": "Редакция 01.07", "effectiveFrom": "2026-01-01T00:00:00Z", "isDefault": true,
   "kind": "explanatory-note", "kindTitle": "Пояснительная записка", "effectiveTo": null }]
```

- Только `IsActive`; порядок: версия по умолчанию, затем по дате начала действия (свежие первыми).
- `?kind=` — только версии этого вида; вид неверной формы → **400** `INVALID_FORMAT`, вид без
  активных версий → пустой массив. Без `kind` отдаются все виды.
- В ответе нет `publishedAt`, `registryCode`, `isPublic` — это админские сведения (§11.1).

### 10.3. Каталог полей и манифест формы

`GET /schema-versions/{code}/fields` →

```json
[{ "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number", "required": true,
   "dictionary": null, "format": "digits", "hint": "кв. м", "group": "Показатели",
   "xmlPath": "/Документ/ТЭП/Площадь", "sortOrder": 1 }]
```

Порядок: по коду раздела, затем `sortOrder`. Пустой массив, если каталог версии ещё не собран.

`GET /schema-versions/{code}/form-manifest` — то же плюс разделы и хеши:

```json
{ "schemaCode": "01.07", "schemaTitle": "Редакция 01.07", "version": "<sha256 файла схемы>",
  "manifestSha256": "<sha256 манифеста>",
  "sections": [ { "code": "object", "title": "Сведения об объекте", "order": 1,
                  "fields": [ … ] } ],
  "fields": [ … ] }
```

- `ETag: "<manifestSha256>"` (если манифеста нет — `version`), `Cache-Control: private, max-age=0, must-revalidate`;
  `If-None-Match` → **304** без тела. Комплект неизменяем, поэтому форма живёт в кеше клиента всё время жизни версии.
- Разделы — **из версии схемы** (§10.4): ветви структуры XSD в порядке объявления, пустые тоже
  приходят. У версии, чья схема разделов не дала, — десять разделов пояснительной записки
  (`FormSectionTitles`) в фиксированном порядке.

`GET /schema-versions/{code}/sections` — разделы версии без полей:

```json
[{ "code": "object", "title": "Сведения об объекте", "order": 1 },
 { "code": "tep",    "title": "Технико-экономические показатели", "order": 2 }]
```

Порядок — по `order`. **400** `INVALID_FORMAT` — вид документа неверной формы, **404** — версии нет,
**409** `SCHEMA_AMBIGUOUS` — код есть у нескольких видов, а `kind` не передан.

### 10.4. Разделы формы: откуда берутся

| Источник разделов | Когда | Коды |
|---|---|---|
| Структура XSD | схема дала хотя бы одну ветвь верхнего уровня | транслит имени элемента строчными через дефис: `СведенияОбОбъекте` → `svedeniya-ob-obekte`; подпись — `xs:documentation`, иначе очеловеченное имя; имя без букв и цифр → `section-{n}` |
| Десять разделов пояснительной записки | у версии разделов нет | `object, participants, specialists, basis, tep, composition, normatives, surveys, climate, extra` |

`rootSection` загрузки (§11.2) сужает каталог до указанного элемента верхнего уровня: его ветвь
становится единственным разделом формы. Неизвестное имя — не ошибка: каталог строится по всей
схеме, как будто `rootSection` не передан.

---

## 11. Администрирование сервиса

Ручки администратора сервиса (`user.IsServiceAdmin`): версии схем, перечни всех организаций,
блокировка учётных записей, журналы. Остальным ролям — **403** `FORBIDDEN`, в том числе
администратору организации.

| Метод | Путь | CSRF | Описание |
|---|---|---|---|
| POST | `/admin/schema-versions` | да | загрузить схему XSD и создать версию |
| PATCH | `/admin/schema-versions/{code}?kind=` | да | реестр, срок действия, публичность |
| DELETE | `/admin/schema-versions/{code}?kind=` | да | удалить версию |
| POST | `/admin/schema-versions/{code}/compile?kind=` | да | пересобрать схему |
| GET | `/admin/schema-versions/{code}/catalog?kind=` | нет | каталог XSD |
| GET | `/admin/schema-versions/{code}/files/{path}?kind=` | нет | файл схемы |
| GET | `/admin/schema-versions/{code}/manifest/diff?from=&kind=` | нет | разница каталогов двух версий |
| GET | `/admin/schema-versions` | нет | все версии всех видов |
| GET | `/admin/documents` | нет | документы всех организаций |
| GET | `/admin/organizations` | нет | организации со счётчиками |
| GET | `/admin/users` | нет | пользователи сервиса |
| PATCH | `/admin/users/{userId}` | да | блокировка и разблокировка учётной записи |
| GET | `/admin/audit` | нет | журнал действий |
| GET | `/admin/errors` | нет | журнал ошибок приложения |

`kind` во всех ручках версии необязателен: код версии уникален внутри вида, поэтому без `kind`
однозначно находится только та версия, у которой код единственный. Код есть у нескольких видов,
а `kind` не передан → **409** `SCHEMA_AMBIGUOUS` со списком видов.

### 11.1. Перечень версий

`GET /admin/schema-versions` — массив, не страница: скрытые (`isActive: false`), снятые с публикации
и некомпилируемые версии тоже. Порядок: по коду вида, затем свежие первыми.

```json
[{ "code": "01.07", "title": "Редакция 01.07",
   "kind": "explanatory-note", "kindTitle": "Пояснительная записка",
   "effectiveFrom": "2026-01-01T00:00:00Z", "effectiveTo": null,
   "publishedAt": "2026-01-05T10:00:00Z", "uploadedByName": "Администратор Сервиса",
   "isActive": true, "isPublic": true, "registryCode": "П9.5-01.07",
   "isRunnable": true, "compileMessage": null, "documentsCount": 12 }]
```

| Поле | Смысл |
|---|---|
| `kind`, `kindTitle` | вид документа: код и название |
| `isRunnable` | схема скомпилирована и каталог полей прочитан |
| `compileMessage` | ошибка последней сборки; `null` — собралось |
| `documentsCount` | сколько документов заполняется по этой версии |

### 11.2. Загрузка схемы — `POST /admin/schema-versions`

`multipart/form-data` (**не JSON**). Источник шаблона формы — только файл XSD: архив и `manifest.json`
не принимаются, каталог полей собирается по структуре схемы.

| Поле | Правило |
|---|---|
| `xsd` | обязателен: файл с расширением `.xsd`, ≤ **16 МБ**. Не `.xsd` → **422** `SCHEMA_COMPILE_FAILED` «Схема загружается файлом XSD: расширение файла — .xsd.»; пустой или больше 16 МБ → **422** `SCHEMA_COMPILE_FAILED` «Файл схемы пуст или больше 16 МБ.» |
| `zip` | не принимается: присланный архив → **400** «Архив не принимается: загрузите схему файлом XSD в поле «xsd».». Без `xsd` → **400** «Схема документа обязательна: поле формы «xsd».» |
| `code` | обязателен, ≤ 20 символов, «01.07»; уникален **внутри вида** |
| `kind` | код вида документа, ≤ 50 символов, `^[a-z][a-z0-9-]{2,49}$`; пусто — `explanatory-note` |
| `kindTitle` | название вида для списков, ≤ 200 символов; пусто — у встроенных видов берётся из домена, у остальных подставляется код |
| `title` | обязателен, ≤ 300 символов — название редакции |
| `rootSection` | имя элемента верхнего уровня, чья ветвь становится каталогом и единственным разделом формы (§10.4); пусто — вся схема верхнего уровня |
| `effectiveFrom` | необязателен, по умолчанию «сейчас» |
| `isActive` | по умолчанию `true` |
| `isDefault` | по умолчанию `false`; версия по умолчанию одна на вид |
| `registryCode` | ≤ 20 символов, код в реестре Минстроя |
| `effectiveTo` | последняя дата действия редакции |
| `isPublic` | не передан — `true`. Значение сохраняется; выдачу организаций фильтр по `isPublic` пока не делает (§18.1, п. 6) |

Ответ — детали версии (§11.4): **201** версия создана, **200** файл существующей неопубликованной
версии заменён.

Правила:

| Состояние версии | Поведение |
|---|---|
| тот же `sha256` файла | **200**, ничего не меняется |
| `publishedAt != null` или `compiledAt != null` | **409** `SCHEMA_IMMUTABLE` |
| по версии есть документы | **409** `SCHEMA_IN_USE` |
| иначе | файл, каталог полей, разделы и справочники версии пересобираются |

Сборка идёт без обращения к сети (`XmlResolver = null`): внешние ссылки в XSD — ошибка компиляции.
Каталог полей: элементы схемы, которые можно заполнить; сложный элемент с потомками полем не
становится — его показывают дочерние поля. Правила чтения структуры:

| Что берётся из XSD | Как |
|---|---|
| `fieldId` | транслит пути элемента строчными через дефис (`СведенияОбОбъекте.КадастровыйНомер` → `svedeniya-ob-obekte.kadastrovyy-nomer`) |
| раздел поля | ветвь верхнего уровня (§10.4) |
| `xmlPath` | путь элемента в выгрузке; атрибут — сегмент `@Имя` (у верхнего уровня `@Имя`, у вложенного `/Путь/@Имя`) |
| `label` | `xs:documentation`, иначе очеловеченное имя элемента |
| `required` | `minOccurs != 0` у элемента и у всех его предков; у атрибута дополнительно `use="required"` |
| `kind` | по типу XSD: числовые (`decimal`, `float`, `double`, `integer`, `int`, …) — `Number`; `date`, `dateTime`, `time`, `duration` — `Date`; `boolean` — `Boolean`; перечисление — `Reference`; строка с `maxLength ≥ 300` — `Text`, иначе `String` |
| `maxLength`, `min`, `max` | фасеты `xs:maxLength`, `xs:minInclusive`/`xs:maxExclusive` |
| `format` | `date` — у типа `date`/`dateTime`; `snils` — если имя содержит «snils»/«СНИЛС»; `inn` — если имя оканчивается на «inn»/«ИНН»; иначе не задаётся |
| `hint` | `xs:documentation` типа или элемента |
| `group` | `fieldId` родителя |
| `sortOrder` | порядок объявления |
| справочники | перечисления `xs:simpleType` (`xs:enumeration`) → значения `dictionaries` версии |

Пределы чтения структуры — каталог ≤ **2000** полей, путь в XML ≤ **500** символов, глубина
вложенности ≤ **64** уровня. Превышение — не ошибка: лишние поля в каталог не попадают, остальные
читаются; состав каталога и его счётчик `fieldCount` показывают, что получилось.

| Код | HTTP | Когда |
|---|---|---|
| `SCHEMA_COMPILE_FAILED` | 422 | файл не `.xsd`, пуст, больше 16 МБ, либо `XmlSchemaSet` не собрался (текст ошибки — в `detail`) |
| `SCHEMA_IMMUTABLE` / `SCHEMA_IN_USE` | 409 | см. таблицу выше |
| `INVALID_FORMAT` | 400 | код вида неверной формы |
| `VALIDATION` | 400 | нет `xsd`, нет обязательного метаданного поля |

### 11.3. Правка и удаление версии

`PATCH /admin/schema-versions/{code}` — **только multipart** (JSON → 415): `kind` (уточняет версию),
`registryCode`, `effectiveTo`, `isPublic`. Пустое поле остаётся прежним; `effectiveTo` раньше
`effectiveFrom` → **400**. Схема, каталог и вид документа так не меняются: они приходят загрузкой.
Ответ — §11.4.

`DELETE /admin/schema-versions/{code}?kind=` — **204**. Удаление разрешено, пока по версии нет
документов и она не выбрана по умолчанию: **409** `SCHEMA_IN_USE` / «выбрана по умолчанию»,
**404** — версии нет, **400** — вид документа неверной формы.

### 11.4. Детали версии

Ответ загрузки, правки — `SchemaVersionDetailsHttpResponse`:

```json
{ "code": "01.07", "title": "Редакция 01.07",
  "kind": "explanatory-note", "kindTitle": "Пояснительная записка",
  "effectiveFrom": "2026-01-01T00:00:00Z", "publishedAt": "2026-01-05T10:00:00Z",
  "isActive": true, "isDefault": true,
  "sha256": "<64 hex>", "entryPoint": "root.xsd", "targetNamespace": "urn:…",
  "compileMessage": null, "compiledAt": "2026-01-05T10:00:01Z",
  "files": [ { "kind": "Xsd", "path": "root.xsd", "sizeBytes": 587000, "sha256": "…" } ],
  "fieldCount": 425, "registryCode": "П9.5-01.07", "effectiveTo": null, "isPublic": true }
```

`sha256` — отпечаток файла схемы, `targetNamespace` — целевое пространство имён (пусто, если схема
его не объявляет), `files` — один XSD. `manifestSha256` (хеш каталога, он же `ETag` манифеста)
в ответе не отдаётся.

### 11.5. Пересборка, каталог, файлы, дифф

| Путь | Ответ |
|---|---|
| `POST /{code}/compile` | `{ "ok": true, "compileMessage": null, "compiledAt": "…", "serializerVersion": 2 }`; **422** `SCHEMA_COMPILE_FAILED` с текстом, опубликованная версия при этом остаётся рабочей; **422** `SCHEMA_NO_XSD`, если у версии нет загруженной схемы |
| `GET /{code}/catalog` | `{ "complexTypes": ["Тип1", …], "simpleTypes": ["…"], "keys": 18, "dictionaries": [{ "code": "land-categories", "name": "Категории земель", "values": 7 }], "elements": ["Документ", …] }` — списки **имён**, `keys` и `values` — числа; **422** `SCHEMA_NO_XSD` без загруженной схемы, **422** `SCHEMA_COMPILE_FAILED`, если схема не собирается |
| `GET /{code}/files/{path}` | файл схемы ровно в том виде, в каком его загрузили, `ETag: "<sha256 файла>"`, `Cache-Control: private, max-age=0`; неизвестный путь — 404 |
| `GET /{code}/manifest/diff?from=01.06` | `[{ "fieldId": "…", "state": "added" \| "removed" \| "changed", "from": "…", "to": "…" }]`; без `from` — 400, версии нет — 404, коды у разных видов — 409 |

`GET /schema-versions/{code}/manifest` (§10.3) отдаёт манифест в формате загрузки:
`{ "schemaCode": "01.07", "version": 3, "generatedAt": "…", "fields": [ … ] }`; `version` — номер
правки каталога, а не хеш. Ручка доступна всем ролям организации, не только администратору сервиса.

### 11.6. Документы всех организаций

`GET /admin/documents` — страница (§0.5), свежие правки первыми:

| Параметр | Правило |
|---|---|
| `status` | код статуса: `draft`, `verified`, `has_errors`, `archived`; неизвестный → 400 `INVALID_FORMAT` |
| `kind` | код вида документа; неизвестный → 400 `INVALID_FORMAT` |
| `projectId` | проект |
| `orgId` | организация |
| `schemaCode` | код версии схемы |
| `q` | поиск по заголовку |
| `sort` | `title`, `-title`, `updatedAt`, `-updatedAt`, по умолчанию `-updatedAt`; другое значение → 400 |
| `page`, `pageSize` | `page ≥ 1`, `pageSize` 1…100; значения вне предела приводятся к ближайшему |

```json
{ "items": [ { "id": 42, "projectId": 3, "projectName": "ЖК «Северный»",
               "title": "Пояснительная записка", "organizationName": "ООО «Проект»",
               "author": "Иванов Иван", "status": "has_errors", "schemaCode": "01.07",
               "kind": "explanatory-note", "kindTitle": "Пояснительная записка",
               "updatedAt": "2026-10-20T12:30:00Z" } ],
  "total": 137, "page": 1, "pageSize": 20 }
```

### 11.7. Организации

`GET /admin/organizations` — массив, включая закрытые:

```json
[{ "id": 1, "name": "ООО «Проект»", "adminName": "Петров Пётр", "isActive": true,
   "membersCount": 8, "projectsCount": 3, "documentsCount": 42 }]
```

`adminName` — администратор организации; `null`, если его нет.

### 11.8. Пользователи и блокировка учётной записи

`GET /admin/users` — массив, не страница:

| Параметр | Правило |
|---|---|
| `q` | поиск по ФИО и адресу |
| `orgId` | организация |
| `role` | код роли: `OrgAdmin`, `Editor`, `Viewer`, регистр не важен; неизвестная → 400 `INVALID_FORMAT` |
| `isActive` | состояние учётной записи |

```json
[{ "id": 7, "fullName": "Иванов Иван", "email": "ivanov@example.ru",
   "organizationId": 1, "organizationName": "ООО «Проект»", "role": "Editor",
   "isActive": true, "isServiceAdmin": false, "createdAt": "2026-02-01T08:00:00Z" }]
```

`PATCH /admin/users/{userId}` — тело `{ "isActive": false }`, поле обязательно:

- **200** — учётная запись после изменения; блокировка не удаляет пользователя, документы и аудит
  остаются за ним; закрытая учётная запись не входит (401 `USER_INACTIVE`).
- **400** — `isActive` не передан: «Поле «isActive» обязательно: true — доступ открыт, false — закрыт.»
- **404** — пользователя нет; **409** — попытка закрыть собственную учётную запись.

### 11.9. Журнал действий и журнал ошибок

`GET /admin/audit` — страница (§0.5), записи от новых к старым:

| Параметр | Правило |
|---|---|
| `entity` | тип сущности |
| `entityId` | идентификатор сущности |
| `userId` | автор действия |
| `page`, `pageSize` | `page ≥ 1`, `pageSize` 1…100; значения вне предела приводятся к ближайшему (`Math.Clamp`), а не отвергаются |

```json
{ "items": [ { "id": 941, "entity": "Document", "entityId": 42, "action": "DocumentVerified",
               "userName": "Иванов Иван", "organizationName": "ООО «Проект»",
               "createdAt": "2026-10-20T12:31:00Z" } ],
  "total": 941, "page": 1, "pageSize": 20 }
```

`GET /admin/errors` — страница журнала ошибок приложения:

| Параметр | Правило |
|---|---|
| `level` | `Warning`, `Error`, `Fatal`, регистр не важен; неизвестный → 400 `INVALID_FORMAT` |
| `from`, `to` | границы периода |
| `page`, `pageSize` | `page ≥ 1`, `pageSize` 1…100; значения вне предела приводятся к ближайшему |

```json
{ "items": [ { "id": 18, "level": "Error", "code": "SCHEMA_COMPILE_FAILED",
               "message": "…", "path": "/api/v1/admin/schema-versions", "traceId": "0HN…:00000003",
               "repeatCount": 4, "lastOccurredAt": "2026-10-20T12:25:00Z" } ],
  "total": 18, "page": 1, "pageSize": 20 }
```

---

## 12. Справочники

| Метод | Путь | Доступ | Описание |
|---|---|---|---|
| GET | `/dictionaries` | любая роль | каталог словарей |
| GET | `/dictionaries/{code}?schemaCode=` | любая роль | значения словаря + `ETag` |
| GET | `/dictionaries/regions?q=` | любая роль | субъекты РФ |
| GET | `/dictionaries/oktmo?q=&region=` | любая роль | ОКТМО |
| GET | `/dictionaries/units?q=` | любая роль | единицы измерения |
| GET | `/dictionaries/tep-catalog?q=&objectKind=` | любая роль | каталог показателей ТЭП |

### 12.1. Каталог

```json
[{ "code": "regions", "name": "Субъекты РФ", "source": "service", "itemsCount": 89 },
 { "code": "work-types", "name": "Виды работ", "source": "domain", "itemsCount": 4 },
 { "code": "land-categories", "name": "Категории земель", "source": "xsd", "itemsCount": 7 }]
```

| Источник | Что | Меняется |
|---|---|---|
| `service` | `regions`, `oktmo`, `units`, `tep-catalog` — таблица справочников | правкой данных |
| `domain` | `work-types`, `object-kinds` — перечисления домена | релизом |
| `xsd` | `land-categories`, `transport-infrastructure`, `document-types`, `participant-roles`, `nrs-positions`, `financing-sources`, `normative-documents` и прочие перечисления схемы версии — из `xs:enumeration` | загрузкой новой схемы |

### 12.2. Значения

```json
[{ "code": "65701000", "name": "город Екатеринбург", "parentCode": "66", "sortOrder": 1 }]
```

`ETag` — хеш состава значений (`private, max-age=0, must-revalidate`), `If-None-Match` → **304**
без тела. Для `xsd`-словарей версия важна: `GET /dictionaries/land-categories?schemaCode=01.07`
отдаёт значения именно этой редакции; без `schemaCode` берутся значения редакции по умолчанию,
а если их нет — всё, что наполнено (пустой список хуже устаревшего). Загрузка новой схемы меняет состав значений и `ETag`.

Пустой набор значений (в том числе у только что загруженной схемы, чьи словари ещё не синхронизированы)
→ **404** `NOT_FOUND`, а не пустой массив.

Коды в каталоге: `service` — `regions, oktmo, units, tep-catalog`; `domain` — `work-types, object-kinds`;
`xsd` — `land-categories, transport-infrastructure, document-types, participant-roles, nrs-positions,
financing-sources, normative-documents` (только те, что реально наполнены схемой версии).

`GET /dictionaries/regions|oktmo|units|tep-catalog` — сокращённый вид
`[{ "code": "66", "name": "Свердловская область", "parentCode": null }]` (без `sortOrder`, **без `ETag`**),
фильтры `q` и родитель (`region` для ОКТМО, `objectKind` для ТЭП).

---

## 13. Служебные эндпоинты и заглушки

| Метод | Путь | Описание |
|---|---|---|
| GET | `/api/health` | диагностика, всегда **200**, без обращения к БД, версия API не требуется |
| GET | `/api/v1/system/info` | поддерживаемые версии API и версия сборки |
| GET | `/openapi/v1.json` | спецификация OpenAPI (по документу на версию) |
| GET | `/scalar/v1` | интерактивная документация |

`/api/health` →

```json
{ "status": "ok", "mode": "api", "environment": "Production", "database": "Postgres",
  "version": "1.0.0+a3f9c21", "machine": "api-7c9f", "timeUtc": "2026-10-24T09:00:00Z" }
```

`version` — семантическая версия + короткий git sha (`AssemblyInformationalVersion`), по ней видно,
какая сборка отвечает. `mode` — `api` (в заглушках не используется).

`/api/v1/system/info` →

```json
{ "apiVersions": ["1.0"], "appVersion": "1.0.0+a3f9c21", "environment": "Production", "requestedVersion": "1.0" }
```

### 13.1. Заглушки `/api/v1/mocks/*`

Подключаются только при `Mock:Enabled = true` (dev). Иначе контроллеры моков не регистрируются вовсе
(`MocksExcludedProvider`), и маршруты дают **404** — не 403: наличие заглушек не раскрывается.

| Путь | Что отдаёт |
|---|---|
| `/mocks/documents`, `/{id}`, `/{id}/sections`, `/{id}/completion`, `/{id}/versions`, `/{id}/imports`, `/{id}/xml`, `/{id}/checks` | демо-документ в четырёх статусах |
| `/mocks/documents/{id}/participants` | участники |
| `/mocks/projects`, `/{id}`, `/{id}/documents` | проекты |
| `/mocks/schema-versions`, `/{code}/fields`, `/{code}/form-manifest` | схема 01.07 |
| `/mocks/dictionaries/regions`, `/oktmo`, `/units`, `/tep-catalog` | справочники |
| `/mocks/invitations` | приглашения |
| `/mocks/admin/audit`, `/mocks/admin/errors` | аудит и журнал ошибок |

Заглушки `AllowAnonymous` и отдают фиксированные данные; рабочие ручки перечислены в §1–§11.

---

## 14. Справочник кодов ошибок и HTTP-статусов

HTTP-статус выводится из `code` в одном месте (`ResultMapping.StatusFor`). Таблица ниже — полное
соответствие; код, которого в ней нет, даёт **400**:

| HTTP | Коды |
|---|---|
| **400** | `REQUIRED`, `TOO_LONG`, `INVALID_FORMAT`, `VALIDATION`, `VALIDATION_FAILED`, `PASSWORD_TOO_WEAK`, `ANTIFORGERY_TOKEN_INVALID`, `SECTION_NOT_FOUND`, `SECTION_REQUIRED`, `SECTION_DUPLICATE`, `PARTICIPANT_NRS_FORMAT`, `PARTICIPANT_PARTY_REQUIRED`, `ORGANIZATION_MISMATCH`, `PROJECT_MEMBER_REQUIRED`, `LAST_SERVICE_ADMIN_REQUIRED`, `XML_GENERATION_FAILED`, `INVITE_TOO_MANY_ATTEMPTS`, все `RESET_*`, а также ошибки валидации DTO (`errors` по полям) |
| **401** | `INVALID_CREDENTIALS`, `USER_INACTIVE`; отсутствие/просрочка cookie |
| **403** | `FORBIDDEN` — роль не позволяет, пользователь без организации |
| **404** | `NOT_FOUND` — объекта нет **или** он чужой организации |
| **409** | `EMAIL_DUPLICATE`, `REFERENCE_IN_USE`, `MEMBER_ALREADY_EXISTS`, `ORGANIZATION_INACTIVE`, `LAST_ORG_ADMIN_REQUIRED`, `PROJECT_ARCHIVED`, `PROJECT_HAS_DOCUMENTS`, `DOCUMENT_ARCHIVED`, `DOCUMENT_NOT_EDITABLE`, `DOCUMENT_NOT_VERIFIED`, `DOCUMENT_TITLE_DUPLICATE`, `DOCUMENT_SCHEMA_IMMUTABLE`, `SCHEMA_IN_USE`, `SCHEMA_IMMUTABLE`, `SCHEMA_AMBIGUOUS`, `PARTICIPANT_DUPLICATE_GIP`, `STALE_VERSION`, `FORCE_REQUIRED`, `ATTACHMENT_LIMIT`, `INVITATION_EXPIRED`, `INVITATION_ALREADY_HANDLED` |
| **413** | `FILE_TOO_LARGE` — вложение > 20 МБ, импорт > 10 МБ (предел запроса 11 МБ) |
| **415** | `FILE_TYPE_NOT_ALLOWED` — тип вложения |
| **422** | `SCHEMA_NOT_FOUND`, `SCHEMA_INACTIVE`, `SCHEMA_MISMATCH`, `SCHEMA_VERSION_INACTIVE`, `IMPORT_UNKNOWN_VERSION`, `SCHEMA_COMPILE_FAILED` (в том числе файл схемы не `.xsd`, пуст или больше 16 МБ), `SCHEMA_NO_XSD`, `SCHEMA_MULTIPLE_ROOTS`, `SCHEMA_XSL_INVALID`, `MANIFEST_NOT_FOUND`, `MANIFEST_INVALID`, `ZIP_UNSAFE_PATH`, `INVALID_XML`, `IMPORT_PARSE_FAILED`, `INVITE_CODE_INVALID`, `INVITE_CODE_EXPIRED`, `INVITE_CODE_MISSING` |
| **429** | `TOO_MANY_REQUESTS`, `RESET_TOO_MANY_REQUESTS` + заголовок `Retry-After` |
| **503** | `STORAGE_UNAVAILABLE` — Redis или файловое хранилище недоступны |
| **500** | необработанное исключение: `traceId` в теле, стек — только в Development |

Всё, чего нет в списках выше, попадает в **400** («Некорректный запрос») — в том числе все `RESET_*`
(сброс пароля) и `PASSWORD_TOO_WEAK`. Замечания проверки (`DocumentIssueCodes`) — не ошибки API:
приходят внутри **200** в `errors[]` (§5.3), как и `PARTIAL_CHECK`. Коды `IMPORT_PARTIAL`,
`IMPORT_PARSE_FAILED`, `MANIFEST_NOT_FOUND`, `MANIFEST_INVALID`, `ZIP_UNSAFE_PATH`, `SCHEMA_MULTIPLE_ROOTS`,
`SCHEMA_XSL_INVALID` объявлены в справочнике, но в текущих сценариях не выставляются: импорт отвечает
`INVALID_XML`, загрузка схемы — `SCHEMA_COMPILE_FAILED`. `SCHEMA_NO_XSD` приходит от ручек админки
(`compile`, `catalog`, `files`, `manifest/diff`), когда у версии нет загруженной схемы.

Титулы ответов: 400 «Некорректный запрос», 401 «Требуется вход», 403 «Недостаточно прав»,
404 «Не найдено», 409 «Конфликт состояния», 413 «Файл слишком большой», 415 «Тип файла не поддерживается»,
422 «Запрос не может быть выполнен», 429 «Слишком много запросов», 503 «Сервис временно недоступен».

---

## 15. Конфигурация и fail-fast в Production

### 15.1. Окружение

| Ключ | Development | Production |
|---|---|---|
| `Database:Provider` | `Postgres` | `Postgres` — единственный поддерживаемый, иначе старт падает |
| `ConnectionStrings:Postgres` | `Host=localhost;Port=5432;Database=memorandum;…` | обязательна (`ConnectionStrings__Postgres`) |
| `Mock:Enabled` | `true` — заглушки включены | `true` запрещён, приложение не стартует |
| `AllowedHosts` | `*` допустим | обязателен список доменов, `*` запрещён |
| `OpenApi:Enabled` | включено | по умолчанию выключено, включается флагом с предупреждением в лог |
| `Proxy:TrustedNetworks` | по умолчанию `172.16.0.0/12` | обязателен явный CIDR (`Proxy__TrustedNetworks__0`) |
| `Smtp:Host`, `Smtp:From` | не обязательны: письма печатаются в лог | обязательны, иначе старт падает |
| `Smtp:Port` | — | 587 + STARTTLS; **465 запрещён** (неявный TLS `SmtpClient` не умеет) |
| `PasswordReset:CodePepper`, `Invitations:CodePepper` | `dev-pepper-change-me` | обязательны: соль для хеша кодов |
| `Redis:Configuration` | `localhost:6379` | `redis:6379,password=…` |
| `Seed:Enabled` / `ApplyOnStartup` | `true` — демо-данные на старте | не выполняется |
| `Cors:AllowedOrigins` | `http://localhost:5173;http://127.0.0.1:5173` | не используется (один origin за nginx) |

Проверки прода выполняются **до** сборки контейнера и покрыты `EnvironmentGuardsTests`:
приложение не поднимется с dev-настройками.

### 15.2. Порядок middleware

```
UseForwardedHeaders → UseRouting → UseRateLimiter → UseAuthentication
→ UseAuthorization → UseAntiforgery → UseApiExceptionHandler → UseStatusCodePages
```

Forward-заголовки раньше всего: rate limiterу нужен реальный IP. Антифоржери — после
аутентификации, иначе cookie привязана не к тому принципалу.

---

## 16. Матрица доступа по ролям

`SA` — администратор сервиса (`isServiceAdmin`), `OA` — `OrgAdmin`, `ED` — `Editor`, `VW` — `Viewer`.

| Группа | SA | OA | ED | VW |
|---|---|---|---|---|
| `/me`, `/auth/csrf`, `/auth/logout` | да | да | да | да |
| `/auth/invite-code` | — | да | 403 | 403 |
| `/organizations/current` (чтение), `/members` (чтение) | да | да | да | да |
| `PATCH /organizations/current`, `PATCH …/members/{userId}`, `DELETE …/members/{userId}` | — | да | 403 | 403 |
| `/projects` (чтение), `/documents` (чтение), `/dictionaries*` | да | да | да | да |
| `POST/PATCH/DELETE /projects*`, участники проекта | — | да | да | 403 |
| `POST /projects/{id}/documents`, `PUT …/sections/{section}`, `PATCH …/object`, участники документа | — | да | да | 403 |
| версии документа (создание, восстановление), архив, удаление | — | да | да | 403 |
| `POST /documents/{id}/validate`, `…/sections/{section}/validate` | — | да | да | 403 |
| `POST /documents/{id}/xml` | — | да | да | 403 |
| `GET /documents/{id}/xml*` | да | да | да | да |
| `GET /documents/{id}/preview*` | да | да | да | да |
| вложения: `POST`, `DELETE` | — | да | да | 403 |
| вложения: `GET` | да | да | да | да |
| `/document-kinds`, `/schema-versions*`, `/dictionaries*` | да | да | да | да |
| `/admin/schema-versions*` (загрузка, правка, удаление, компиляция, каталог, файлы, дифф) | да | 403 | 403 | 403 |
| `/admin/documents`, `/admin/organizations`, `/admin/users`, `/admin/audit`, `/admin/errors` | да | 403 | 403 | 403 |
| `PATCH /admin/users/{userId}` (блокировка учётной записи) | да | 403 | 403 | 403 |

Изоляция сохраняется всегда: всё под `/documents/{id}` ограничено организацией; чужой документ → **404**.

---

## 17. Модель данных и миграции

### 17.1. Таблицы

| Таблица | Назначение | Ключевое |
|---|---|---|
| `users`, `credentials`, `organizations`, `organization_memberships` | доступ и участие | участие: организация + роль + должность + `is_active` |
| `organization_invitations` | приглашения в организацию | роль, срок, отметка использования; сам код в базе не хранится |
| `projects`, `project_members` | проекты и доступ к ним | проект: снимок объекта, `is_archived` |
| `documents` | документ | `schema_version_id`, `kind` (код вида, фиксируется при создании), `status`, `data_json` (jsonb по разделам), `data_version`, `verified_data_version`, снимок объекта, `deleted_at` |
| `document_participants` | участники документа | `kind`, `party_type`, порядок; ГИП один |
| `document_versions` | снапшоты | номер, автор, комментарий, `is_auto`, статус |
| `document_checks` | история проверок (append-only) | `ok`, `error_count`, `warning_count`, `issues_json`, `contours`, `data_version`, `schema_version_id` |
| `xml_artifacts` | выгрузки XML | `check_id`, `content`, `sha256`, `schema_code`, `serializer_version`, `data_version`; уникален `(document_id, sha256)` |
| `attachments` | файлы документа | `section`, `field_id`, `row_index`, `sha256`, `storage_key`; уникален `(document_id, sha256)` |
| `document_imports` | импорты | файл, распознанная схема, статус, `warnings_json` |
| `schema_versions` | версии схем | `kind` (код вида), `kind_title` (название вида), `code` (уникален вместе с `kind` — `ux_schema_versions_kind_code`), `title`, `effective_from`, `published_at`, `is_active`, `is_default` (одна на вид — `ux_schema_versions_kind_default`), `sha256`, `manifest_sha256`, `entry_point`, `target_namespace`, `compile_message`, `compiled_at`, `registry_code`, `effective_to`, `is_public`, `manifest_version` |
| `schema_sections` | разделы формы версии | ключ `(schema_version_id, code)`, `title`, `sort_order` |
| `schema_fields`, `schema_files`, `schema_package_files` | каталог полей и файлы схемы | поле: `field_id`, `section`, `kind`, `xml_path`, `sort_order`, `rules`, `min/max/max_length` |
| `dictionaries` | справочники | `kind`, `code`, `version` (`service` или код схемы), `reference_code` |
| `audit_entries`, `app_errors`, `data_protection_keys` | аудит, журнал ошибок, ключи | — |

### 17.2. Миграции (20 штук, применяются на старте)

| Миграция | Что делает |
|---|---|
| `InitialCreate` | `users`, `credentials`, `organizations`, membership, ключи |
| `DataProtectionKeys` | ключи Data Protection в БД |
| `Projects` | проекты и участники |
| `DocumentsAndInvitations` | документы, версии, импорты, схемы, приглашения |
| `DocumentsAndSchemas` | разделы схем, файлы схемы |
| `DomainModelsFromSpec` | `document_checks`, `xml_artifacts`, `attachments`, `document_participants`, `dictionaries`; снятие старых колонок |
| `CheckXmlText` | `issues_json` текстом/jsonb |
| `XmlArtifactContent` | `xml_artifacts.content` |
| `SchemaManifestHash` | `schema_versions.manifest_sha256` |
| `SchemaReferenceDictionaries` | `dictionaries.reference_code`, уникальный индекс |
| `DictionaryVersionWidth` | ширина `dictionaries.version` |
| `DictionaryReferenceVersionIndex` | `ux_dictionaries_kind_code`, `ux_dictionaries_reference_code_code` |
| `ValidationContours` | `min_value`, `max_value`, `max_length`, `rules` у полей; `data_version`, `verified_data_version`, `contours` |
| `XmlArtifactVersioning` | `serializer_version`, `data_version`, `schema_code`, `schema_version_id`; `ux_xml_artifacts_document_id_sha256` |
| `DocumentAttachments` | таблица `attachments` + индексы |
| `SchemaRegistryAndCatalog` | `registry_code`, `effective_to`, `is_public`, `manifest_version` |
| `SchemaVersionKind` | `kind` у `schema_versions` и `documents`; уникальные индексы `ux_schema_versions_kind_code`, `ux_schema_versions_kind_default`, индекс `ix_documents_kind_status` |
| `SchemaSections` | таблица `schema_sections`: разделы формы версии |
| `SchemaKindAsText` | `kind` — строка, а не перечисление; `schema_versions.kind_title` |

Все миграции аддитивные либо удаляют неиспользуемые колонки; данные документов не переписываются.
Применяются автоматически при старте (`ApplyMigrationsAsync`), затем в Development — сиды
(набор `infra/seed-data.json`: организации, пользователи, проекты, документы, версии `01.05` (неактивна),
`01.06`, `01.07` (по умолчанию)).

---

## 18. Приложение: ограничения и особенности

Раздел перечисляет, чего в API нет и какие особенности нужно учитывать. Остальные разделы документа
описывают действующее поведение сервера.

### 18.1. Ограничения текущей реализации

| # | Ограничение | Следствие |
|---|---|---|
| 1 | `DELETE /documents/{id}/participants/{kind}` возвращает **200** + список участников документа, а `DELETE /documents/{id}/attachments/{attachmentId}` — **204** без тела | у двух удалений одного документа разные формы ответа |
| 2 | Нет `POST /documents/{id}/preview.pdf` | PDF-предпросмотра нет, только JSON и HTML |
| 3 | Нет `GET /documents/{id}/imports` и `/imports/{id}/original` | историю импортов и исходный файл через API не получить |
| 4 | Нет `If-Match`/`ETag` на документе и `Idempotency-Key` у создающих POST | параллельные правки перезаписывают друг друга без 409, повторный POST создаёт вторую запись |
| 5 | Политика `global` rate limit не привязана | общий лимит 300/мин не действует |
| 6 | Признак `isPublic` хранится и правится (`PATCH /admin/schema-versions/{code}`), но нигде не фильтрует: `GET /schema-versions`, `/dictionaries`, `/schema-versions/{code}/fields` отдают версию любой организации по коду | приватная редакция доступна всем, кто знает код; значение `isPublic` на выдачу не влияет |
| 7 | В карточке документа нет счётчиков замечаний по контурам (только `completion`) | число замечаний доступно лишь из `GET /documents/{id}/checks` |
| 8 | Схема — только XSD: XSL и `manifest.json` не загружаются | HTML-предпросмотр строится серверным шаблоном, а не XSL; подписи полей — из `xs:documentation` |
| 9 | Вид документа — только код и название; справочника видов с собственными правилами нет | права и разделы задаются версией схемы, а не видом |

### 18.2. Особенности, которые нужно учитывать

| # | Особенность | Как проявляется |
|---|---|---|
| 1 | `role` в `GET /me` и `POST /auth/login` — **число** (1/2/3), а в `GET /organizations/current/members` — **строка** `"OrgAdmin"` | один и тот же признак роли приходит в двух форматах в зависимости от ручки |
| 2 | `responsible` в карточке документа всегда `null` | `PATCH /documents/{id}` ответственного принимает, но прочитать его из карточки нельзя |
| 3 | `POST /documents/{id}/sections/{section}/validate` принимает только раздел, объявленный версией схемы (§10.4) | раздел вне структуры XSD не проверить и не заполнить |
| 4 | `severity` замечаний — `"Error"` / `"Warning"` с заглавной буквы | счётчики надёжнее брать из `counts {errors, warnings}`, а не считать фильтром по `severity` |
| 5 | Карточка документа и `GET /documents/{id}/participants` отдают участника разными наборами полей: в первом есть `order`, во втором — `id` и `organizationId` | для одной сущности нужны два описания либо объединённый тип |
| 6 | В строке списка документов есть только `author` (имя), поля `authorId` нет | фильтр `?authorId=` работает, но идентификатор автора для него взять из списка негде |
| 7 | Мягко удалённые документы (`DELETE /documents/{id}`) не возвращаются ни при каком `archived` | архив (`status = archived`) и удаление — разные состояния, параметр фильтра один |

### 18.3. Вне области API

| Что | Почему |
|---|---|
| Антивирусная проверка вложений | инфраструктурная задача; вместо неё запрещены исполняемые расширения |
| Автоматическое отслеживание новых схем Минстроя | требование ТЗ, выходит за рамки контракта API |
| 2-ФА | ТЗ не требует |
| Конвертация документа 01.06 → 01.07 | достаточно импорта с указанием версии; перенос данных — отдельная задача |
| Редактор XSD в браузере | вне задачи |
| Разделение liveness/readiness | одна проба `/api/health` обслуживает compose и nginx |

---

## 19. Правила эволюции контракта

| Правило | Формулировка |
|---|---|
| Только добавление | новые пути, новые **необязательные** поля в ответах, новые значения кодов — старые клиенты не ломаются |
| Существующие пути | не меняют смысл; расширение (как `contours` у `validate`) сохраняет работу старого вызова |
| Ломающие изменения | только через `/api/v2`; накопление несовместимых изменений — сигнал к v2, а не к правке v1 |
| Ответы | клиент обязан игнорировать неизвестные ключи; сервер не удаляет и не переименовывает поля в пределах v1 (кроме изменений, перечисленных в §18.2) |
| Коды ошибок | `code` стабилен: по нему клиент строит поведение, тексты `detail` могут меняться |
| Коды домена | `draft`, `has_errors`, `Construction`, `Gip`, `explanatory-note` — часть контракта: меняются только вместе с клиентом |
| Миграции | обратимая, без потери данных: новые колонки nullable или с `defaultValue`, новые таблицы отдельно |
| Флаги | новая функциональность, требующая внешней инфраструктуры (SMTP, PDF), включается конфигурацией и **не** блокирует старт вне Production |

---

## 20. Приложение: коды домена

| Перечисление | Значения | Где встречается |
|---|---|---|
| `DocumentStatus` | `draft`, `verified`, `has_errors`, `archived` | списки, карточка, версии |
| `OrganizationRole` | `OrgAdmin`, `Editor`, `Viewer` | `/me` (**число** — §18.2, п. 1), участники организации (строка) |
| `WorkType` | `Construction`, `Reconstruction`, `MajorRepair`, `Demolition` | проект, объект |
| `ObjectKind` | `Linear`, `Industrial`, `NonIndustrial` | проект, объект |
| `PartyType` | `Organization`, `Entrepreneur`, `Individual`, `Foreign` | участники документа |
| `DocumentParticipantKind` | `Customer`, `Designer`, `Gip`, `Gap`, `Nrs`, `Surveyor`, `Contractor` | участники документа |
| `DocumentSectionCode` | `object`, `participants`, `specialists`, `basis`, `tep`, `composition`, `normatives`, `surveys`, `climate`, `extra` — разделы пояснительной записки; у версии со своими разделами действуют коды из XSD (§10.4) | разделы документа, секции формы |
| `DocumentContour` | `fields`, `rules`, `xsd` | замечания проверки |
| `DocumentIssueSeverity` | `Error`, `Warning` (в JSON — с заглавной) | замечания проверки |
| `SchemaPackageFileKind` | `Xsd`, `Xsl`, `Other` (загружаемая схема — всегда `Xsd`) | детали версии схемы |
| `ImportStatus` | `Success`, `Partial`, `Failed` | импорт |
| `DocumentKind` | встроенные: `explanatory-note` (по умолчанию), `conclusion`, `assignment`; остальные — коды, загруженные схемой (§10.1) | документ, версия схемы, `/document-kinds` |
| `FieldKind` | `String`, `Text`, `Number`, `Date`, `Boolean`, `Reference`, `Table` | манифест полей |