// frontend/src/api.ts
//
// Клиент API Memorandum. Все пути относительные: в dev их проксирует Vite
// на api:5000, в проде — nginx на api:8080. Адресов стенда в коде нет.
//
// Контракт — docs/api.md и backend/src/Memorandum.Api/Contracts.
// Заглушек /api/v1/mocks в клиенте нет: реализованные эндпоинты отдают
// настоящие данные, а то, чего на сервере ещё нет, честно возвращает 404.
//
// Договорённости:
// - коды домена (Construction, Gip, Organization, draft) ходят по сети как есть;
//   подписи строит интерфейс по таблицам *_LABELS;
// - любая мутация идёт через sendMutation: он добавляет X-XSRF-TOKEN и cookie;
// - ошибки одного вида — ApiResult с человеческим текстом и status.

// -------------------------------------------------------------
// ОБЩИЕ ТИПЫ
// -------------------------------------------------------------

export type Health = {
  status: string;
  mode: string;
  environment: string;
  database: string;
  version: string;
  machine: string;
  timeUtc: string;
  requestId?: string;
};

export type HealthResult =
  | { ok: true; data: Health; ms: number; url: string }
  | { ok: false; error: string; status?: number; ms: number; url: string };

/**
 * Роль в организации. Сервер отдаёт её **числом** в `/me` и при входе
 * (перечисление `OrganizationRole`: 1 — OrgAdmin, 2 — Editor, 3 — Viewer)
 * и **строкой** в списке участников организации. Приводим к строке на входе.
 */
export type OrganizationRoleName = 'OrgAdmin' | 'Editor' | 'Viewer';

/** Номер роли из API (`/me`, вход) → код роли домена. */
export const ROLE_BY_NUMBER: Record<number, OrganizationRoleName> = {
  1: 'OrgAdmin',
  2: 'Editor',
  3: 'Viewer',
};

const ROLE_NAMES = new Set<string>(['OrgAdmin', 'Editor', 'Viewer']);

/** Роль из ответа: число или строка — всегда строка домена либо null. */
export function normalizeRole(role: unknown): string | null {
  if (typeof role === 'number') return ROLE_BY_NUMBER[role] ?? null;
  if (typeof role === 'string' && ROLE_NAMES.has(role)) return role;
  return null;
}

export type UserProfile = {
  id: number;
  email: string;
  fullName: string;
  phone: string | null;
  position: string | null;
  organizationId: number | null;
  organizationName: string | null;
  /** Роль в организации: всегда строка (`OrgAdmin` / `Editor` / `Viewer`). */
  role: string | null;
  isServiceAdmin?: boolean;
};

/** Профиль с приведённой ролью: сервер присылает число. */
function normalizeProfile(raw: Partial<UserProfile> & { role?: unknown }): UserProfile {
  return { ...(raw as UserProfile), role: normalizeRole(raw.role) };
}

export type LoginResponse = {
  user: UserProfile;
  xsrfToken?: string;
  csrfToken?: string;
};

/** ProblemDetails из ASP.NET Core; errors — ошибки валидации по полям. */
export type ProblemDetails = {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
};

export type ApiResult<T> =
  | { ok: true; data: T }
  | {
      ok: false;
      error: string;
      status?: number;
      /** Машинный код ошибки: NOT_FOUND, PROJECT_ARCHIVED, VALIDATION и т. п. */
      code?: string;
      /** Идентификатор запроса на сервере — для разбора 500. */
      traceId?: string;
      /** Ошибки по полям формы (400 с errors[]). */
      fieldErrors?: Record<string, string[]>;
    };

type ErrorResult = Extract<ApiResult<never>, { ok: false }>;

/** Страница списка: сервер режет выборку сам. */
export type Paged<T> = {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
};

export type UserRef = {
  id: number;
  fullName: string;
};

const TIMEOUT_MS = 8000;
const UPLOAD_TIMEOUT_MS = 30000;
/** Проверка по XSD и сборка XML: 425 элементов схемы, таймаут выше обычного. */
const VALIDATION_TIMEOUT_MS = 60000;

let cachedCsrfToken: string | null = null;
let csrfRefreshPromise: Promise<string | null> | null = null;

/** Запрос health по относительному пути — работает и в dev (Vite proxy), и в prod (nginx). */
export async function fetchHealth(path: string, init?: RequestInit): Promise<HealthResult> {
  const started = performance.now();
  const url = path;
  try {
    const res = await fetch(path, {
      headers: { Accept: 'application/json' },
      ...init,
      signal: init?.signal ?? AbortSignal.timeout(TIMEOUT_MS),
    });
    const ms = Math.round(performance.now() - started);

    if (!res.ok) {
      const body = await res.text();
      return { ok: false, error: `HTTP ${res.status}: ${body.slice(0, 300)}`, status: res.status, ms, url };
    }
    return { ok: true, data: (await res.json()) as Health, ms, url };
  } catch (e) {
    const isTimeout = e instanceof DOMException && e.name === 'TimeoutError';
    return {
      ok: false,
      error: isTimeout
        ? `Таймаут запроса (${TIMEOUT_MS} мс)`
        : e instanceof Error
          ? e.message
          : String(e),
      ms: Math.round(performance.now() - started),
      url,
    };
  }
}

// -------------------------------------------------------------
// CSRF, ОШИБКИ, ОТПРАВКА
// -------------------------------------------------------------

/**
 * Токен antiforgery. Сервер отдаёт его на GET /auth/csrf и в ответе входа;
 * после выхода токен сбрасывается — следующий вход возьмёт новый.
 */
async function ensureCsrfToken(force = false): Promise<string | null> {
  if (cachedCsrfToken && !force) return cachedCsrfToken;
  if (csrfRefreshPromise && !force) return csrfRefreshPromise;

  csrfRefreshPromise = (async () => {
    try {
      const res = await fetch('/api/v1/auth/csrf', {
        method: 'GET',
        credentials: 'include',
        headers: { Accept: 'application/json' },
        signal: AbortSignal.timeout(TIMEOUT_MS),
      });
      if (!res.ok) return null;
      const data = (await res.json()) as { xsrfToken?: string; token?: string };
      const token = data.xsrfToken || data.token || null;
      if (token) {
        cachedCsrfToken = token;
      }
      return token;
    } catch {
      return null;
    }
  })();

  try {
    return await csrfRefreshPromise;
  } finally {
    csrfRefreshPromise = null;
  }
}

function extractProblemError(
  problem: ProblemDetails,
  status: number
): { error: string; code?: string; traceId?: string; fieldErrors?: Record<string, string[]> } {
  const code = problem.code;
  const traceId = problem.traceId;

  if (problem.errors) {
    const firstMsg = Object.values(problem.errors).flat()[0];
    if (firstMsg) {
      return { error: firstMsg, code, traceId, fieldErrors: problem.errors };
    }
  }

  if (problem.detail) return { error: problem.detail, code, traceId };
  if (problem.title) return { error: problem.title, code, traceId };

  return { error: defaultMessage(status), code, traceId };
}

/** Человеческий текст по коду ответа: одинаковый для всех экранов. */
function defaultMessage(status: number): string {
  switch (status) {
    case 400:
      return 'Некорректный запрос';
    case 401:
      return 'Сессия истекла — войдите снова';
    case 403:
      return 'Роль не позволяет выполнить действие';
    case 404:
      return 'Не найдено';
    case 405:
      return 'Сервер пока не поддерживает это действие';
    case 409:
      return 'Действие конфликтует с текущим состоянием данных';
    case 412:
      return 'Документ изменён в другом окне — обновите страницу';
    case 415:
      return 'Версия схемы не поддерживается';
    case 422:
      return 'Данные не прошли проверку';
    case 429:
      return 'Слишком много попыток, попробуйте позже';
    case 503:
      return 'Сервис временно недоступен';
    default:
      return `Ошибка сервера (HTTP ${status})`;
  }
}

/** Разбор неуспешного ответа: ProblemDetails, иначе — текст по коду. */
async function parseErrorResult(res: Response): Promise<ErrorResult> {
  const contentType = res.headers.get('content-type') || '';

  if (contentType.includes('json') || contentType.includes('problem')) {
    try {
      const problem = (await res.json()) as ProblemDetails;
      return { ok: false, status: res.status, ...extractProblemError(problem, res.status) };
    } catch {
      // Тело не разобралось — идём по коду ответа.
    }
  }

  return { ok: false, status: res.status, error: defaultMessage(res.status) };
}

function networkError(e: unknown): ErrorResult {
  const isTimeout = e instanceof DOMException && e.name === 'TimeoutError';
  return {
    ok: false,
    error: isTimeout ? 'Превышено время ожидания ответа сервера' : 'Не удалось подключиться к серверу',
  };
}

/** GET с cookie и единым разбором ошибок. */
async function getJson<T>(path: string, timeoutMs = TIMEOUT_MS): Promise<ApiResult<T>> {
  try {
    const res = await fetch(path, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'application/json' },
      signal: AbortSignal.timeout(timeoutMs),
    });

    if (!res.ok) {
      return await parseErrorResult(res);
    }

    return { ok: true, data: (await res.json()) as T };
  } catch (e) {
    return networkError(e);
  }
}

type MutationOptions = {
  method?: 'POST' | 'PATCH' | 'DELETE' | 'PUT';
  body?: BodyInit | null;
  jsonBody?: unknown;
  timeoutMs?: number;
};

/**
 * Мутация: CSRF-заголовок, cookie сессии, JSON или FormData.
 * Если сервер отверг токен (устарел после долгой паузы), токен берётся
 * заново и запрос повторяется один раз.
 */
