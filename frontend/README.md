# Frontend — Memorandum

Клиентская часть веб-сервиса формирования, проверки, предпросмотра, версионирования, импорта и выгрузки раздела № 1 проектной документации «Пояснительная записка» в формате XML (XSD-схемы Минстроя России `01.06` и `01.07`).

---

## 1. Стек технологий

- **UI и типизация**: React 19, TypeScript 5.9 (`strict: true`, без `any`)
- **Сборка и маршрутизация**: Vite 8 (route-level code splitting через `React.lazy`), React Router v7 (`react-router-dom`)
- **Стилизация**: CSS Modules (`*.module.css`) на каждый компонент и экран + единые дизайн-токены Figma в `src/styles.css`
- **Тестирование**: Vitest 5, React Testing Library 16, `@testing-library/jest-dom`, `@testing-library/user-event`, `jsdom`

---

## 2. Команды запуска

Все команды выполняются из директории `frontend/` (либо с флагом `npm --prefix frontend ...`):

```bash
# Установка зависимостей
npm ci

# Локальный dev-сервер (http://localhost:5173, прокси /api -> http://localhost:5000)
npm run dev

# Автотесты (однократный прогон, используется в CI)
npm test

# Автотесты в режиме наблюдения
npm run test:watch

# Проверка типов TypeScript
npm run typecheck

# Продакшен-сборка (tsc -b && vite build -> dist/)
npm run build
```

---

## 3. Архитектура и структура каталогов

Код разделён на независимые слои: модульный HTTP/API-клиент (`src/api`), общие макеты (`src/components/layout`), изолированные экраны с собственными CSS-модулями (`src/pages`), вспомогательные утилиты (`src/utils`) и отдельную директорию автотестов (`tests/`).

```text
frontend/
├── index.html                        # HTML-шаблон, шрифт Inter, метаданные, reset <select>
├── package.json                      # Зависимости и npm-скрипты
├── tsconfig.app.json                 # Конфиг TS для src/ и tests/ (алиас @/* -> src/*)
├── tsconfig.node.json                # Конфиг TS для vite.config.ts и vitest.config.ts
├── vite.config.ts                    # Сборка Vite и dev-прокси на бэкенд
├── vitest.config.ts                  # Конфигурация Vitest (jsdom, tests/setup.ts)
├── public/
│   └── favicon.svg                   # Векторная иконка вкладки
├── src/
│   ├── main.tsx                      # Точка входа React DOM
│   ├── App.tsx                       # Корневой маршрутизатор с lazy-загрузкой страниц
│   ├── styles.css                    # Глобальные CSS-переменные палитры Figma и базовые стили
│   ├── types/
│   │   └── css.d.ts                  # Типизация импортов *.module.css
│   ├── utils/
│   │   └── format.ts                 # Форматирование дат и размеров файлов (ru-RU)
│   ├── api/                          # Модульный клиент REST API (/api/v1/*, без клиентских моков)
│   │   ├── client.ts                 # apiGet/apiGetText/apiMutate/apiDownloadFile, CSRF-ретрай, ProblemDetails
│   │   ├── auth.ts                   # Вход, регистрация, инвайты, смена пароля, кеш /me, нормализация ролей
│   │   ├── projects.ts               # CRUD проектов, справочник workType/objectKind
│   │   ├── documents.ts              # Документы, разделы, объект, участники, валидация, XML, превью, версии, вложения, импорт
│   │   ├── schemas.ts                # Версии XSD, form-manifest и справочники (с in-memory кешем)
│   │   ├── organization.ts           # Реквизиты организации и управление сотрудниками
│   │   ├── admin.ts                  # Админ-методы (пользователи, организации, документы, XML-схемы)
│   │   └── index.ts                  # Единая точка реэкспорта API
│   ├── components/layout/
│   │   ├── AppLayout/                # Макет публичной главной страницы
│   │   ├── Header/                   # Верхняя навигация лендинга
│   │   ├── AuthLayout/               # Split-макет экранов входа, регистрации и восстановления доступа
│   │   └── DashboardLayout/          # Рабочая область: сайдбар, мобильная шторка, auth-guard, Outlet context (useDashboardUser)
│   └── pages/
│       ├── HomePage/                 # / — лендинг
│       ├── LoginPage/                # /login — вход
│       ├── RegisterPage/             # /register — создание организации или регистрация по коду (?code=)
│       ├── ForgotPasswordPage/       # /forgot-password — запрос 6-значного кода смены пароля
│       ├── ResetPasswordPage/        # /reset-password, /change-password/:userId — подтверждение кода и новый пароль
│       ├── ProjectsPage/             # /projects — список проектов, поиск и фильтрация
│       ├── NewProjectPage/           # /projects/new — создание проекта
│       ├── DocumentsPage/            # /documents и /projects/:projectId/documents — список записок, фильтры, меню действий
│       ├── NewDocumentPage/          # /projects/:projectId/documents/new — создание записки с выбором XSD
│       ├── ImportDocumentPage/       # /projects/:projectId/documents/import — импорт XML (drag-and-drop, 415/422)
│       ├── DocumentEditorPage/       # /documents/:id/edit — редактор ПЗ (автосохранение 2s, вложенный JSON, CRC32-IEEE, 01.06/01.07)
│       │   ├── DocumentEditorPage.tsx
│       │   ├── ObjectFieldsBlock.tsx # Сведения об объекте, регион и ОКТМО с фильтрацией по parentCode
│       │   ├── ParticipantsBlock.tsx # Участники подготовки ПД (учёт различий 01.06/01.07)
│       │   ├── FieldRenderer.tsx     # Рендер полей, таблиц ТЭП/состава/нормативов, вложений
│       │   ├── editorData.ts         # Вложенная JSON-сериализация под серверный DocumentFields.TryGet
│       │   ├── standardSections.ts   # Стандартные поля разделов до компиляции XSD
│       │   └── crc32.ts              # Клиентский расчёт CRC32-IEEE 802.3
│       ├── DocumentCheckPage/        # /documents/:id/check — результаты проверки, переход к полю, выгрузка XML
│       ├── DocumentPreviewPage/      # /documents/:id/preview — изолированный HTML-предпросмотр (iframe sandbox="")
│       ├── DocumentVersionsPage/     # /documents/:id/versions — история версий, просмотр снимка, восстановление
│       ├── OrganizationPage/         # /organization — сотрудники, роли, генерация инвайт-кода
│       ├── AdminPage/                # /admin — администрирование (разбито на модульные вкладки)
│       │   ├── AdminPage.tsx
│       │   ├── AdminUsersTab.tsx
│       │   ├── AdminOrganizationsTab.tsx
│       │   ├── AdminDocumentsTab.tsx
│       │   └── AdminSchemasTab.tsx
│       └── NewSchemaPage/            # /admin/schemas/new — загрузка и публикация новой версии XSD
└── tests/                            # Автотесты (Vitest + React Testing Library)
    ├── setup.ts                      # Настройка jest-dom, cleanup и полифилл HTMLDialogElement
    ├── api/
    │   ├── auth.test.ts              # Нормализация ролей, смена пароля, дедупликация /me
    │   ├── client.test.ts            # CSRF-заголовок, авто-ретрай 400/403, ProblemDetails
    │   └── domainAdapters.test.ts    # MajorRepair, статусы, скачивание XML (Viewer), UTC ISO дат, форматтеры
    ├── layout/
    │   └── DashboardLayout.test.tsx  # Auth-guard и разграничение доступа к /admin
    └── pages/
        ├── DocumentCheckPage.test.tsx # Валидация, режим Viewer, Warning, sandbox в DocumentPreviewPage
        ├── ProjectsPage.test.tsx     # RBAC списка проектов
        ├── ResetPasswordPage.test.tsx # Валидация 6-значного кода, attemptsLeft, маршруты смены пароля
        └── editor/
            ├── crc32.test.ts         # Эталонный вектор CRC32-IEEE
            ├── editorData.test.ts    # Вложенная JSON-сериализация и очистка пустых узлов
            └── standardSections.test.ts # Отличия разделов 01.06 и 01.07
```

