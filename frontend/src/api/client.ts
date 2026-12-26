export type ProblemDetails = {
  title?: string;
  detail?: string;
  status?: number;
  code?: string;
  errorCode?: string;
  errors?: Record<string, string[]>;
  details?: Record<string, unknown>;
  detectedSchema?: string;
  detectedSchemaCode?: string;
};

export type ApiFailure = {
  ok: false;
  error: string;
  status?: number;
  code?: string;
  detail?: string;
  fieldErrors?: Record<string, string[]>;
  problem?: ProblemDetails;
};

export type ApiResult<T> = { ok: true; data: T } | ApiFailure;

export interface PagedResponse<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

const DEFAULT_TIMEOUT_MS = 12000;

let cachedCsrfToken: string | null = null;
let csrfRefreshPromise: Promise<string | null> | null = null;
let unauthorizedHandler: (() => void) | null = null;

export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

function maybeNotifyUnauthorized(path: string, status: number): void {
  if (status !== 401 || !unauthorizedHandler) return;
  if (path.startsWith('/api/v1/auth/') || path === '/api/v1/me') return;
  unauthorizedHandler();
}

export function setCachedCsrfToken(token: string | null): void {
  cachedCsrfToken = token;
}

export function clearCachedCsrfToken(): void {
  cachedCsrfToken = null;
}

export async function ensureCsrfToken(forceRefresh = false): Promise<string | null> {
  if (!forceRefresh && cachedCsrfToken) return cachedCsrfToken;
  if (!forceRefresh && csrfRefreshPromise) return csrfRefreshPromise;

  let request: Promise<string | null> | null = null;
  request = (async () => {
    try {
      const res = await fetch('/api/v1/auth/csrf', {
        method: 'GET',
        credentials: 'include',
        headers: { Accept: 'application/json' },
        signal: AbortSignal.timeout(DEFAULT_TIMEOUT_MS),
      });
      if (!res.ok) return null;
      const data = (await res.json()) as { xsrfToken?: string; token?: string };
      const token = data.xsrfToken || data.token || null;
      if (token) cachedCsrfToken = token;
      return token;
    } catch {
      return null;
    } finally {
      if (csrfRefreshPromise === request) {
        csrfRefreshPromise = null;
      }
    }
  })();

  csrfRefreshPromise = request;
  return request;
}

function isCsrfFailure(status: number, failure: ApiFailure): boolean {
  if (status !== 400 && status !== 403) return false;
  const lowerErr = failure.error.toLowerCase();
  return (
    failure.code === 'ANTIFORGERY_TOKEN_INVALID' ||
    failure.code === 'CSRF_INVALID' ||
    lowerErr.includes('csrf') ||
    lowerErr.includes('antiforgery') ||
    lowerErr.includes('антифоржери')
  );
}

const MAX_ERROR_TEXT_LENGTH = 360;

/**
 * Очищает текст ошибки от сырого стектрейса ASP.NET Core / CLR и HTML-страниц,
 * оставляя понятное сообщение для пользователя.
 */