async function sendMutation<TResponse>(
  path: string,
  options: MutationOptions = {},
  isRetry = false
): Promise<ApiResult<TResponse>> {
  try {
    const csrf = await ensureCsrfToken(isRetry);

    const headers: Record<string, string> = { Accept: 'application/json' };
    if (csrf) {
      headers['X-XSRF-TOKEN'] = csrf;
    }

    let requestBody: BodyInit | undefined;
    if (options.jsonBody !== undefined) {
      headers['Content-Type'] = 'application/json';
      requestBody = JSON.stringify(options.jsonBody);
    } else if (options.body !== undefined && options.body !== null) {
      requestBody = options.body;
    }

    const res = await fetch(path, {
      method: options.method ?? 'POST',
      credentials: 'include',
      headers,
      body: requestBody,
      signal: AbortSignal.timeout(options.timeoutMs ?? TIMEOUT_MS),
    });

    if (!res.ok) {
      const parsed = await parseErrorResult(res);

      const tokenRejected =
        !parsed.ok && parsed.status === 400 && parsed.code === 'ANTIFORGERY_TOKEN_INVALID';

      if (tokenRejected) {
        cachedCsrfToken = null;
        if (!isRetry) {
          return await sendMutation<TResponse>(path, options, true);
        }
      }

      return parsed;
    }

    if (res.status === 204) {
      return { ok: true, data: undefined as TResponse };
    }

    const text = await res.text();

    if (!text) {
      return { ok: true, data: undefined as TResponse };
    }

    return { ok: true, data: JSON.parse(text) as TResponse };
  } catch (e) {
    return networkError(e);
  }
}

/** Ошибка по конкретному полю формы: сервер вернул её в errors[]. */
export function fieldError(result: ApiResult<unknown>, field: string): string | undefined {
  if (result.ok || !result.fieldErrors) return undefined;
  return result.fieldErrors[field]?.[0];
}

// -------------------------------------------------------------
// АВТОРИЗАЦИЯ И ПРОФИЛЬ
// -------------------------------------------------------------

export async function loginUser(email: string, password: string): Promise<ApiResult<LoginResponse>> {
  cachedCsrfToken = null;
  const result = await sendMutation<LoginResponse>('/api/v1/auth/login', {
    jsonBody: { email, password },
  });

  if (!result.ok) return result;

  const nextToken = result.data.xsrfToken || result.data.csrfToken;
  if (nextToken) {
    cachedCsrfToken = nextToken;
  }

  // Роль при входе приходит числом: приводим к строке домена.
  return {
    ok: true,
    data: {
      ...result.data,
      user: result.data.user ? normalizeProfile(result.data.user) : result.data.user,
    },
  };
}

export async function registerWithOrg(params: {
  email: string;
  password: string;
  fullName: string;
  orgName: string;
}): Promise<ApiResult<UserProfile>> {
  const result = await sendMutation<UserProfile>('/api/v1/auth/register', { jsonBody: params });
  return result.ok ? { ok: true, data: normalizeProfile(result.data) } : result;
}

export async function registerWithInvite(params: {
  code: string;
  email: string;
  password: string;
  fullName: string;
}): Promise<ApiResult<UserProfile>> {
  return sendMutation<UserProfile>('/api/v1/auth/accept-invite', { jsonBody: params });
}

/**
 * Шаг 1 восстановления доступа: код на почту.
 * Ответ 204 одинаков для известного и неизвестного адреса — по нему нельзя
 * выяснить, зарегистрирован ли пользователь.
 */
export async function requestPasswordChangeCode(email: string): Promise<ApiResult<void>> {
  return sendMutation<void>('/api/v1/auth/change-password', { jsonBody: { email } });
}

/** Шаг 2 восстановления доступа: код + новый пароль. */
export async function confirmPasswordChange(
  userId: number,
  code: string,
  newPassword: string
): Promise<ApiResult<void>> {
  return sendMutation<void>(
    `/api/v1/auth/change-password/${userId}?code=${encodeURIComponent(code)}`,
    { jsonBody: { newPassword } }
  );
}

export async function logoutUser(): Promise<ApiResult<void>> {
  const res = await sendMutation<void>('/api/v1/auth/logout', {});
  cachedCsrfToken = null;
  return res;
}

export type InviteCode = {
  organizationId: number;
  organizationName: string;
  code: string;
  role: 'OrgAdmin' | 'Editor' | 'Viewer' | string;
  expiresAt: string;
};

/**
 * Роли организации в запросе и в ответе представлены по-разному:
 * запрос принимает число домена (1/2/3), ответ отдаёт строку («Editor»).
 * Соответствие держим здесь, чтобы экраны работали со строками.
 */
const ORGANIZATION_ROLE_VALUES: Record<'Editor' | 'Viewer', number> = {
  Editor: 2,
  Viewer: 3,
};

/** Код приглашения сотрудника. Доступен только администратору организации. */
export async function requestInviteCode(role: 'Editor' | 'Viewer'): Promise<ApiResult<InviteCode>> {
  return sendMutation<InviteCode>('/api/v1/auth/invite-code', {
    jsonBody: { role: ORGANIZATION_ROLE_VALUES[role] },
  });
}

/** Текущий пользователь строго из бэкенда (GET /api/v1/me). */
export async function getCurrentUser(): Promise<UserProfile | null> {
  const result = await getJson<UserProfile>('/api/v1/me');
  return result.ok ? normalizeProfile(result.data) : null;
}

// -------------------------------------------------------------
// СЛОВАРИ ДОМЕНА: коды наружу, подписи — для интерфейса
// -------------------------------------------------------------

/**
 * Виды работ, которые принимает сервер (домен Memorandum.Domain.Projects.WorkType).
 * Список обязан совпадать с доменом: отсутствующий в нём код вернёт 400.
 */
export type WorkTypeCode = 'Construction' | 'Reconstruction' | 'MajorRepair' | 'Demolition';

export type ObjectKindCode = 'NonIndustrial' | 'Industrial' | 'Linear';

export type PartyTypeCode = 'Organization' | 'Entrepreneur' | 'Individual' | 'Foreign';

export type ParticipantKind =
  | 'Customer'
  | 'Designer'
  | 'Gip'
  | 'Gap'
  | 'Nrs'
  | 'Surveyor'
  | 'Contractor';

export type OrganizationRole = 'OrgAdmin' | 'Editor' | 'Viewer';

/** Вид работ: код домена → подпись. */
export const WORK_TYPE_LABELS: Record<WorkTypeCode, string> = {
  Construction: 'Строительство',
  Reconstruction: 'Реконструкция',
  MajorRepair: 'Капитальный ремонт',
  Demolition: 'Снос',
};

/** Тип объекта: код домена → подпись. */
export const OBJECT_KIND_LABELS: Record<ObjectKindCode, string> = {
  NonIndustrial: 'Непроизводственный объект',
  Industrial: 'Производственный объект',
  Linear: 'Линейный объект',
};

/** Роль участника документа: код домена → подпись. */
export const PARTICIPANT_KIND_LABELS: Record<ParticipantKind, string> = {
  Customer: 'Застройщик',
  Designer: 'Проектировщик',
  Gip: 'ГИП',
  Gap: 'ГАП',
  Nrs: 'НРС',
  Surveyor: 'Изыскатель',
  Contractor: 'Подрядчик',
};

/** Тип стороны участника: код домена → подпись. */
export const PARTY_TYPE_LABELS: Record<PartyTypeCode, string> = {
  Organization: 'Юридическое лицо',
  Entrepreneur: 'Индивидуальный предприниматель',
  Individual: 'Физическое лицо',
  Foreign: 'Иностранная организация',
};

/** Роль в организации: код домена → подпись. */
export const ORGANIZATION_ROLE_LABELS: Record<OrganizationRole, string> = {
  OrgAdmin: 'Администратор',
  Editor: 'Редактор',
  Viewer: 'Наблюдатель',
};

/** Статус документа: код API → подпись. */
export type DocumentStatusCode = 'draft' | 'verified' | 'has_errors' | 'archived';

export const DOCUMENT_STATUS_LABELS: Record<DocumentStatusCode, string> = {
  draft: 'Черновик',
  verified: 'Проверен',
  has_errors: 'С ошибками',
  archived: 'Архивирован',
};

/** Подпись по коду: неизвестный код показывается как есть, а не теряется. */
export function labelOf(labels: Record<string, string>, code: string | null | undefined): string {
  if (!code) return '—';
  return labels[code] ?? code;
}

// -------------------------------------------------------------
// СПРАВОЧНИКИ: регионы, ОКТМО, единицы, каталог ТЭП
// -------------------------------------------------------------

export type DictionaryItem = {
  code: string;
  name: string;
  parentCode: string | null;
};

type DictionaryQuery = {
  q?: string;
  region?: string;
  objectKind?: string;
};

function dictionaryPath(kind: 'regions' | 'oktmo' | 'units' | 'tep-catalog', params?: DictionaryQuery): string {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.region?.trim()) query.set('region', params.region.trim());
  if (params?.objectKind?.trim()) query.set('objectKind', params.objectKind.trim());

  const qs = query.toString();
  return `/api/v1/dictionaries/${kind}${qs ? `?${qs}` : ''}`;
}

/** Субъекты РФ: { code, name, parentCode }. */
export async function getRegions(q?: string): Promise<ApiResult<DictionaryItem[]>> {
  return getJson<DictionaryItem[]>(dictionaryPath('regions', { q }));
}

/** ОКТМО субъекта: фильтр по региону обязателен для узкой выборки. */
export async function getOktmo(params: { q?: string; region?: string }): Promise<ApiResult<DictionaryItem[]>> {
  return getJson<DictionaryItem[]>(dictionaryPath('oktmo', params));
}

/** Единицы измерения каталога ТЭП. */
export async function getUnits(q?: string): Promise<ApiResult<DictionaryItem[]>> {
  return getJson<DictionaryItem[]>(dictionaryPath('units', { q }));
}

/** Каталог ТЭП по типу объекта. */
export async function getTepCatalog(params?: {
  q?: string;
  objectKind?: string;
}): Promise<ApiResult<DictionaryItem[]>> {
  return getJson<DictionaryItem[]>(dictionaryPath('tep-catalog', params));
}

// -------------------------------------------------------------
// ПРОЕКТЫ
// -------------------------------------------------------------

export type ProjectItem = {
  id: number;
  name: string;
  objectName: string;
  workType: WorkTypeCode;
  objectKind: ObjectKindCode;
  addressText: string | null;
  regionCode: string | null;
  oktmoCode: string | null;
  oktmoName: string | null;
  code: string | null;
  responsible: UserRef | null;
  isArchived: boolean;
  documentsCount: number;
  createdAt: string;
};

