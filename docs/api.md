# 02. REST API

Базовый путь `/api`, версия — **сегмент URL**: `/api/v1/...`. Формат — JSON, UTF-8. Общие соглашения:

- **Версия API:** `/api/v1/system/info`. Несуществующий сегмент (`/api/v9/...`) не маршрутизируется → **404** + `ProblemDetails`; путь без сегмента (`/api/system/info`) — тоже 404. В ответе приходит `api-supported-versions: 1.0`.
- **Заголовок `X-Api-Version` не используется** и игнорируется: healthcheck, мониторинг и старые клиенты со своим заголовком получают обычный ответ, а не 400.
- **Нейтральные эндпоинты** (`/api/health`) помечены `[ApiVersionNeutral]` — у них нет сегмента версии, они одинаковы для всех версий.
- **Кэширование:** версия в URL — часть ключа кэша nginx/CDN, поэтому ответы разных версий не пересекаются.
- **Документация:** OpenAPI публикуется по документу на версию — `/openapi/v1.json`; Scalar — `/scalar/v1`.
- **Ошибки:** любой ответ без тела (400/404) и любое необработанное исключение (500) отдаются как `application/problem+json` с `traceId`.

- **Auth:** cookie-сессия (`HttpOnly`, `Secure`, `SameSite=Lax`) + antiforgery-заголовок `X-XSRF-TOKEN` для мутаций.
- **Роли:** `SA` = service_admin, `OA` = org_admin, `ED` = editor, `VW` = viewer.
- **Изоляция:** всё ниже `/projects`, `/documents` неявно ограничено `org_id` пользователя. Чужой объект → **404** (не 403, чтобы не палить существование).
- **Валидация:** `ProblemDetails` + массив `errors[]` по полям (`application/problem+json`).
- **Пагинация:** `?page=1&pageSize=20&sort=-updatedAt`, ответ `{ items, total, page, pageSize }`.
- **Конкурентность:** документ отдаёт `ETag: "<xmin>"`; мутации документа требуют `If-Match` → `412` при несовпадении, `409` если нужен force.
- **Идемпотентность:** создающие POST принимают `Idempotency-Key`.

### Rate limiting

Встроенный `AddRateLimiter`, фиксированное окно по IP (после восстановления реального адреса из
`X-Forwarded-For`). Политики: `auth` — `POST /auth/register` и `POST /auth/login`, `global` — остальное API.
Ответ при превышении — **429** `application/problem+json` с `code: TOO_MANY_REQUESTS` и заголовком `Retry-After`.
Параметры в конфигурации: `RateLimit:AuthPermitLimit` (10), `RateLimit:AuthWindowSeconds` (60),
`RateLimit:GlobalPermitLimit` (300), `RateLimit:GlobalWindowSeconds` (60).

Счётчики живут в памяти процесса: на нескольких репликах лимит действует на каждую отдельно,
для общего счётчика нужен Redis. Lockout учётной записи (счётчик неудач в БД) пока не реализован.

## Окружение и флаги

| Что | Development | Production |
|---|---|---|
| `Database:Provider` | `Sqlite` | только `Postgres` — иначе приложение не стартует |
| `ConnectionStrings:Postgres` | не требуется | обязательна, иначе приложение не стартует |
| `Mock:Enabled` | `true` — заглушки `/mock/api/...` включены | `true` запрещён — приложение не стартует |
| `AllowedHosts` | допускается `*` | обязателен список доменов; `*` запрещён |
| `OpenApi:Enabled` | включено всегда | по умолчанию выключено, включается флагом (в лог пишется предупреждение) |
| `Proxy:TrustedNetworks` | не задаётся; по умолчанию `172.16.0.0/12` (пул docker) | обязателен явный CIDR — `Proxy__TrustedNetworks__0=172.28.0.0/16`, иначе приложение не стартует |
| `ConnectionStrings:Sqlite` | `Data Source=app.db` | не используется |
| `ConnectionStrings:Postgres` | не требуется | обязательна |