---

## 4. Интеграция с бэкендом и ключевые особенности

- **Аутентификация и CSRF**: используются cookie-сессии (`credentials: 'include'`) и заголовок `X-XSRF-TOKEN`. При ответе `400 ANTIFORGERY_TOKEN_INVALID` или `403 CSRF_INVALID` клиент автоматически перевыпускает токен через `GET /api/v1/auth/csrf` и повторяет запрос один раз.
- **Смена пароля**: реализована по фактическому контракту `PasswordChangeController` — `POST /api/v1/auth/change-password` (запрос 6-значного кода) и `POST /api/v1/auth/change-password/{userId}?code=...` (подтверждение с выводом оставшихся попыток из `details.attemptsLeft`).
- **Ролевая модель (RBAC)**:
  - `ServiceAdmin`: полный доступ в своей организации и раздел `/admin` (управление пользователями, организациями, документами и XML-схемами).
  - `OrgAdmin`: управление организацией (`/organization`), проектами и документами своей организации; раздел `/admin` скрыт и защищён редиректом.
  - `Editor`: создание, редактирование, автосохранение, проверка, версионирование и выгрузка документов.
  - `Viewer`: строгий режим чтения во всех разделах (скрыты кнопки создания/архивирования/удаления/проверки/создания версий, защищены прямые URL-маршруты, скачивание проверенного XML выполняется напрямую через `GET /xml/download`).
- **Редактор ПЗ и схемы `01.06` / `01.07`**:
  - При загрузке XSD формы строятся динамически из `GET /api/v1/schema-versions/{code}/form-manifest`; пока каталог полей пуст, используются стандартные поля разделов с учётом отличий `01.06` (ИУЛ, иностранные организации) и `01.07` (почтовый индекс, ориентир, геокриологические условия).
  - Составные ключи полей (`ObjectInfo.ObjectName`) сохраняются вложенными JSON-объектами в соответствии с серверным `DocumentFields.TryGet`, а пустые ветки удаляются.
  - Для файлов ПД рассчитывается контрольная сумма CRC32-IEEE на клиенте.
- **Безопасность и адаптивность**:
  - Предпросмотр HTML рендерится в `<iframe sandbox="" srcDoc={...} />` без доступа к скриптам и родительскому DOM.
  - Модальные окна построены на нативном `<dialog>` (`showModal()`).
  - Адаптивная вёрстка проверена на разрешениях `375x812`, `768x1024` и `1440x900` без горизонтального переполнения.

---

## 5. CI/CD и Docker

- В [.github/workflows/ci.yml](../.github/workflows/ci.yml) (job `frontend`) выполняются `npm ci`, `npm test` и `npm run build` на Node 26.
- Продакшен-образ собирается через [infra/web.Dockerfile](../infra/web.Dockerfile) (`node:26-alpine` -> `nginx:1.31-alpine`).