export type ProjectDocumentsCount = {
  total: number;
  draft: number;
  verified: number;
  hasErrors: number;
  archived: number;
};

export type ProjectDetails = {
  project: ProjectItem;
  documents: ProjectDocumentsCount;
};

export type ProjectMember = {
  userId: number;
  fullName: string;
  role: string;
  isResponsible: boolean;
};

export type ProjectListParams = {
  q?: string;
  archived?: boolean;
  responsibleId?: number;
  page?: number;
  pageSize?: number;
};

/** Тело создания и правки проекта: только поля карточки. */
export type ProjectInput = {
  name: string;
  objectName: string;
  workType: WorkTypeCode;
  objectKind: ObjectKindCode;
  addressText?: string | null;
  code?: string | null;
  regionCode?: string | null;
  oktmoCode?: string | null;
  oktmoName?: string | null;
  responsibleUserId?: number | null;
};

/** Правка частичная: отправляются только изменённые поля. */
export type ProjectPatch = Partial<ProjectInput>;

/** Список проектов организации с фильтрами и страницей. */
export async function getProjects(params?: ProjectListParams): Promise<ApiResult<Paged<ProjectItem>>> {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.archived !== undefined) query.set('archived', String(params.archived));
  if (params?.responsibleId !== undefined) query.set('responsibleId', String(params.responsibleId));
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));

  const qs = query.toString();
  return getJson<Paged<ProjectItem>>(qs ? `/api/v1/projects?${qs}` : '/api/v1/projects');
}

/** Карточка проекта и счётчики его документов. */
export async function getProjectDetails(projectId: number): Promise<ApiResult<ProjectDetails>> {
  return getJson<ProjectDetails>(`/api/v1/projects/${projectId}`);
}

/**
 * Счётчики документов проекта по статусам: GET /projects/{id}/documents/count.
 * Нужны экрану документов: карточка проекта грузится не всегда.
 */
export async function getProjectDocumentsCount(
  projectId: number
): Promise<ApiResult<ProjectDocumentsCount>> {
  return getJson<ProjectDocumentsCount>(`/api/v1/projects/${projectId}/documents/count`);
}

/** Карточка проекта без счётчиков — для хлебных крошек. */
export async function getProjectById(projectId: number): Promise<ApiResult<ProjectItem>> {
  const result = await getProjectDetails(projectId);
  return result.ok ? { ok: true, data: result.data.project } : result;
}

export async function createProject(input: ProjectInput): Promise<ApiResult<ProjectDetails>> {
  return sendMutation<ProjectDetails>('/api/v1/projects', { jsonBody: input });
}

export async function updateProject(projectId: number, patch: ProjectPatch): Promise<ApiResult<ProjectDetails>> {
  return sendMutation<ProjectDetails>(`/api/v1/projects/${projectId}`, {
    method: 'PATCH',
    jsonBody: patch,
  });
}

export async function archiveProject(projectId: number): Promise<ApiResult<ProjectDetails>> {
  return sendMutation<ProjectDetails>(`/api/v1/projects/${projectId}/archive`, {});
}

export async function unarchiveProject(projectId: number): Promise<ApiResult<ProjectDetails>> {
  return sendMutation<ProjectDetails>(`/api/v1/projects/${projectId}/unarchive`, {});
}

/** Удаление проекта: 409, если в нём есть документы. */
export async function deleteProject(projectId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/projects/${projectId}`, { method: 'DELETE' });
}

export async function getProjectMembers(projectId: number): Promise<ApiResult<ProjectMember[]>> {
  return getJson<ProjectMember[]>(`/api/v1/projects/${projectId}/members`);
}

export async function addProjectMember(projectId: number, userId: number): Promise<ApiResult<ProjectMember[]>> {
  return sendMutation<ProjectMember[]>(`/api/v1/projects/${projectId}/members/${userId}`, {});
}

export async function removeProjectMember(projectId: number, userId: number): Promise<ApiResult<ProjectMember[]>> {
  return sendMutation<ProjectMember[]>(`/api/v1/projects/${projectId}/members/${userId}`, {
    method: 'DELETE',
  });
}

// -------------------------------------------------------------
// ОРГАНИЗАЦИЯ И СОТРУДНИКИ
// -------------------------------------------------------------

export type Organization = {
  id: number;
  name: string;
  inn: string | null;
  kpp: string | null;
  ogrn: string | null;
  address: string | null;
  isForeign: boolean;
  nrsNopriz: string | null;
  selfRegulatoryOrganization: string | null;
  isActive: boolean;
};

/** Правка реквизитов: незаданное поле остаётся прежним. */
export type OrganizationPatch = {
  name?: string;
  inn?: string | null;
  kpp?: string | null;
  ogrn?: string | null;
  address?: string | null;
  isForeign?: boolean;
  nrsNopriz?: string | null;
  selfRegulatoryOrganization?: string | null;
};

export type OrganizationMember = {
  userId: number;
  fullName: string;
  email: string;
  role: string;
  position: string | null;
  isActive: boolean;
};

export async function getOrganization(): Promise<ApiResult<Organization>> {
  return getJson<Organization>('/api/v1/organizations/current');
}

export async function updateOrganization(patch: OrganizationPatch): Promise<ApiResult<Organization>> {
  return sendMutation<Organization>('/api/v1/organizations/current', {
    method: 'PATCH',
    jsonBody: patch,
  });
}

export async function getOrganizationMembers(): Promise<ApiResult<OrganizationMember[]>> {
  return getJson<OrganizationMember[]>('/api/v1/organizations/current/members');
}

/**
 * Исключение сотрудника из организации: DELETE /organizations/current/members/{userId}.
 *
 * Участие становится неактивным, учётная запись и его документы остаются — вернуться
 * можно по новому приглашению. Ответ — 204 без тела. Последнего администратора
 * исключить нельзя: 409 LAST_ORG_ADMIN_REQUIRED.
 */
export async function removeOrganizationMember(userId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/organizations/current/members/${userId}`, {
    method: 'DELETE',
  });
}

export async function updateOrganizationMember(
  userId: number,
  patch: { role?: OrganizationRole; position?: string | null; isActive?: boolean }
): Promise<ApiResult<OrganizationMember>> {
  return sendMutation<OrganizationMember>(`/api/v1/organizations/current/members/${userId}`, {
    method: 'PATCH',
    jsonBody: patch,
  });
}

// -------------------------------------------------------------
// ДОКУМЕНТЫ (ПОЯСНИТЕЛЬНЫЕ ЗАПИСКИ)
// -------------------------------------------------------------

/** Строка списка документов и метаданные карточки. */
export type DocumentItem = {
  id: number;
  projectId: number;
  projectName: string;
  title: string;
  organizationName: string;
  author: string | null;
  /** Идентификатор автора: нужен фильтру «Автор» из макета. */
  authorId?: number;
  status: DocumentStatusCode;
  schemaCode: string;
  updatedAt: string;
  /** Вид документа: код для фильтров и запросов. */
  kind?: DocumentKindCode;
  /** Подпись вида рядом с кодом схемы: «Пояснительная записка». */
  kindTitle?: string;
};

/** Снимок сведений об объекте внутри документа. */
export type DocumentObject = {
  objectName: string;
  workType: WorkTypeCode;
  objectKind: ObjectKindCode;
  addressText: string | null;
  regionCode: string | null;
  oktmoCode: string | null;
  oktmoName: string | null;
};

export type DocumentSection = {
  code: string;
  title: string;
  filled: boolean;
  /** Содержимое раздела строкой JSON; null — раздел пуст. */
  dataJson: string | null;
};

export type SectionCompletion = {
  code: string;
  filled: number;
  total: number;
  required: number;
};

export type DocumentCompletion = {
  percent: number;
  sections: SectionCompletion[];
  filledFields: number;
  totalFields: number;
};

export type DocumentParticipant = {
  kind: ParticipantKind;
  partyType: PartyTypeCode;
  fullName: string;
  position: string | null;
  snils: string | null;
  nrsNopriz: string | null;
  order: number;
};

/** Карточка документа: всё, что нужно экрану, одной загрузкой. */
export type DocumentDetails = {
  document: DocumentItem;
  object: DocumentObject;
  responsible: UserRef | null;
  sections: DocumentSection[];
  completion: DocumentCompletion;
  participants: DocumentParticipant[];
  canDownloadXml: boolean;
};

export type DocumentVersion = {
  number: number;
  createdAt: string;
  createdBy: string | null;
  comment: string | null;
  isAuto: boolean;
  status: DocumentStatusCode;
};

export type DocumentVersionDetails = DocumentVersion & {
  dataJson: string;
};

export type DocumentCheckIssue = {
  fieldId: string;
  section: string;
  code: string;
  severity: string;
  message: string;
  xmlPath: string | null;
  /** Контур замечания: fields, rules или xsd. */
  contour: CheckContour;
};

/**
 * Проверка из истории. Сервер отдаёт три контура, счётчики и версию содержимого;
 * `contours` и `dataVersion` нужны, чтобы отличить устаревшую проверку от свежей.
 */
export type DocumentCheck = {
  id: number;
  ok: boolean;
  schemaCode: string;
  checkedAt: string;
  checkedBy: string | null;
  errors: DocumentCheckIssue[];
  counts: { errors: number; warnings: number };
  contours: CheckContour[];
  dataVersion: number;
};

export type DocumentPatch = {
  title?: string;
  responsibleUserId?: number | null;
};

/** Частичная правка снимка объекта: незаданное поле не трогается. */
export type DocumentObjectPatch = {
  objectName?: string;
  workType?: WorkTypeCode;
  objectKind?: ObjectKindCode;
  addressText?: string | null;
  regionCode?: string | null;
  oktmoCode?: string | null;
  oktmoName?: string | null;
};

export type NewParticipant = {
  kind: ParticipantKind;
  partyType: PartyTypeCode;
  fullName: string;
  position?: string | null;
  snils?: string | null;
  nrsNopriz?: string | null;
  order: number;
};

export type ParticipantPatch = {
  fullName?: string;
  position?: string | null;
  snils?: string | null;
  nrsNopriz?: string | null;
  order?: number;
};