Проверки прод-конфигурации выполняются на старте (fail-fast) и покрыты тестами
`EnvironmentGuardsTests` — приложение не поднимется с dev-настройками.

**Доверие к прокси.** `X-Forwarded-For`/`X-Forwarded-Proto` принимаются только от адресов из
`Proxy:TrustedNetworks` — это docker-сеть, где живёт nginx. Раньше список доверенных сетей
очищался полностью, то есть заголовки принимались от кого угодно; теперь подменить реальный IP
снаружи нельзя. При изменении подсети в `docker-compose.prod.yml` (блок `networks.default.ipam`)
нужно поправить и `Proxy__TrustedNetworks__0` в сервисе `api`.

**CORS** настроен только для Development (`http://localhost:5173`), чтобы фронтендер мог ходить
на API напрямую, минуя Vite-прокси. В Production CORS не включается: фронт и API отдаёт один
nginx с одного origin.

## 1. Аутентификация и профиль

> Разделы 1–9 описывают **целевой контракт** и ещё не реализованы. Работает сейчас только
> служебная часть — см. §10.

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| POST | `/auth/register` | — | `{email, password, fullName, orgName?}` → создаёт пользователя (и организацию, где он `OA`) |
| POST | `/auth/login` | — | `{email, password}` → 200 + cookie; 401; 429 при брутфорсе |
| POST | `/auth/logout` | ☑ | гасит cookie |
| POST | `/auth/forgot-password` | — | `{email}` → всегда 204 (без раскрытия) |
| POST | `/auth/reset-password` | — | `{token, newPassword}` |
| GET | `/me` | ☑ | `{id, email, fullName, position, role, org:{id,name}}` |
| PATCH | `/me` | ☑ | ФИО, должность, телефон |
| POST | `/me/password` | ☑ | `{currentPassword, newPassword}` |

## 2. Организации и сотрудники

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/organizations/current` | ☑ | своя организация (реквизиты: ИНН, КПП, ОГРН, адрес) |
| PATCH | `/organizations/current` | OA, SA | редактирование реквизитов |
| GET | `/organizations` | SA | список всех организаций (пагинация, поиск) |
| POST | `/organizations` | SA, ☑ | создать организацию |
| PATCH | `/organizations/{id}` | SA | реквизиты / деактивация |
| GET | `/organizations/current/members` | OA, ED(read) | сотрудники: `{id, fullName, email, role, isActive, lastLoginAt}` |
| POST | `/organizations/current/members` | OA | добавить существующего пользователя / пригласить |
| PATCH | `/organizations/current/members/{userId}` | OA | сменить роль, заблокировать |
| DELETE | `/organizations/current/members/{userId}` | OA | убрать из организации (`org_id = null`) |
| GET | `/invitations` | OA | список приглашений (pending) |
| POST | `/invitations` | OA | `{email, role}` → 201 + token-ссылка |
| POST | `/invitations/{token}/accept` | — | регистрация по приглашению |
| DELETE | `/invitations/{id}` | OA | отозвать |

## 3. Справочники и схемы

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/dictionaries` | ☑ | каталог словарей: `[{code, name, source, itemsCount}]`; `source` — `service`, `domain` или `xsd` |
| GET | `/dictionaries/{code}?schemaCode=` | ☑ | значения словаря `[{code, name, parentCode, sortOrder}]`; `ETag` — хеш состава, `If-None-Match` → **304**, 404 — словаря нет |
| GET | `/dictionaries/regions` | ☑ | субъекты РФ `[{code,name}]` |
| GET | `/dictionaries/oktmo?q=&region=` | ☑ | автокомплит ОКТМО (limit 20) |
| GET | `/dictionaries/units` | ☑ | единицы измерения |
| GET | `/dictionaries/tep-catalog?objectKind=` | ☑ | типовые ТЭП для подсказки |
| GET | `/schema-versions` | ☑ | активные версии: `[{code:'01.07', title, effectiveFrom, isDefault}]` |
| GET | `/schema-versions/{code}/form-manifest` | ☑ | **manifest полей**: `{schemaCode, schemaTitle, version, manifestSha256, sections:[{code, title, order, fields[]}], fields:[{fieldId, section, label, kind, required, dictionary, format, hint, group, xmlPath, sortOrder}]}`; `ETag: "<manifestSha256>"`, `If-None-Match` → **304**, 404 — версии нет |
| GET | `/schema-versions/{code}` | SA | детали версии + список файлов комплекта |
| POST | `/admin/schema-versions` | SA + CSRF | `multipart: zip + {code, title, effectiveFrom, isActive, isDefault}` → распаковка, sha256, компиляция `XmlSchemaSet` с `XmlResolver=null`, каталог полей из `manifest.json`; 201 новая версия, 200 — комплект нескомпилированной версии заполнен/заменён; 409 `SCHEMA_IN_USE` для опубликованной; 422 `SCHEMA_MISMATCH` (`schemaCode` ≠ `code`), `MANIFEST_NOT_FOUND`, `MANIFEST_INVALID`, ошибка компиляции. Ответ несёт `warnings[]` — что из манифеста не сохранено |
| PATCH | `/admin/schema-versions/{code}` | SA | `isActive`, `isDefault`, даты |
| DELETE | `/admin/schema-versions/{code}` | SA | запрещено, если есть документы |

