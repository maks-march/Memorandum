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

export type UserProfile = {
  id: number;
  email: string;
  fullName: string;
  phone: string | null;
  position: string | null;
  organizationId: number | null;
  organizationName: string | null;
  role: string | null;
  isServiceAdmin?: boolean;
};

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

  if (result.ok) {
    const nextToken = result.data.xsrfToken || result.data.csrfToken;
    if (nextToken) {
      cachedCsrfToken = nextToken;
    }
  }

  return result;
}

export async function registerWithOrg(params: {
  email: string;
  password: string;
  fullName: string;
  orgName: string;
}): Promise<ApiResult<UserProfile>> {
  return sendMutation<UserProfile>('/api/v1/auth/register', { jsonBody: params });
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
  return result.ok ? result.data : null;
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

export async function updateOrganizationMember(
  userId: number,
  patch: { role?: OrganizationRole; position?: string | null }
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
  status: DocumentStatusCode;
  schemaCode: string;
  updatedAt: string;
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
};

export type DocumentCheck = {
  id: number;
  ok: boolean;
  schemaCode: string;
  checkedAt: string;
  checkedBy: string | null;
  errors: DocumentCheckIssue[];
  counts: { errors: number; warnings: number };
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
 */
export async function getDocuments(params?: DocumentListParams): Promise<ApiResult<Paged<DocumentItem>>> {
  const query = new URLSearchParams();

  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.status) query.set('status', params.status);
  if (params?.schemaCode) query.set('schemaCode', params.schemaCode);
  if (params?.authorId !== undefined) query.set('authorId', String(params.authorId));
  if (params?.archived !== undefined) query.set('archived', String(params.archived));
  if (params?.sort) query.set('sort', params.sort);
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));

  const qs = query.toString();
  const path =
    params?.projectId !== undefined
      ? `/api/v1/projects/${params.projectId}/documents${qs ? `?${qs}` : ''}`
      : `/api/v1/documents${qs ? `?${qs}` : ''}`;

  return getJson<Paged<DocumentItem>>(path);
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

export type SchemaVersionItem = {
  code: string;
  title: string;
  effectiveFrom: string;
  isDefault: boolean;
};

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
export async function getSchemaVersions(): Promise<ApiResult<SchemaVersionItem[]>> {
  return getJson<SchemaVersionItem[]>('/api/v1/schema-versions');
}

/** Каталог полей схемы для отбора полей редактора. */
export async function getSchemaFields(schemaCode: string): Promise<ApiResult<SchemaFieldItem[]>> {
  return getJson<SchemaFieldItem[]>(
    `/api/v1/schema-versions/${encodeURIComponent(schemaCode)}/fields`
  );
}

/** Создать пояснительную записку: проект, заголовок и версия схемы. */
export async function createDocument(
  projectId: number,
  input: { title: string; schemaCode: string }
): Promise<ApiResult<DocumentItem>> {
  return sendMutation<DocumentItem>(`/api/v1/projects/${projectId}/documents`, { jsonBody: input });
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
 * Эндпоинта на сервере ещё нет: 404 показывается как есть, локальных
 * подстановок нет — иначе экран сообщал бы об успехе вхолостую.
 */
export async function importDocumentXml(
  projectId: number,
  file: File,
  title?: string
): Promise<{ ok: true; data: ImportDocumentResult } | ImportDocumentError> {
  const formData = new FormData();
  formData.append('file', file);
  if (title?.trim()) {
    formData.append('title', title.trim());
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