export type DocumentListParams = {
  projectId?: number;
  q?: string;
  status?: DocumentStatusCode;
  /** Код версии схемы; у разных видов документа коды совпадают. */
  schemaCode?: string;
  authorId?: number;
  archived?: boolean;
  sort?: 'updatedAt' | '-updatedAt' | 'title' | '-title' | 'status';
  page?: number;
  pageSize?: number;
};

/**
 * Список документов: без projectId — все документы организации (GET /documents),
 * с projectId — документы проекта (GET /projects/{id}/documents).
 * Фильтры, сортировка и страница считаются на сервере.
 *
 * Сервер отдаёт страницу (по умолчанию 20 строк) и общее число `total`:
 * без явной страницы список молча обрывается на первой двадцатке.
 */
export async function getDocuments(params?: DocumentListParams): Promise<ApiResult<Paged<DocumentItem>>> {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.status) query.set('status', params.status);
  if (params?.schemaCode) query.set('schemaCode', params.schemaCode);
  if (params?.authorId !== undefined) query.set('authorId', String(params.authorId));
  if (params?.archived !== undefined) query.set('archived', String(params.archived));
  if (params?.sort) query.set('sort', params.sort);
  query.set('page', String(params?.page ?? 1));
  query.set('pageSize', String(params?.pageSize ?? 20));

  const qs = query.toString();
  const path =
    params?.projectId !== undefined
      ? `/api/v1/projects/${params.projectId}/documents${qs ? `?${qs}` : ''}`
      : `/api/v1/documents${qs ? `?${qs}` : ''}`;

  return getJson<Paged<DocumentItem>>(path);
}

/**
 * Проверка одного раздела: POST /documents/{id}/sections/{section}/validate.
 * Вызывается после автосохранения: гонять весь документ и XSD незачем.
 * Код раздела — из манифеста версии (у заключения разделы свои).
 */
export async function validateDocumentSection(
  documentId: number,
  section: string,
  options?: { force?: boolean }
): Promise<ApiResult<ValidationResult>> {
  const result = await sendMutation<ValidationDto>(
    `/api/v1/documents/${documentId}/sections/${encodeURIComponent(section)}/validate`,
    {
      method: 'POST',
      jsonBody: { force: options?.force ?? false },
      timeoutMs: VALIDATION_TIMEOUT_MS,
    }
  );

  return result.ok ? { ok: true, data: normalizeValidation(result.data ?? {}) } : result;
}

/** Карточка документа: метаданные, объект, разделы, прогресс, участники. */
export async function getDocumentDetails(documentId: number): Promise<ApiResult<DocumentDetails>> {
  return getJson<DocumentDetails>(`/api/v1/documents/${documentId}`);
}

export async function updateDocument(
  documentId: number,
  patch: DocumentPatch
): Promise<ApiResult<DocumentDetails>> {
  return sendMutation<DocumentDetails>(`/api/v1/documents/${documentId}`, {
    method: 'PATCH',
    jsonBody: patch,
  });
}

export async function updateDocumentObject(
  documentId: number,
  patch: DocumentObjectPatch
): Promise<ApiResult<DocumentDetails>> {
  return sendMutation<DocumentDetails>(`/api/v1/documents/${documentId}/object`, {
    method: 'PATCH',
    jsonBody: patch,
  });
}

/** Единственный способ записать раздел: PUT с телом { dataJson }. */
export async function saveDocumentSection(
  documentId: number,
  section: string,
  dataJson: string | null
): Promise<ApiResult<DocumentSection>> {
  return sendMutation<DocumentSection>(
    `/api/v1/documents/${documentId}/sections/${encodeURIComponent(section)}`,
    { method: 'PUT', jsonBody: { dataJson } }
  );
}

export async function getDocumentParticipants(documentId: number): Promise<ApiResult<DocumentParticipant[]>> {
  return getJson<DocumentParticipant[]>(`/api/v1/documents/${documentId}/participants`);
}

export async function addDocumentParticipant(
  documentId: number,
  input: NewParticipant
): Promise<ApiResult<DocumentParticipant[]>> {
  return sendMutation<DocumentParticipant[]>(`/api/v1/documents/${documentId}/participants`, {
    jsonBody: input,
  });
}

export async function updateDocumentParticipant(
  documentId: number,
  kind: ParticipantKind,
  patch: ParticipantPatch
): Promise<ApiResult<DocumentParticipant[]>> {
  return sendMutation<DocumentParticipant[]>(
    `/api/v1/documents/${documentId}/participants/${encodeURIComponent(kind)}`,
    { method: 'PATCH', jsonBody: patch }
  );
}

export async function removeDocumentParticipant(
  documentId: number,
  kind: ParticipantKind
): Promise<ApiResult<DocumentParticipant[]>> {
  return sendMutation<DocumentParticipant[]>(
    `/api/v1/documents/${documentId}/participants/${encodeURIComponent(kind)}`,
    { method: 'DELETE' }
  );
}

export async function getDocumentVersions(documentId: number): Promise<ApiResult<DocumentVersion[]>> {
  return getJson<DocumentVersion[]>(`/api/v1/documents/${documentId}/versions`);
}

export async function createDocumentVersion(
  documentId: number,
  comment?: string
): Promise<ApiResult<DocumentVersion>> {
  return sendMutation<DocumentVersion>(`/api/v1/documents/${documentId}/versions`, {
    jsonBody: { comment: comment?.trim() || null },
  });
}

export async function getDocumentVersion(
  documentId: number,
  number: number
): Promise<ApiResult<DocumentVersionDetails>> {
  return getJson<DocumentVersionDetails>(`/api/v1/documents/${documentId}/versions/${number}`);
}

/** Восстановление версии возвращает карточку целиком. */
export async function restoreDocumentVersion(
  documentId: number,
  number: number
): Promise<ApiResult<DocumentDetails>> {
  return sendMutation<DocumentDetails>(`/api/v1/documents/${documentId}/versions/${number}/restore`, {});
}

/**
 * Восстановление мягко удалённого документа: POST /documents/{id}/restore.
 * Ответ — 204; документ снова появляется в списках.
 */
export async function restoreDocument(documentId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/documents/${documentId}/restore`, { method: 'POST' });
}

/** История проверок: сейчас сервер возвращает пустой список — экран это учитывает. */
export async function getDocumentChecks(documentId: number): Promise<ApiResult<DocumentCheck[]>> {
  return getJson<DocumentCheck[]>(`/api/v1/documents/${documentId}/checks`);
}

/** В архив: сервер запоминает прежний статус и вернёт его при восстановлении. */
export async function archiveDocument(documentId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/documents/${documentId}/archive`, {});
}

export async function unarchiveDocument(documentId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/documents/${documentId}/unarchive`, {});
}

/** Удаление документа: ответ 204, повторное удаление тоже успешно. */
export async function deleteDocument(documentId: number): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/documents/${documentId}`, { method: 'DELETE' });
}

// -------------------------------------------------------------
// СХЕМЫ И ИМПОРТ
// -------------------------------------------------------------

/**
 * Код вида документа. Схем в сервисе много — по одной на вид документа
 * (пояснительная записка, заключение экспертизы, задание и т. д.), и версии
 * одного вида нумеруются независимо: «01.07» для ПЗ и «01.07» для заключения —
 * разные комплекты.
 */
export type DocumentKindCode = string;

/** Пока сервер не отдаёт вид документа, все версии относятся к пояснительной записке. */
export const DEFAULT_DOCUMENT_KIND: DocumentKindCode = 'explanatory-note';

export const DOCUMENT_KIND_LABELS: Record<string, string> = {
  'explanatory-note': 'Пояснительная записка',
  conclusion: 'Заключение экспертизы',
  assignment: 'Задание на проектирование',
};

/**
 * Подписи видов, загруженных администратором: сервер отдаёт их вместе с версией
 * схемы (`kindTitle`), поэтому новый вид не нужно пересобирать в клиенте.
 */
const remoteKindTitles = new Map<string, string>();

/** Запомнить подписи видов из ответа сервера. */
export function rememberKindTitles(
  items: { kind?: string | null; kindTitle?: string | null }[]
): void {
  for (const item of items) {
    if (item.kind && item.kindTitle) remoteKindTitles.set(item.kind, item.kindTitle);
  }
}

/** Подпись вида документа: сервер, затем встроенный список, затем сам код. */
export function documentKindLabel(kind: string | null | undefined): string {
  if (!kind) return DOCUMENT_KIND_LABELS[DEFAULT_DOCUMENT_KIND];
  return remoteKindTitles.get(kind) ?? DOCUMENT_KIND_LABELS[kind] ?? kind;
}

export type SchemaVersionItem = {
  code: string;
  title: string;
  effectiveFrom: string;
  isDefault: boolean;
  /**
   * Вид документа, к которому относится комплект: «01.07» у заключения
   * и у пояснительной записки — разные комплекты.
   */
  kind?: DocumentKindCode | null;
  /** Подпись вида от сервера: «Пояснительная записка». */
  kindTitle?: string | null;
  /** Последняя дата действия редакции; после неё версия не предлагается. */
  effectiveTo?: string | null;
};

/** Вид версии с подстановкой умолчания: до появления `kind` схема одна — ПЗ. */
export function schemaKindOf(version: SchemaVersionItem): DocumentKindCode {
  return version.kind ?? DEFAULT_DOCUMENT_KIND;
}

export type SchemaFieldItem = {
  fieldId: string;
  section: string;
  label: string;
  kind: string;
  required: boolean;
  dictionary: string | null;
  xmlPath: string | null;
};

export type ImportWarningItem = {
  path: string;
  reason: string;
};

export type ImportDocumentResult = {
  documentId: number;
  detectedSchema: string;
  importedFields: number;
  warnings: ImportWarningItem[];
  originalFileId?: number | null;
};

export type ImportDocumentError = {
  ok: false;
  status?: number;
  error: string;
  detail?: string;
  detectedSchema?: string;
};

/** Активные версии XML-схем (GET /schema-versions): массив, а не страница. */
/**
 * Активные версии схем. Вид документа — параметром: сервер отфильтрует,
 * а пока поля нет, клиент отфильтрует сам (см. filterByKind).
 */