**Словари.** Каталог `GET /dictionaries` собирает три источника: `service` — общие
справочники сервиса (`regions`, `oktmo`, `units`, `tep-catalog`), `domain` — перечисления
домена (`work-types`, `object-kinds`), `xsd` — значения, которые приносит комплект схемы
(`land-categories`, `transport-infrastructure`, `document-types`, `participant-roles`,
`nrs-positions`, `financing-sources`, `normative-documents`).

```json
[{ "code": "regions", "name": "Субъекты РФ", "source": "service", "itemsCount": 89 },
 { "code": "work-types", "name": "Виды работ", "source": "domain", "itemsCount": 4 },
 { "code": "land-categories", "name": "Категории земель", "source": "xsd", "itemsCount": 7 }]
```

Значения `xsd`-словарей наполняются компиляцией комплекта из `xs:enumeration` (подпись —
из `xs:documentation`/`xs:appinfo`) и вручную не правятся: код словаря берётся из поля
манифеста (`dictionary`), иначе из раздела. Они привязаны к версии схемы — у 01.06 и
01.07 значения расходятся, поэтому `GET /dictionaries/{code}?schemaCode=01.07` возвращает
список именно этой редакции; без `schemaCode` — редакции по умолчанию. Перезагрузка
комплекта меняет состав значений и, значит, `ETag`.

**Комплект схемы.** Архив `zip` содержит XSD, XSL и `manifest.json` в корне (ровно один);
корневой XSD — файл, на который не ссылаются другие XSD (`xs:import`/`xs:include`), остальные
файлы должны быть доступны по `schemaLocation` внутри архива. Набор компилируется без сети:
`XmlResolver = null`, внешние ссылки — ошибка.

```json
{
  "schemaCode": "01.07",
  "version": 3,
  "generatedAt": "2026-03-11T00:00:00Z",
  "fields": [
    { "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number",
      "required": true, "sortOrder": 1, "format": "digits", "group": "Показатели",
      "hint": "кв. м", "dictionary": null, "xmlPath": "/Документ/ТЭП/Площадь",
      "min": 1, "max": 1000000, "maxLength": null,
      "rules": [{ "when": "object.objectKind == 'Linear'", "required": true,
                  "message": "Для линейных объектов площадь обязательна" }] }
  ]
}
```