export function sanitizeServerError(raw: string | undefined | null, status?: number): string {
  const fallback = status ? `Ошибка сервера (HTTP ${status})` : 'Ошибка сервера';
  if (!raw) return fallback;

  let text = raw.trim();
  if (!text) return fallback;

  if (/^<!doctype\s+html|^<html\b/i.test(text)) {
    return fallback;
  }

  // Перехватываем внутренние ошибки СУБД / EF Core (не светим имена классов CLR и SQL-ограничения пользователю)
  if (/violates foreign key constraint|\b23503\b/i.test(text)) {
    return 'Операция невозможна: на запись ссылаются связанные данные.';
  }
  if (/^(?:Microsoft\.EntityFrameworkCore\.DbUpdateException|Npgsql\.PostgresException)\b/i.test(text)) {
    return status ? `Ошибка базы данных на сервере (HTTP ${status})` : 'Ошибка базы данных на сервере';
  }

  // Отрезаем стектрейс C# / JS (многострочный или в одну строку: " at Namespace.Type.Method(")
  text = text.replace(/\r?\n\s*at\s+[\s\S]*$/i, '').trim();
  const inlineStackIdx = text.search(/\s+at\s+[A-Z][\w.`+<>\[\]]+\.[A-Za-z_][\w.`+<>\[\]]*\s*\(/);
  if (inlineStackIdx > 0) {
    text = text.slice(0, inlineStackIdx).trim();
  }

  // Берём первую содержательную строку, если сервер вернул многострочный дамп
  let firstLine = text.split(/\r?\n/).map((line) => line.trim()).find(Boolean) ?? '';
  if (!firstLine) return fallback;

  // Снимаем префикс типа CLR-исключения ("Memorandum.Domain.Common.ValidationException: ...")
  const exceptionPrefix = firstLine.match(/^(?:[A-Za-z_][\w]*\.)+[A-Za-z_][\w]*Exception:\s*(.+)$/);
  if (exceptionPrefix?.[1]) {
    firstLine = exceptionPrefix[1].trim();
  }

  if (firstLine.length > MAX_ERROR_TEXT_LENGTH) {
    return `${firstLine.slice(0, MAX_ERROR_TEXT_LENGTH - 1).trimEnd()}…`;
  }
  return firstLine;
}

function extractProblemError(problem: ProblemDetails, status: number): ApiFailure {
  const code = problem.code || problem.errorCode;
  const cleanDetail = problem.detail ? sanitizeServerError(problem.detail, status) : undefined;
  if (problem.errors) {
    const firstMsg = Object.values(problem.errors).flat()[0];
    if (firstMsg) {
      return {
        ok: false,
        status,
        code,
        detail: cleanDetail,
        error: sanitizeServerError(firstMsg, status),
        fieldErrors: problem.errors,
        problem,
      };
    }
  }
  return {
    ok: false,
    status,
    code,
    detail: cleanDetail,
    error: sanitizeServerError(problem.detail || problem.title, status),
    problem,
  };
}

export async function parseErrorResponse(res: Response): Promise<ApiFailure> {
  const contentType = res.headers.get('content-type') || '';
  if (contentType.includes('json')) {
    try {
      const problem = (await res.json()) as ProblemDetails;
      return extractProblemError(problem, res.status);
    } catch {
      // Fallback below
    }
  } else if (contentType.includes('text/plain')) {
    try {
      const rawText = await res.text();
      if (rawText.trim()) {
        const clean = sanitizeServerError(rawText, res.status);
        return { ok: false, status: res.status, error: clean };
      }
    } catch {
      // Fallback below
    }
  }

  if (res.status === 401) {
    return { ok: false, status: 401, error: 'Необходима авторизация' };
  }
  if (res.status === 403) {
    return { ok: false, status: 403, error: 'Недостаточно прав для выполнения действия' };
  }
  if (res.status === 404) {
    return { ok: false, status: 404, error: 'Ресурс не найден (404)' };
  }
  if (res.status === 415) {
    return { ok: false, status: 415, error: 'Версия схемы не поддерживается' };
  }
  return { ok: false, status: res.status, error: `Ошибка сервера (HTTP ${res.status})` };
}

function networkFailure(err: unknown): ApiFailure {
  const isTimeout = err instanceof DOMException && err.name === 'TimeoutError';
  return {
    ok: false,
    error: isTimeout
      ? 'Превышено время ожидания ответа сервера'
      : 'Не удалось подключиться к серверу',
  };
}

export function unwrapPaged<T>(raw: PagedResponse<T> | T[]): PagedResponse<T> {
  if (Array.isArray(raw)) {
    return { items: raw, total: raw.length, page: 1, pageSize: raw.length || 20 };
  }
  const items = Array.isArray(raw?.items) ? raw.items : [];
  return {
    items,
    total: typeof raw?.total === 'number' ? raw.total : items.length,
    page: typeof raw?.page === 'number' ? raw.page : 1,
    pageSize: typeof raw?.pageSize === 'number' ? raw.pageSize : items.length || 20,
  };
}

export async function apiGet<T>(
  path: string,
  options?: { timeoutMs?: number; headers?: Record<string, string>; signal?: AbortSignal }
): Promise<ApiResult<T>> {
  try {
    const res = await fetch(path, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'application/json', ...options?.headers },
      signal: options?.signal ?? AbortSignal.timeout(options?.timeoutMs ?? DEFAULT_TIMEOUT_MS),
    });

    if (!res.ok) {
      const failure = await parseErrorResponse(res);
      maybeNotifyUnauthorized(path, res.status);
      return failure;
    }

    const data = (await res.json()) as T;
    return { ok: true, data };
  } catch (err) {
    return networkFailure(err);
  }
}