export async function getSchemaVersions(
  kind?: DocumentKindCode
): Promise<ApiResult<SchemaVersionItem[]>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const result = await getJson<SchemaVersionItem[]>(`/api/v1/schema-versions${query}`);

  // Подписи видов приходят с сервера: вид, загруженный администратором, тоже назван.
  if (result.ok) rememberKindTitles(result.data);

  if (!result.ok || !kind) return result;

  // Сервер старой версии параметр игнорирует — фильтруем у себя.
  return { ok: true, data: result.data.filter((version) => schemaKindOf(version) === kind) };
}

/**
 * Каталог полей схемы для отбора полей редактора.
 * `kind` уточняет комплект, когда код версии есть у нескольких видов документа:
 * без него сервер отвечает 409 SCHEMA_AMBIGUOUS.
 */
export async function getSchemaFields(
  schemaCode: string,
  kind?: DocumentKindCode
): Promise<ApiResult<SchemaFieldItem[]>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  return getJson<SchemaFieldItem[]>(
    `/api/v1/schema-versions/${encodeURIComponent(schemaCode)}/fields${query}`
  );
}

/** Создать пояснительную записку: проект, заголовок и версия схемы. */
/**
 * Создание документа. `kind` необязателен: без него сервер относит документ
 * к пояснительной записке. Передавать его нужно, когда один код версии
 * (`01.07`) есть у нескольких видов документа — иначе сервер не поймёт, чей это комплект.
 */
export async function createDocument(
  projectId: number,
  input: { title: string; schemaCode: string; kind?: DocumentKindCode }
): Promise<ApiResult<DocumentItem>> {
  const body = {
    title: input.title,
    schemaCode: input.schemaCode,
    ...(input.kind ? { kind: input.kind } : {}),
  };

  return sendMutation<DocumentItem>(`/api/v1/projects/${projectId}/documents`, { jsonBody: body });
}

type ImportDto = {
  documentId?: number;
  id?: number;
  detectedSchema?: string | null;
  detectedSchemaCode?: string | null;
  importedFields?: number;
  warnings?: ImportWarningItem[];
  originalFileId?: number | null;
};

/**
 * Импорт XML в проект (POST /projects/{id}/documents/import).
 *
 * Версию схемы сервер определяет по пространству имён корня файла. Если такое
 * пространство имён объявлено у нескольких видов документа, ответ — 422
 * INVALID_XML с перечнем видов; тогда импорт повторяется с `kind`.
 */
export async function importDocumentXml(
  projectId: number,
  file: File,
  title?: string,
  kind?: DocumentKindCode
): Promise<{ ok: true; data: ImportDocumentResult } | ImportDocumentError> {
  const formData = new FormData();
  formData.append('file', file);
  if (title?.trim()) {
    formData.append('title', title.trim());
  }
  // Вид — полем формы: сервер читает его из multipart и продублирован из query.
  if (kind) {
    formData.append('kind', kind);
  }

  const res = await sendMutation<ImportDto>(`/api/v1/projects/${projectId}/documents/import`, {
    method: 'POST',
    body: formData,
    timeoutMs: UPLOAD_TIMEOUT_MS,
  });

  if (!res.ok) {
    return {
      ok: false,
      status: res.status,
      error: res.error,
      detail: res.fieldErrors ? Object.values(res.fieldErrors).flat()[0] : undefined,
    };
  }

  return {
    ok: true,
    data: {
      documentId: res.data?.documentId ?? res.data?.id ?? 0,
      detectedSchema: res.data?.detectedSchema ?? res.data?.detectedSchemaCode ?? '',
      importedFields: res.data?.importedFields ?? 0,
      warnings: Array.isArray(res.data?.warnings) ? res.data.warnings : [],
      originalFileId: res.data?.originalFileId ?? null,
    },
  };
}

// -------------------------------------------------------------
// ПРОВЕРКА ДОКУМЕНТА, XML, ПРЕДПРОСМОТР
// -------------------------------------------------------------
//
// Источники: POST /documents/{id}/validate и POST/GET /documents/{id}/xml.
// Ответ проверки содержит контур (fields/rules/xsd) и xmlPath: по ним ошибка
// адресуется конкретному полю формы.

/** Контур проверки: поля, правила домена, схема XSD. */
export type CheckContour = 'fields' | 'rules' | 'xsd';

export const CHECK_CONTOUR_LABELS: Record<CheckContour, string> = {
  fields: 'Поля',
  rules: 'Правила',
  xsd: 'Схема XSD',
};

/** Человеческая формулировка по коду замечания проверки. */
export const CHECK_CODE_LABELS: Record<string, string> = {
  required_missing: 'Не заполнено обязательное поле',
  format_invalid: 'Некорректный формат значения',
  kind_invalid: 'Значение не соответствует типу поля',
  conditional_required: 'Поле обязательно при текущих условиях',
  cross_field: 'Поля не согласованы между собой',
  dictionary_value: 'Значение отсутствует в справочнике',
  xsd_incomplete: 'Отсутствует обязательный элемент',
  xsd_unexpected: 'Лишний элемент',
  xsd_pattern: 'Значение не соответствует шаблону схемы',
  xsd_enum: 'Значение вне перечисления',
  xsd_order: 'Нарушен порядок элементов',
  xsd_type: 'Неверный тип значения',
  xml_generation_failed: 'XML не собирается по каталогу полей',
  partial_check: 'Проверка неполная',
};

/** Замечание проверки. section и fieldId приходят для полей, xmlPath — для XSD. */
export type ValidationIssue = {
  severity: 'error' | 'warning' | string;
  code: string;
  message: string;
  section?: string | null;
  fieldId?: string | null;
  field?: string | null;
  contour?: CheckContour | null;
  xmlPath?: string | null;
};

export type ValidationResult = {
  ok: boolean;
  checkedAt: string;
  schemaCode?: string | null;
  /** Заголовки разделов из манифеста: таблица замечаний подписывает раздел по коду. */
  sections?: { code: string; title: string }[];
  status?: DocumentStatusCode;
  errorCount: number;
  warningCount: number;
  issues: ValidationIssue[];
  dataVersion?: number;
  summary?: Partial<Record<CheckContour, number>>;
  /** Счётчики сервера как есть: истина для бейджа, даже если список замечаний урезан. */
  counts?: { errors: number; warnings: number };
  /** Счётчики последней проверки раздела: полную проверку не запускали. */
  sectionErrors?: Record<string, number>;
  sectionWarnings?: Record<string, number>;
};

/** Ответ проверки терпит оба написания: issues[] (continue) и errors[] (api.md). */
type ValidationDto = Partial<ValidationResult> & {
  errors?: ValidationIssue[];
  contours?: CheckContour[];
};

/**
 * Сервер отдаёт `severity` строкой домена — "Error" / "Warning" (с заглавной),
 * а счётчики — готовыми числами в `counts {errors, warnings}`. Клиент приводит
 * регистр к нижнему: от него зависят подсветка полей и фильтры таблицы замечаний.
 */
function normalizeSeverity(severity: unknown): string {
  return typeof severity === 'string' ? severity.toLowerCase() : '';
}

function normalizeValidation(dto: ValidationDto): ValidationResult {
  const rawIssues = Array.isArray(dto.issues)
    ? dto.issues
    : Array.isArray(dto.errors)
      ? dto.errors
      : [];

  const issues = rawIssues.map((issue) => ({ ...issue, severity: normalizeSeverity(issue.severity) }));

  return {
    ok: Boolean(dto.ok),
    checkedAt: dto.checkedAt ?? new Date().toISOString(),
    schemaCode: dto.schemaCode ?? null,
    status: dto.status,
    errorCount:
      dto.errorCount ??
      dto.counts?.errors ??
      issues.filter((issue) => issue.severity === 'error').length,
    warningCount:
      dto.warningCount ??
      dto.counts?.warnings ??
      issues.filter((issue) => issue.severity !== 'error').length,
    issues,
    dataVersion: dto.dataVersion,
    summary: dto.summary,
  };
}

/**
 * Проверка документа: POST /documents/{id}/validate.
 * Ошибки валидации — нормальный результат проверки (200 с массивом замечаний),
 * поэтому неуспех запроса и неуспех проверки различаются: ok=false у ApiResult
 * означает сбой запроса, ok=false внутри data — найденные ошибки.
 */
export async function validateDocument(
  documentId: number
): Promise<ApiResult<ValidationResult>> {
  const result = await sendMutation<ValidationDto>(`/api/v1/documents/${documentId}/validate`, {
    method: 'POST',
    // Проверка 425 элементов схемы не укладывается в обычный таймаут запроса.
    timeoutMs: VALIDATION_TIMEOUT_MS,
  });

  return result.ok ? { ok: true, data: normalizeValidation(result.data ?? {}) } : result;
}

/**
 * Артефакт XML. В ответе сохранения содержимого нет: файл скачивается
 * отдельным запросом (`/xml/download` или `/xml/{sha256}`), поэтому
 * в объекте только описание выгрузки.
 */
export type XmlArtifact = {
  id?: number;
  checkId?: number;
  sha256: string;
  sizeBytes: number;
  generatedAt: string;
  schemaCode: string;
  fileName: string;
  /** Версия правил сериализации: по ней видно, чем собран файл. */
  serializerVersion?: number;
  /** Номер правки содержимого, по которой собран файл. */
  dataVersion?: number;
  /** Адрес именно этой выгрузки: /documents/{id}/xml/{sha256}. */
  location?: string;
  /** Содержимое приходит только у просмотра (`GET /xml`), не у сохранения. */
  content?: string;
};

type XmlArtifactDto = Partial<XmlArtifact> & {
  id?: number;
  checkId?: number;
  serializerVersion?: number;
  dataVersion?: number;
  location?: string;
};

function normalizeXmlArtifact(dto: XmlArtifactDto): XmlArtifact {
  const schemaCode = dto.schemaCode ?? '';
  return {
    id: dto.id,
    checkId: dto.checkId,
    sha256: dto.sha256 ?? '',
    sizeBytes: dto.sizeBytes ?? 0,
    generatedAt: dto.generatedAt ?? new Date().toISOString(),
    schemaCode,
    fileName: dto.fileName ?? `${schemaCode || 'document'}.xml`,
    serializerVersion: dto.serializerVersion,
    dataVersion: dto.dataVersion,
    location: dto.location,
    content: dto.content,
  };
}