Массив полей без обёртки принимается как сокращённая форма (старые комплекты).
`schemaCode` обязан совпадать с `code` загрузки, иначе 422 `SCHEMA_MISMATCH`; `fieldId`
уникален внутри манифеста, иначе `MANIFEST_INVALID` со списком дублей; `kind` — из
`String`, `Text`, `Number`, `Date`, `Boolean`, `Reference`, `Table`; `format` длиннее 50
символов не сохраняется и попадает в `warnings[]`.
`section` — код раздела документа (`object`, `participants`, `specialists`, `basis`, `tep`,
`composition`, `normatives`, `surveys`, `climate`, `extra`), подписи и порядок разделов
считает сервер; `sortOrder` не задан — порядок в файле.
`rules[].when` — условие вида `object.objectKind == 'Linear'` (`==`, `!=`, строка, число):
при выполненном условии поле обязательно. `min`/`max`/`maxLength` — границы значения,
их проверяет контур `fields`; правило без условия при приёме не сохраняется (warning).
Комплект неизменяем после публикации: повторная загрузка допустима, пока версия не
скомпилирована и по ней нет документов, дальше — новая версия схемы.
Ответ: `{code, title, effectiveFrom, publishedAt, isActive, isDefault, sha256, entryPoint,
targetNamespace, compileMessage, compiledAt, files[], fieldCount, warnings[]}`. `sha256`
комплекта и `manifestSha256` каталога хранятся отдельно: первый — отпечаток архива,
второй — `ETag` манифеста.

## 4. Проекты

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/projects?q=&archived=&responsibleId=&page=` | ☑ | список проектов организации |
| POST | `/projects` | OA, ED | `{name, objectName, objectKind, addressText, workType, responsibleUserId?, code?}` |
| GET | `/projects/{id}` | ☑ | карточка + счётчики документов |
| PATCH | `/projects/{id}` | OA, ED | правка полей |
| DELETE | `/projects/{id}` | OA | 409 если есть документы (только архив) |
| POST | `/projects/{id}/archive` \| `/unarchive` | OA, ED | архив проекта |

## 5. Документы (пояснительные записки)

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/documents?q=&projectId=&status=&schemaCode=&authorId=&archived=&sort=&page=` | ☑ | единый список + фильтры ТЗ §5.16 |
| POST | `/projects/{projectId}/documents` | OA, ED | `{title, schemaCode}` → 201, `data={}`, статус `draft` |
| GET | `/documents/{id}` | ☑ | `{id, title, status, schemaCode, data, completion, updatedAt, dataVersion, verifiedDataVersion}` + `ETag`; `canDownloadXml` — `verified` и `verifiedDataVersion == dataVersion` |
| PATCH | `/documents/{id}` | OA, ED | заголовок, ответственный (метаданные) |
| DELETE | `/documents/{id}` | OA | soft-delete/архив |
| **PATCH** | **`/documents/{id}/sections/{section}`** | OA, ED | **автосохранение**: `{payload}` для одной секции (`object`, `participants`, `specialists`, `basis`, `tep`, `composition`, `normatives`, `surveys`, `climate`, `extra`). `If-Match` → 412/409 |
| POST | `/documents/{id}/archive` \| `/unarchive` | OA, ED | архив/восстановление |
| GET | `/documents/{id}/completion` | ☑ | прогресс по секциям `{section:{filled,total,required}}` |