export async function apiGetText(
  path: string,
  options?: { accept?: string; timeoutMs?: number }
): Promise<ApiResult<string>> {
  try {
    const res = await fetch(path, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: options?.accept ?? 'text/html, text/plain, */*' },
      signal: AbortSignal.timeout(options?.timeoutMs ?? 20000),
    });

    if (!res.ok) {
      const failure = await parseErrorResponse(res);
      maybeNotifyUnauthorized(path, res.status);
      return failure;
    }

    return { ok: true, data: await res.text() };
  } catch (err) {
    return networkFailure(err);
  }
}

export async function apiMutate<TResponse>(
  path: string,
  options: {
    method?: 'POST' | 'PUT' | 'PATCH' | 'DELETE';
    body?: BodyInit | null;
    jsonBody?: unknown;
    timeoutMs?: number;
  } = {},
  isRetry = false
): Promise<ApiResult<TResponse>> {
  try {
    const csrf = await ensureCsrfToken(isRetry);
    const headers: Record<string, string> = {
      Accept: 'application/json',
    };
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
      signal: AbortSignal.timeout(options.timeoutMs ?? DEFAULT_TIMEOUT_MS),
    });

    if (!res.ok) {
      const failure = await parseErrorResponse(res);
      if (!isRetry && isCsrfFailure(res.status, failure)) {
        clearCachedCsrfToken();
        return apiMutate<TResponse>(path, options, true);
      }
      maybeNotifyUnauthorized(path, res.status);
      return failure;
    }

    if (res.status === 204) {
      return { ok: true, data: undefined as TResponse };
    }

    const contentType = res.headers.get('content-type') || '';
    if (!contentType.includes('json')) {
      return { ok: true, data: undefined as TResponse };
    }

    const data = (await res.json()) as TResponse;
    return { ok: true, data };
  } catch (err) {
    return networkFailure(err);
  }
}

export async function apiDownloadFile(
  path: string,
  fallbackFilename: string,
  options?: { method?: 'GET' | 'POST'; timeoutMs?: number },
  isRetry = false
): Promise<ApiResult<string>> {
  try {
    const method = options?.method ?? 'GET';
    const headers: Record<string, string> = {};
    if (method === 'POST') {
      const csrf = await ensureCsrfToken(isRetry);
      if (csrf) headers['X-XSRF-TOKEN'] = csrf;
    }

    const res = await fetch(path, {
      method,
      credentials: 'include',
      headers,
      signal: AbortSignal.timeout(options?.timeoutMs ?? 30000),
    });

    if (!res.ok) {
      const failure = await parseErrorResponse(res);
      if (!isRetry && method === 'POST' && isCsrfFailure(res.status, failure)) {
        clearCachedCsrfToken();
        return apiDownloadFile(path, fallbackFilename, options, true);
      }
      maybeNotifyUnauthorized(path, res.status);
      return failure;
    }

    const blob = await res.blob();
    const disposition = res.headers.get('content-disposition') || '';
    const utf8Match = disposition.match(/filename\*=UTF-8''([^;]+)/i);
    const plainMatch = disposition.match(/filename="?([^";]+)"?/i);
    let fileName = plainMatch?.[1] || fallbackFilename;
    if (utf8Match?.[1]) {
      try {
        fileName = decodeURIComponent(utf8Match[1]);
      } catch {
        fileName = plainMatch?.[1] || fallbackFilename;
      }
    }

    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);

    return { ok: true, data: fileName };
  } catch (err) {
    return networkFailure(err);
  }
}