/** Сохранить артефакт: только для документа, прошедшего проверку (иначе 409). */
export async function saveXmlArtifact(documentId: number): Promise<ApiResult<XmlArtifact>> {
  const result = await sendMutation<XmlArtifactDto>(`/api/v1/documents/${documentId}/xml`, {
    method: 'POST',
    timeoutMs: VALIDATION_TIMEOUT_MS,
  });

  return result.ok ? { ok: true, data: normalizeXmlArtifact(result.data ?? {}) } : result;
}

/** Последний сохранённый артефакт (просмотр и скачивание). */
export async function getXmlArtifact(documentId: number): Promise<ApiResult<XmlArtifact>> {
  const result = await getJson<XmlArtifactDto>(`/api/v1/documents/${documentId}/xml`);

  return result.ok ? { ok: true, data: normalizeXmlArtifact(result.data ?? {}) } : result;
}

/**
 * Скачивание XML победнее: файл отдают как application/xml, а не JSON.
 * Сначала пробуем готовый артефакт, затем — поток выгрузки /xml/download.
 */
export async function downloadXml(
  documentId: number,
  fallbackFileName: string,
  sha256?: string
): Promise<ApiResult<{ fileName: string; sizeBytes: number }>> {
  // 1. Конкретная выгрузка по хешу: файл неизменяем, имя приходит в заголовке.
  if (sha256) {
    const byHash = await fetchXmlFile(
      `/api/v1/documents/${documentId}/xml/${encodeURIComponent(sha256)}`,
      fallbackFileName
    );

    if (byHash.ok) return byHash;
  }

  // 2. Последняя выгрузка по последней успешной проверке.
  const latest = await fetchXmlFile(
    `/api/v1/documents/${documentId}/xml/download`,
    fallbackFileName
  );

  if (latest.ok) return latest;

  // 3. Файл не сохранён: показываем текущий XML без сохранения в историю.
  try {
    const res = await fetch(`/api/v1/documents/${documentId}/xml`, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'text/xml' },
      signal: AbortSignal.timeout(VALIDATION_TIMEOUT_MS),
    });

    if (!res.ok) return await parseErrorResult(res);

    const content = await res.text();
    saveFile(fallbackFileName, content);
    return { ok: true, data: { fileName: fallbackFileName, sizeBytes: content.length } };
  } catch (e) {
    return networkError(e);
  }
}

/**
 * Скачивание файла XML: сервер отдаёт его с Content-Disposition и ETag.
 * Имя берём из заголовка — оно приходит из комплекта схемы.
 */
async function fetchXmlFile(
  path: string,
  fallbackFileName: string
): Promise<ApiResult<{ fileName: string; sizeBytes: number }>> {
  try {
    const res = await fetch(path, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'application/xml' },
      signal: AbortSignal.timeout(VALIDATION_TIMEOUT_MS),
    });

    if (!res.ok) return await parseErrorResult(res);

    const content = await res.text();
    const fileName = fileNameFromDisposition(res.headers.get('content-disposition')) ?? fallbackFileName;

    saveFile(fileName, content);
    return { ok: true, data: { fileName, sizeBytes: content.length } };
  } catch (e) {
    return networkError(e);
  }
}

/** Имя файла из Content-Disposition: filename* (RFC 5987) или filename. */
function fileNameFromDisposition(header: string | null): string | null {
  if (!header) return null;

  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (encoded?.[1]) {
    try {
      return decodeURIComponent(encoded[1]);
    } catch {
      return encoded[1];
    }
  }

  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain?.[1] ?? null;
}

/** Сохранение файла на диск браузером. */
function saveFile(fileName: string, content: string): void {
  const blob = new Blob([content], { type: 'application/xml;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

/** HTML-предпросмотр по официальному XSL из комплекта версии схемы. */
export async function getDocumentPreviewHtml(documentId: number): Promise<ApiResult<string>> {
  try {
    const res = await fetch(`/api/v1/documents/${documentId}/preview.html`, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'text/html' },
      signal: AbortSignal.timeout(VALIDATION_TIMEOUT_MS),
    });

    if (!res.ok) return await parseErrorResult(res);

    return { ok: true, data: await res.text() };
  } catch (e) {
    return networkError(e);
  }
}

// -------------------------------------------------------------
// МАНИФЕСТ ПОЛЕЙ СХЕМЫ
// -------------------------------------------------------------
//
// Форма редактора строится по GET /schema-versions/{code}/form-manifest.
// Поля каталога (GET .../fields) — та же информация без группировки по разделам;
// манифест предпочтительнее, потому что отдаёт шапку версии и ETag.

/** Вид виджета поля: от него зависит элемент формы. */
export type FieldKindCode =
  | 'String'
  | 'Text'
  | 'Number'
  | 'Date'
  | 'Boolean'
  | 'Reference'
  | 'Table';

export type FieldRule = {
  /** Простое условие вида `object.objectKind == 'Linear'` (только `==`). */
  when: string;
  required?: boolean;
  message: string;
};


/** Колонка табличного поля: повторяемый блок (документ, специалист, показатель). */
export type FormFieldColumn = {
  key: string;
  label: string;
  kind?: FieldKindCode | string;
  required?: boolean;
  dictionary?: string | null;
  hint?: string | null;
};

export type FormField = {
  fieldId: string;
  /** Код по XSD: атрибут или элемент, из которого берётся значение. */
  code?: string | null;
  /** Множественное значение: справочник с несколькими вариантами, список строк. */
  multiple?: boolean;
  section: string;
  label: string;
  kind: FieldKindCode | string;
  required: boolean;
  dictionary: string | null;
  format: string | null;
  hint: string | null;
  group: string | null;
  xmlPath: string | null;
  sortOrder: number;
  /** Правила приходят вместе со схемой; у старого комплекта их может не быть. */
  rules?: FieldRule[];
  /** Состав строки для kind = Table: порядок и подписи колонок задаёт схема. */
  columns?: FormFieldColumn[];
  /** Подпись повторяемого блока в макете: «Документ», «Специалист». */
  itemLabel?: string | null;
};

/**
 * Раздел манифеста: заголовок и состав. В макете разделы пронумерованы
 * (1…7) и показываются справа оглавлением, поэтому порядок и обязательность
 * приходят с сервера, а не угадываются по коду.
 */
export type FormSection = {
  code: string;
  title: string;
  required?: boolean;
  order?: number;
  /** Короткая расшифровка под заголовком в оглавлении. */
  hint?: string | null;
};

export type FormManifest = {
  schemaCode: string;
  version?: string;
  sections?: FormSection[];
  fields: FormField[];
};

/**
 * Манифест версии схемы: код, номер правки, дата сборки и каталог полей —
 * тот же набор, что читает загрузка архива комплекта.
 */
export type SchemaManifest = {
  schemaCode: string;
  version: number;
  generatedAt?: string | null;
  fields: SchemaFieldItem[];
};

/** `GET /schema-versions/{code}/manifest`; `kind` уточняет комплект при общем коде. */
export async function getSchemaManifest(
  schemaCode: string,
  kind?: string
): Promise<ApiResult<SchemaManifest>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  return getJson<SchemaManifest>(
    `/api/v1/schema-versions/${encodeURIComponent(schemaCode)}/manifest${query}`
  );
}

/**
 * Манифест формы: при отсутствии эндпоинта собирается из каталога полей.
 * `kind` уточняет комплект, когда код версии есть у нескольких видов документа.
 */
export async function getFormManifest(
  schemaCode: string,
  kind?: DocumentKindCode
): Promise<ApiResult<FormManifest>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const manifest = await getJson<FormManifest>(
    `/api/v1/schema-versions/${encodeURIComponent(schemaCode)}/form-manifest${query}`
  );

  if (manifest.ok) return manifest;

  // 404: манифеста ещё нет — пробуем каталог полей и достраиваем плоский список.
  const fields = await getSchemaFields(schemaCode, kind);
  if (!fields.ok) return fields;

  return {
    ok: true,
    data: {
      schemaCode,
      fields: fields.data.map((field) => ({
        fieldId: field.fieldId,
        section: field.section,
        label: field.label,
        kind: field.kind,
        required: field.required,
        dictionary: field.dictionary,
        format: null,
        hint: null,
        group: null,
        xmlPath: field.xmlPath,
        sortOrder: 0,
      })),
    },
  };
}

// -------------------------------------------------------------
// СПРАВОЧНИКИ, ФАЙЛЫ ПОЛЕЙ И ПРОЧЕЕ ДЛЯ РЕДАКТОРА
// -------------------------------------------------------------

/**
 * Корневой элемент документа — то, чего нет в карточке, но требует макет
 * («Корневой элемент — пояснительная записка»: шифр и год составления).
 * Живёт в разделе `root`, поэтому пишется тем же PUT, что и остальные разделы.
 */
export const ROOT_SECTION = 'root';

/** Идентификатор раздела в адресе вкладки: /documents/12?tab=sections&section=basis */
export type SectionAnchor = { section: string; fieldId?: string | null };

// -------------------------------------------------------------
// ФАЙЛЫ, ПРИКРЕПЛЯЕМЫЕ К ПОЛЯМ (документы-основания, приложения)
// -------------------------------------------------------------

/**
 * Вложение документа: файл-справка к разделу или к полю формы.
 * Бэкенд отдаёт его по /documents/{id}/attachments; содержимое файла
 * живёт на томе и скачивается отдельным запросом.
 */
export type FieldFile = {
  id: number;
  fileName: string;
  sizeBytes: number;
  contentType: string | null;
  /** Хеш содержимого: он же ETag скачивания. */
  sha256?: string;
  section: string;
  fieldId: string | null;
  rowIndex: number | null;
  uploadedBy: string | null;
  uploadedAt: string;
};

/** Пределы сервера: 20 МБ на файл и 10 вложений на документ. */
export const ATTACHMENT_MAX_BYTES = 20 * 1024 * 1024;
export const ATTACHMENT_MAX_COUNT = 10;

type FieldFileDto = Partial<FieldFile> & { sizeBytes?: number };