## 6. Проверка, XML, предпросмотр

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| POST | `/documents/{id}/validate` | OA, ED + CSRF | три контура: `fields` (обязательность, формат, тип, диапазон, длина), `rules` (условия, связи, словари, суммы, взаимоисключения), `xsd` (собранный XML против XSD комплекта). Тело необязательно: `{contours:["fields","rules","xsd"], section:null, force:false}`; без тела — все контуры. Ответ **200**: `{ok, checkedAt, schemaCode, status, dataVersion, contours[], errors:[{contour, code, severity, section, fieldId, xmlPath, message}], counts:{errors,warnings}}`. Порядок замечаний: `fields`, `rules`, `xsd`. Меняет статус: `verified` / `has_errors`; пишет `checks`. Правка содержимого возвращает `draft`. Архив — 409 `DOCUMENT_ARCHIVED` |
| POST | `/documents/{id}/sections/{section}/validate` | OA, ED + CSRF | проверка одного раздела: контуры `fields`+`rules`, XSD не запускается, тело как у полной проверки. Ответ тот же; документ целиком не подтверждается — выгрузка XML остаётся закрытой |
| GET | `/documents/{id}/checks?limit=10` | ☑ | история проверок |
| POST | `/documents/{id}/xml` | OA, ED + CSRF | сохранить артефакт по XML проверки → 200 `{id, checkId, fileName, sha256, sizeBytes, generatedAt}`; повтор с тем же содержимым возвращает прежний артефакт; 409 `DOCUMENT_NOT_VERIFIED`, если документ не `verified` |
| **GET** | **`/documents/{id}/xml`** | ☑ | `application/xml`, `Content-Disposition: attachment`; отдаётся последний сохранённый артефакт, 409 `DOCUMENT_NOT_VERIFIED`, если XML ещё не собирали |
| GET | `/documents/{id}/preview` | ☑ | JSON-модель предпросмотра: `{header, participants[], sections:[{code, title, filled, fields:[{fieldId, label, value, group, xmlPath}]}]}`; подписи — из каталога полей, пустые поля приходят с пустым `value`; отдаётся и для непроверенного документа |
| GET | `/documents/{id}/preview.html` | ☑ | `text/html; charset=utf-8`: XSL из комплекта по XML проверки, иначе серверный шаблон по каталогу полей; внешние ресурсы не подключаются, значения экранируются |

**Контуры проверки.** Замечание всегда несёт `contour` — по нему фронт выбирает иконку,
сортировку и кнопку «Перейти»: `fields`, `rules`, `xsd`.

| Контур | `code` | Когда |
|---|---|---|
| `fields` | `required_missing` | пустое обязательное поле (`required: true`) |
| `fields` | `format_invalid` | значение не соответствует `format` каталога (`digits`, `inn`, `snils`, `date`) |
| `fields` | `kind_invalid` | значение не соответствует типу поля (`Number`, `Date`, `Boolean`) |
| `fields` | `value_out_of_range` | число вне `min`/`max` манифеста |
| `fields` | `max_length` | строка длиннее `maxLength` манифеста |
| `rules` | `conditional_required` | не заполнено поле, обязательное по условию (`rules[].when` манифеста, ИНН для ЮЛ, адрес трассы для линейного объекта) |
| `rules` | `cross_field` | значения связанных полей не согласованы |
| `rules` | `dictionary_value` | значения нет в справочнике версии схемы |
| `rules` | `mutually_exclusive` | заполнены взаимоисключающие поля |
| `rules` | `sum_mismatch` | сумма строк таблицы не совпадает с итогом |
| `xsd` | `xsd_incomplete` / `xsd_unexpected` | отсутствует обязательный элемент или пришёл лишний |
| `xsd` | `xsd_pattern` / `xsd_enum` / `xsd_type` | значение не проходит ограничение, перечисление или тип |
| `xsd` | `xsd_order` | нарушен порядок элементов `xs:sequence` |
| `xsd` | `xsd_timeout` | схема не уложилась в 10 с |

Служебные: `PARTIAL_CHECK` (`Warning`) — у раздела или у схемы нет каталога полей;
`SCHEMA_UNAVAILABLE` — комплект не загружен или не компилируется.

Ошибка переводит документ в `has_errors` и запрещает выгрузку XML; предупреждения
выгрузку не блокируют. Если контур `fields` вернул ошибки, `xsd` не запускается:
собирать заведомо неполный XML нечего. XML собирается только когда ошибок нет: пути
берутся из `xmlPath` (`/Документ/ТЭП/Площадь`), корень и пространство имён — из
корневого XSD, **порядок элементов — из `xs:sequence`** скомпилированной схемы, числа
и флаги приводятся к виду, который принимает схема. Набор XSD компилируется один раз
на версию комплекта и кэшируется в процессе: проверка не пересобирает 587 КБ схемы.
Собранный XML сохраняется в проверке: артефакт собирается из него, а не из текущего
содержимого документа. Незнакомый `format` из каталога не проверяется — правило
появляется вместе со схемой. Типы `String`, `Text`, `Reference`, `Table` по типу
не проверяются. `xmlPath` заполняется у замечаний `fields` (из манифеста) и `xsd`
(адрес узла в собранном XML); `fieldId` в замечаниях `xsd` пуст.

