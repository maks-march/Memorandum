import {
  apiGet,
  apiMutate,
  clearCachedCsrfToken,
  setCachedCsrfToken,
  type ApiResult,
} from './client';

export type OrganizationRole = 'OrgAdmin' | 'Editor' | 'Viewer';

export const ORGANIZATION_ROLE_LABELS: Record<OrganizationRole, string> = {
  OrgAdmin: 'Администратор',
  Editor: 'Редактор',
  Viewer: 'Наблюдатель',
};

/**
 * Бэкенд возвращает роль числом (1/2/3) в /me и строкой ('OrgAdmin'/'Editor'/'Viewer')
 * в списках участников и админки. Нормализуем оба формата в единый строковый тип.
 */
export function normalizeOrganizationRole(raw: unknown): OrganizationRole | null {
  if (raw === 1 || raw === '1' || raw === 'OrgAdmin') return 'OrgAdmin';
  if (raw === 2 || raw === '2' || raw === 'Editor') return 'Editor';
  if (raw === 3 || raw === '3' || raw === 'Viewer') return 'Viewer';
  return null;
}

function normalizeUserProfile(raw: UserProfile): UserProfile {
  return {
    ...raw,
    role: normalizeOrganizationRole(raw.role),
    isServiceAdmin: Boolean(raw.isServiceAdmin),
  };
}

export interface UserProfile {
  id: number;
  email: string;
  fullName: string;
  phone: string | null;
  position: string | null;
  organizationId: number | null;
  organizationName: string | null;
  role: OrganizationRole | null;
  isServiceAdmin: boolean;
}

export interface LoginResponse {
  user: UserProfile;
  xsrfToken?: string;
  csrfToken?: string;
}

export interface InviteCodeResponse {
  organizationId: number;
  organizationName: string;
  code: string;
  role: string;
  expiresAt: string;
}

export function formatUserRoleLabel(user: Pick<UserProfile, 'role' | 'isServiceAdmin'>): string {
  if (user.isServiceAdmin) return 'Администратор';
  if (user.role && user.role in ORGANIZATION_ROLE_LABELS) {
    return ORGANIZATION_ROLE_LABELS[user.role];
  }
  return 'Сотрудник';
}

let cachedUser: UserProfile | null | undefined;
let cachedUserTs = 0;
let userInFlight: Promise<UserProfile | null> | null = null;
const USER_CACHE_TTL_MS = 15000;

export function clearCurrentUserCache(): void {
  cachedUser = undefined;
  cachedUserTs = 0;
  userInFlight = null;
}

export async function loginUser(
  email: string,
  password: string
): Promise<ApiResult<LoginResponse>> {
  clearCachedCsrfToken();
  clearCurrentUserCache();
  const result = await apiMutate<LoginResponse>('/api/v1/auth/login', {
    method: 'POST',
    jsonBody: { email, password },
  });
  if (result.ok) {
    const nextToken = result.data.xsrfToken || result.data.csrfToken;
    if (nextToken) setCachedCsrfToken(nextToken);
    const normalized = normalizeUserProfile(result.data.user);
    cachedUser = normalized;
    cachedUserTs = Date.now();
    return {
      ok: true,
      data: {
        ...result.data,
        user: normalized,
      },
    };
  }
  return result;
}

export async function registerWithOrg(params: {
  email: string;
  password: string;
  fullName: string;
  orgName: string;
}): Promise<ApiResult<UserProfile>> {
  const res = await apiMutate<UserProfile>('/api/v1/auth/register', {
    method: 'POST',
    jsonBody: params,
  });
  return res.ok ? { ok: true, data: normalizeUserProfile(res.data) } : res;
}

export async function registerWithInvite(params: {
  code: string;
  email: string;
  password: string;
  fullName: string;
}): Promise<ApiResult<UserProfile>> {
  const res = await apiMutate<UserProfile>('/api/v1/auth/accept-invite', {
    method: 'POST',
    jsonBody: params,
  });
  return res.ok ? { ok: true, data: normalizeUserProfile(res.data) } : res;
}