function normalizeAttachment(dto: FieldFileDto): FieldFile {
  return {
    id: dto.id ?? 0,
    fileName: dto.fileName ?? 'файл',
    sizeBytes: dto.sizeBytes ?? 0,
    contentType: dto.contentType ?? null,
    sha256: dto.sha256,
    section: dto.section ?? '',
    fieldId: dto.fieldId ?? null,
    rowIndex: dto.rowIndex ?? null,
    uploadedBy: dto.uploadedBy ?? null,
    uploadedAt: dto.uploadedAt ?? new Date().toISOString(),
  };
}

/** Список вложений документа; можно сузить до раздела или конкретного поля. */
export async function getAttachments(
  documentId: number,
  filter?: { section?: string; fieldId?: string }
): Promise<ApiResult<FieldFile[]>> {
  const query = new URLSearchParams();
  if (filter?.section) query.set('section', filter.section);
  if (filter?.fieldId) query.set('fieldId', filter.fieldId);

  const qs = query.toString();
  const result = await getJson<FieldFileDto[]>(
    `/api/v1/documents/${documentId}/attachments${qs ? `?${qs}` : ''}`
  );

  return result.ok ? { ok: true, data: result.data.map(normalizeAttachment) } : result;
}

/**
 * Загрузка вложения: multipart с файлом и местом в документе.
 * Повторная загрузка того же файла возвращает прежнее вложение (200).
 */
export async function uploadAttachment(
  documentId: number,
  input: { file: File; section: string; fieldId?: string | null; rowIndex?: number | null }
): Promise<ApiResult<FieldFile>> {
  const form = new FormData();
  form.append('file', input.file);
  form.append('section', input.section);
  if (input.fieldId) form.append('fieldId', input.fieldId);
  if (input.rowIndex !== undefined && input.rowIndex !== null) {
    form.append('rowIndex', String(input.rowIndex));
  }

  const result = await sendMutation<FieldFileDto>(
    `/api/v1/documents/${documentId}/attachments`,
    { body: form, timeoutMs: UPLOAD_TIMEOUT_MS }
  );

  return result.ok ? { ok: true, data: normalizeAttachment(result.data ?? {}) } : result;
}

export async function deleteAttachment(
  documentId: number,
  attachmentId: number
): Promise<ApiResult<void>> {
  return sendMutation<void>(`/api/v1/documents/${documentId}/attachments/${attachmentId}`, {
    method: 'DELETE',
  });
}

/** Скачивание вложения: сервер отдаёт исходное имя и хеш в ETag. */
export async function downloadAttachment(
  documentId: number,
  attachmentId: number
): Promise<ApiResult<Blob>> {
  try {
    const res = await fetch(
      `/api/v1/documents/${documentId}/attachments/${attachmentId}`,
      { credentials: 'include', signal: AbortSignal.timeout(UPLOAD_TIMEOUT_MS) }
    );

    if (!res.ok) return await parseErrorResult(res);

    return { ok: true, data: await res.blob() };
  } catch (e) {
    return networkError(e);
  }
}

// -------------------------------------------------------------
// СПРАВОЧНИКИ ДЛЯ ПОЛЕЙ-ССЫЛОК// -------------------------------------------------------------
// СПРАВОЧНИКИ ДЛЯ ПОЛЕЙ-ССЫЛОК
// -------------------------------------------------------------

const dictionaryCache = new Map<string, Promise<DictionaryItem[]>>();

/**
 * Значения справочника: GET /dictionaries/{code}.
 * Пока эндпоинта нет — 404 не считается ошибкой: поле остаётся обычным вводом.
 * Ответ кэшируется на сессию: справочники читаются из манифеста многократно.
 */
export function getDictionary(code: string, schemaCode?: string): Promise<DictionaryItem[]> {
  const key = `${code}::${schemaCode ?? ''}`;
  const cached = dictionaryCache.get(key);
  if (cached) return cached;

  const request = getJson<DictionaryItem[]>(
    `/api/v1/dictionaries/${encodeURIComponent(code)}${schemaCode ? `?schemaCode=${encodeURIComponent(schemaCode)}` : ''}`
  ).then((result) => (result.ok ? result.data : []));

  dictionaryCache.set(key, request);
  return request;
}

/** Сброс кэша справочников: после загрузки новой версии схемы. */
export function clearDictionaryCache(): void {
  dictionaryCache.clear();
}

// -------------------------------------------------------------
// АДМИНИСТРИРОВАНИЕ: СХЕМЫ И ПОЛЬЗОВАТЕЛИ
// -------------------------------------------------------------
//
// Администрирование сервиса. Перечни отдают данные всех организаций,
// доступ — только администратору сервиса (остальным 403).

export type SchemaVersionAdminItem = SchemaVersionItem & {
  /** Вид документа: в админке по нему группируются версии. */
  kind?: DocumentKindCode | null;
  kindTitle?: string | null;
  publishedAt: string | null;
  /** ФИО загрузившего: колонка «Загрузил» в макете 14. */
  uploadedByName?: string | null;
  effectiveTo?: string | null;
  registryCode?: string | null;
  isActive?: boolean;
  isPublic?: boolean;
  isRunnable?: boolean;
  compileMessage?: string | null;
  documentsCount?: number;
};

/**
 * Версии для админки: `GET /admin/schema-versions`.
 *
 * Отдаёт все версии всех организаций — скрытые (`isPublic = false`) и снятые
 * (`isActive = false`) тоже, вместе с состоянием комплекта, кодом реестра
 * и числом документов. Вид документа приходит кодом и подписью.
 */
export async function getSchemaVersionsAdmin(
  kind?: DocumentKindCode
): Promise<ApiResult<SchemaVersionAdminItem[]>> {
  const result = await getJson<SchemaVersionAdminItem[]>('/api/v1/admin/schema-versions');
  if (result.ok) rememberKindTitles(result.data);
  if (!result.ok || !kind) return result;

  // Сервер фильтр по виду не принимает: отбираем на клиенте.
  return { ok: true, data: result.data.filter((version) => schemaKindOf(version) === kind) };
}

/**
 * Перечень видов документа: `GET /document-kinds`.
 *
 * Сервер отдаёт только виды, у которых есть активная версия схемы: форма создания
 * документа не предложит вид без шаблона. Коды и названия — из ответа, поэтому вид,
 * загруженный администратором, подписан так, как его назвали.
 */
export type DocumentKindItem = { code: string; title: string };

export async function getDocumentKinds(): Promise<ApiResult<DocumentKindItem[]>> {
  const result = await getJson<DocumentKindItem[]>('/api/v1/document-kinds');

  if (result.ok) {
    rememberKindTitles(result.data.map((item) => ({ kind: item.code, kindTitle: item.title })));
  }

  return result;
}

/**
 * Удаление версии схемы: `DELETE /admin/schema-versions/{code}?kind=`.
 *
 * Удалить можно только версию без документов и не выбранную по умолчанию —
 * иначе 409: сервер объясняет причину в тексте ошибки.
 */