## 7. Импорт

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| POST | `/projects/{projectId}/documents/import` | OA, ED | `multipart/form-data: file` (+ `title?`) → `{documentId, detectedSchema, importedFields, warnings:[{path, reason}], originalFileId}`. 415 неизвестная версия → понятное сообщение |
| GET | `/documents/{id}/imports` | ☑ | история импортов |
| GET | `/documents/{id}/imports/{importId}/original` | ☑ | скачать исходный XML «как есть» |

## 8. Версии документа

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/documents/{id}/versions` | ☑ | `[{number, createdAt, createdBy, comment, isAuto, status}]` |
| POST | `/documents/{id}/versions` | OA, ED | `{comment?}` → снапшот `data`, `number+1` |
| GET | `/documents/{id}/versions/{n}` | ☑ | снапшот: `{data, status, createdAt}` (read-only режим редактора) |
| POST | `/documents/{id}/versions/{n}/restore` | OA, ED | восстановить → авто-снапшот текущего + `data` из n |
| GET | `/documents/{id}/versions/diff?from=2&to=5` | ☑ | `[{fieldId, label, before, after}]` (плоский дифф по каталогу) |

## 9. Админка сервиса

| Метод | Путь | Роли | Описание |
|---|---|---|---|
| GET | `/admin/users?q=&orgId=&role=&isActive=` | SA (+OA: только своя орг.) | список пользователей |
| POST | `/admin/users` | SA | создать пользователя (без саморегистрации) |
| PATCH | `/admin/users/{id}` | SA, OA | роль, активность, сброс пароля |
| DELETE | `/admin/users/{id}` | SA | блокировка (не удаление) |
| GET | `/admin/organizations` | SA | список + счётчики (пользователи, проекты, документы) |
| GET | `/admin/documents?orgId=&status=&schemaCode=` | SA | документы без содержимого — только метаданные |
| GET | `/admin/errors?level=&from=&to=` | SA | технические ошибки (`app_errors`) |
| GET | `/admin/audit?entity=&entityId=&userId=` | SA, OA | журнал действий |
| GET | `/admin/stats` | SA | сводка: пользователи, документы по статусам, версии схем |

## 10. Служебные

| Метод | Путь | Описание |
|---|---|---|
| GET | `/api/health` | диагностика: окружение, провайдер БД, версия сборки (семантическая версия + короткий git sha, например `1.0.0+a3f9c21`), имя контейнера. Версия API не требуется (`[ApiVersionNeutral]`), всегда **200** |
| GET | `/api/v1/system/info` | поддерживаемые версии API и версия сборки |
| GET | `/openapi/v1.json` | спецификация OpenAPI, по документу на версию |
| GET | `/scalar/v1` | интерактивная документация (Scalar) |

`/api/health` отвечает всегда **200**, если процесс жив, и не обращается к БД: он проверяет
работоспособность самого сервиса, а не хранилища. Разделения liveness/readiness не будет —
одна проба обслуживает healthcheck'и compose и nginx.

## 11. Коды ответов (сводка)

| Код | Когда |
|---|---|
| 200/201/204 | успех |
| 400 | невалидный DTO (`errors[]` по полям) |
| 401 | нет/истекла cookie |
| 403 | роль не позволяет (для своего же ресурса) |
| 404 | нет ресурса **или чужой org** |
| 409 | конфликт состояния: XML не проверен, документ не в статусе, нужен force |
| 412 | `If-Match` устарел |
| 413/415/422 | слишком большой файл / неизвестная версия схемы / схема, комплект или манифест не принимаются (`SCHEMA_MISMATCH`, `MANIFEST_NOT_FOUND`, `MANIFEST_INVALID`) |
| 429 | rate limit (login, импорт) |
| 500 | ошибка → `app_errors` + `traceId` |