/** Сгенерировать 6/8-символьный код приглашения (role: 2 = Editor, 3 = Viewer). */
export async function requestInviteCode(
  role: 2 | 3 = 2
): Promise<ApiResult<InviteCodeResponse>> {
  return apiMutate<InviteCodeResponse>('/api/v1/auth/invite-code', {
    method: 'POST',
    jsonBody: { role },
  });
}

export async function requestPasswordReset(email: string): Promise<ApiResult<void>> {
  const res = await apiMutate<void>('/api/v1/auth/change-password', {
    method: 'POST',
    jsonBody: { email },
  });
  if (!res.ok && res.status === 404) {
    return apiMutate<void>('/api/v1/auth/forgot-password', {
      method: 'POST',
      jsonBody: { email },
    });
  }
  return res;
}

export async function confirmPasswordReset(params: {
  userId: number;
  code: string;
  newPassword: string;
}): Promise<ApiResult<void>> {
  const qs = new URLSearchParams({ code: params.code }).toString();
  const res = await apiMutate<void>(
    `/api/v1/auth/change-password/${encodeURIComponent(String(params.userId))}?${qs}`,
    {
      method: 'POST',
      jsonBody: {
        newPassword: params.newPassword,
      },
    }
  );
  if (!res.ok && res.status === 404) {
    return apiMutate<void>('/api/v1/auth/reset-password', {
      method: 'POST',
      jsonBody: {
        userId: params.userId,
        code: params.code,
        newPassword: params.newPassword,
      },
    });
  }
  return res;
}

function clearSensitiveSessionStorage(): void {
  try {
    const keysToRemove: string[] = [];
    for (let i = 0; i < sessionStorage.length; i += 1) {
      const key = sessionStorage.key(i);
      if (
        key &&
        (key === 'memorandum_org_invite_code' || key.startsWith('memorandum_draft_backup_'))
      ) {
        keysToRemove.push(key);
      }
    }
    for (const key of keysToRemove) {
      sessionStorage.removeItem(key);
    }
  } catch {
    // sessionStorage недоступен — игнорируем
  }
}

export async function logoutUser(): Promise<ApiResult<void>> {
  const res = await apiMutate<void>('/api/v1/auth/logout', {
    method: 'POST',
    jsonBody: {},
  });
  clearCachedCsrfToken();
  clearCurrentUserCache();
  clearSensitiveSessionStorage();
  return res;
}

/** Получить профиль текущего пользователя (GET /api/v1/me) с дедупликацией параллельных запросов. */
export async function getCurrentUser(forceRefresh = false): Promise<UserProfile | null> {
  if (!forceRefresh && cachedUser !== undefined && Date.now() - cachedUserTs < USER_CACHE_TTL_MS) {
    return cachedUser;
  }
  if (!forceRefresh && userInFlight) {
    return userInFlight;
  }

  let request: Promise<UserProfile | null> | null = null;
  request = (async () => {
    const res = await apiGet<UserProfile>('/api/v1/me');
    const profile = res.ok ? normalizeUserProfile(res.data) : null;
    if (userInFlight === request) {
      cachedUser = profile;
      cachedUserTs = Date.now();
      userInFlight = null;
    }
    return profile;
  })();

  userInFlight = request;
  return request;
}

/** Обновить ФИО или телефон текущего пользователя (PATCH /api/v1/me). */
export async function updateCurrentUserProfile(input: {
  fullName?: string;
  phone?: string | null;
}): Promise<ApiResult<UserProfile>> {
  const res = await apiMutate<UserProfile>('/api/v1/me', {
    method: 'PATCH',
    jsonBody: input,
  });
  if (!res.ok) return res;
  const profile = normalizeUserProfile(res.data);
  cachedUser = profile;
  cachedUserTs = Date.now();
  userInFlight = null;
  return { ok: true, data: profile };
}