export async function deleteSchemaVersion(
  code: string,
  kind?: DocumentKindCode
): Promise<ApiResult<void>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  return sendMutation<void>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}${query}`,
    { method: 'DELETE' }
  );
}

/** Файл схемы версии: `GET /admin/schema-versions/{code}/files/{path}` — сам XSD. */
export async function downloadSchemaFile(
  code: string,
  path: string,
  kind?: DocumentKindCode
): Promise<ApiResult<string>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  try {
    const response = await fetch(
      `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/files/${path
        .split('/')
        .map(encodeURIComponent)
        .join('/')}${query}`,
      { method: 'GET', credentials: 'include', signal: AbortSignal.timeout(TIMEOUT_MS) }
    );

    if (!response.ok) return await parseErrorResult(response);

    return { ok: true, data: await response.text() };
  } catch (error) {
    return networkError(error);
  }
}

/** Пользователь сервиса в админском перечне: `GET /admin/users`. */
export type AdminUserItem = {
  id: number;
  fullName: string;
  email: string;
  organizationId: number | null;
  organizationName: string | null;
  role: string | null;
  isActive: boolean;
  isServiceAdmin: boolean;
  createdAt: string;
};

/**
 * Перечень пользователей: `GET /admin/users`.
 *
 * Фильтры серверные: `q` — ФИО или адрес, `orgId`, `role`, `isActive`.
 * Страницы нет: экран показывает перечень одной таблицей.
 */
export async function getAdminUsers(params?: {
  q?: string;
  orgId?: number;
  role?: string;
  isActive?: boolean;
}): Promise<ApiResult<AdminUserItem[]>> {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.orgId) query.set('orgId', String(params.orgId));
  if (params?.role) query.set('role', params.role);
  if (params?.isActive !== undefined) query.set('isActive', String(params.isActive));

  const suffix = query.toString() ? `?${query}` : '';

  return getJson<AdminUserItem[]>(`/api/v1/admin/users${suffix}`);
}

/** Блокировка и разблокировка учётной записи: `PATCH /admin/users/{id}`. */
export async function setUserActive(
  userId: number,
  isActive: boolean
): Promise<ApiResult<AdminUserItem>> {
  return sendMutation<AdminUserItem>(`/api/v1/admin/users/${userId}`, {
    method: 'PATCH',
    jsonBody: { isActive },
  });
}

/** Запись журнала действий: кто, что и когда сделал. */
export type AuditEntryItem = {
  id: number;
  entity: string;
  entityId: number | null;
  action: string;
  userName: string | null;
  organizationName: string | null;
  createdAt: string;
};

export type AuditPage = {
  items: AuditEntryItem[];
  total: number;
  page: number;
  pageSize: number;
};

/** Журнал действий: `GET /admin/audit?entity&entityId&userId&page&pageSize`. */
export async function getAdminAudit(params?: {
  entity?: string;
  entityId?: number;
  userId?: number;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<AuditPage>> {
  const query = new URLSearchParams();

  if (params?.entity?.trim()) query.set('entity', params.entity.trim());
  if (params?.entityId) query.set('entityId', String(params.entityId));
  if (params?.userId) query.set('userId', String(params.userId));
  query.set('page', String(params?.page ?? 1));
  query.set('pageSize', String(params?.pageSize ?? 20));

  return getJson<AuditPage>(`/api/v1/admin/audit?${query}`);
}

/** Ошибка приложения из журнала: код, путь, traceId и число повторов. */
export type AppErrorItem = {
  id: number;
  level: string;
  code: string;
  message: string;
  path: string | null;
  traceId: string | null;
  repeatCount: number;
  lastOccurredAt: string;
};

export type AppErrorPage = {
  items: AppErrorItem[];
  total: number;
  page: number;
  pageSize: number;
};

/** Журнал ошибок: `GET /admin/errors?level&from&to&page&pageSize`. */
export async function getAdminErrors(params?: {
  level?: string;
  from?: string;
  to?: string;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<AppErrorPage>> {
  const query = new URLSearchParams();

  if (params?.level) query.set('level', params.level);
  if (params?.from) query.set('from', params.from);
  if (params?.to) query.set('to', params.to);
  query.set('page', String(params?.page ?? 1));
  query.set('pageSize', String(params?.pageSize ?? 20));

  return getJson<AppErrorPage>(`/api/v1/admin/errors?${query}`);
}

/** Файл комплекта схемы: что именно загрузили и в каком виде оно лежит. */
export type SchemaPackageFile = {
  kind: 'Xsd' | 'Xsl' | 'Other' | string;
  path: string;
  sizeBytes: number;
  sha256?: string | null;
};

/**
 * Версия схемы с состоянием комплекта: ответ на загрузку файла
 * (`POST /admin/schema-versions`) — отдаёт файлы, хеш и число полей каталога.
 */
export type SchemaVersionDetails = {
  code: string;
  title: string;
  kind: string;
  kindTitle: string;
  effectiveFrom: string;
  publishedAt: string | null;
  isActive: boolean;
  isDefault: boolean;
  sha256?: string | null;
  entryPoint?: string | null;
  targetNamespace?: string | null;
  compileMessage?: string | null;
  compiledAt?: string | null;
  files?: SchemaPackageFile[];
  fieldCount?: number;
  registryCode?: string | null;
  effectiveTo?: string | null;
  isPublic?: boolean;
};

/**
 * Файл схемы ровно в том виде, в каком его загрузили:
 * `GET /admin/schema-versions/{code}/files/{*path}`. Хеш приходит в `ETag`.
 */
export async function downloadSchemaFileWithHash(
  code: string,
  path: string,
  kind?: DocumentKindCode
): Promise<ApiResult<{ text: string; etag: string | null }>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  try {
    const response = await fetch(
      `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/files/${path
        .split('/')
        .map(encodeURIComponent)
        .join('/')}${query}`,
      { method: 'GET', credentials: 'include', signal: AbortSignal.timeout(TIMEOUT_MS) }
    );

    if (!response.ok) return await parseErrorResult(response);

    return {
      ok: true,
      data: { text: await response.text(), etag: response.headers.get('ETag') },
    };
  } catch (error) {
    return {
      ok: false,
      error:
        error instanceof Error && error.name === 'TimeoutError'
          ? 'Сервер не ответил вовремя: попробуйте ещё раз.'
          : 'Сервер недоступен: проверьте подключение.',
      status: 0,
    };
  }
}

/** Что изменилось в каталоге полей между версиями: `state` — added/removed/changed. */
export type SchemaManifestDiffItem = {
  fieldId: string;
  state: 'added' | 'removed' | 'changed' | string;
  from?: string | null;
  to?: string | null;
};

/**
 * Сравнение каталогов двух версий: `GET /admin/schema-versions/{code}/manifest/diff?from=`.
 * Версии разных видов не сравниваются — сервер отвечает 409.
 */
export async function getSchemaManifestDiff(
  code: string,
  from: string,
  kind?: DocumentKindCode
): Promise<ApiResult<SchemaManifestDiffItem[]>> {
  const query = new URLSearchParams({ from });

  if (kind) query.set('kind', kind);

  return getJson<SchemaManifestDiffItem[]>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/manifest/diff?${query}`
  );
}

/** Каталог комплекта: что объявляет схема и что из этого ушло в словари. */
export type SchemaCatalog = {
  complexTypes: string[];
  simpleTypes: string[];
  keys: number;
  elements: string[];
  dictionaries: { code: string; name: string; values: number }[];
};

type SchemaCatalogDto = Partial<{
  complexTypes: string[];
  simpleTypes: string[];
  keys: number;
  elements: string[];
  dictionaries: { code: string; name: string; values: number }[];
}>;

export async function getSchemaCatalog(
  code: string,
  kind?: DocumentKindCode
): Promise<ApiResult<SchemaCatalog>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const result = await getJson<SchemaCatalogDto>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/catalog${query}`
  );

  if (!result.ok) return result;

  return {
    ok: true,
    data: {
      complexTypes: result.data.complexTypes ?? [],
      simpleTypes: result.data.simpleTypes ?? [],
      keys: result.data.keys ?? 0,
      elements: result.data.elements ?? [],
      dictionaries: result.data.dictionaries ?? [],
    },
  };
}

export type SchemaUploadInput = {
  /** Файл XSD: единственный источник схемы — шаблон и каталог собираются из него. */
  file: File;
  code: string;
  title: string;
  effectiveFrom: string;
  publishedAt?: string;
  registryCode?: string;
  isDefault?: boolean;
  isPublic?: boolean;
  /**
   * Вид документа. Код версии уникален внутри вида, поэтому без него сервер
   * считает схему пояснительной запиской.
   */
  kind?: DocumentKindCode;
  /** Название вида: сервер использует его для видов, которых ещё не знал. */
  kindTitle?: string;
  /**
   * Корневой элемент схемы, от которого сервер строит каталог полей. Пусто —
   * разбираются все глобальные `xs:element` верхнего уровня.
   */
  rootSection?: string;
};

/**
 * Загрузка схемы: POST /admin/schema-versions.
 *
 * Тело — multipart: файл XSD (`xsd`), вид документа и сведения о версии.
 * Каталог полей и шаблон документа сервер собирает из самой схемы, поэтому
 * архив не нужен: `manifest.json` больше не загружается.
 */
export async function uploadSchemaVersion(
  input: SchemaUploadInput
): Promise<ApiResult<SchemaVersionDetails>> {
  const form = new FormData();
  form.append('xsd', input.file);
  form.append('code', input.code.trim());
  form.append('title', input.title.trim());
  form.append('effectiveFrom', input.effectiveFrom);
  if (input.publishedAt) form.append('publishedAt', input.publishedAt);
  if (input.registryCode) form.append('registryCode', input.registryCode);
  if (input.kind) form.append('kind', input.kind);
  if (input.kindTitle) form.append('kindTitle', input.kindTitle);
  if (input.rootSection) form.append('rootSection', input.rootSection);
  form.append('isActive', 'true');
  form.append('isDefault', String(input.isDefault ?? false));
  form.append('isPublic', String(input.isPublic ?? true));

  return sendMutation<SchemaVersionDetails>('/api/v1/admin/schema-versions', {
    method: 'POST',
    body: form,
    timeoutMs: UPLOAD_TIMEOUT_MS,
  });
}

/**
 * Пересборка комплекта: POST /admin/schema-versions/{code}/compile.
 * `kind` уточняет версию, если код есть у нескольких видов документа.
 */
export async function compileSchemaVersion(
  code: string,
  kind?: DocumentKindCode
): Promise<ApiResult<{ ok: boolean; compileMessage: string | null; compiledAt: string }>> {
  const query = kind ? `?kind=${encodeURIComponent(kind)}` : '';

  return sendMutation(`/api/v1/admin/schema-versions/${encodeURIComponent(code)}/compile${query}`, {
    method: 'POST',
    timeoutMs: UPLOAD_TIMEOUT_MS,
  });
}

export type AdminOrganizationItem = {
  id: number;
  name: string;
  adminName: string | null;
  membersCount: number;
  projectsCount: number;
  documentsCount: number;
  isActive: boolean;
};

export async function getAdminOrganizations(): Promise<ApiResult<AdminOrganizationItem[]>> {
  return getJson<AdminOrganizationItem[]>('/api/v1/admin/organizations');
}

/**
 * Все документы для админки (макет 16): те же строки, что в списке документов,
 * но без ограничения организацией и с фильтром по организации.
 * Фильтры: статус, вид документа, проект, поиск по заголовку, страница.
 */
export async function getAdminDocuments(params?: {
  q?: string;
  /** Проект: сервер фильтрует по `projectId`. */
  projectId?: number;
  status?: DocumentStatusCode;
  /** Вид документа: сервер фильтрует по нему, кода версии в фильтрах нет. */
  kind?: DocumentKindCode;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<Paged<DocumentItem>>> {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.projectId !== undefined) query.set('projectId', String(params.projectId));
  if (params?.status) query.set('status', params.status);
  if (params?.kind) query.set('kind', params.kind);
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));

  const qs = query.toString();
  return getJson<Paged<DocumentItem>>(`/api/v1/admin/documents${qs ? `?${qs}` : ''}`);
}

/** Изменение схемы версии: доступность и даты (макет 14, «Изменить»). */
/**
 * Правка сведений версии. Сервер принимает **multipart** и только эти три поля:
 * комплект и каталог так не меняются — они приходят архивом.
 */
export type SchemaVersionPatch = {
  registryCode?: string | null;
  effectiveTo?: string | null;
  isPublic?: boolean;
  /** Вид документа: уточняет версию, если код есть у нескольких видов. */
  kind?: DocumentKindCode;
};

export async function updateSchemaVersion(
  code: string,
  patch: SchemaVersionPatch
): Promise<ApiResult<SchemaVersionAdminItem>> {
  const form = new FormData();
  if (patch.registryCode !== undefined) form.append('registryCode', patch.registryCode ?? '');
  if (patch.effectiveTo !== undefined) form.append('effectiveTo', patch.effectiveTo ?? '');
  if (patch.isPublic !== undefined) form.append('isPublic', String(patch.isPublic));
  if (patch.kind) form.append('kind', patch.kind);

  return sendMutation<SchemaVersionAdminItem>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}`,
    { method: 'PATCH', body: form }
  );
}
