import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  clearCurrentUserCache,
  confirmPasswordReset,
  formatUserRoleLabel,
  getCurrentUser,
  logoutUser,
  normalizeOrganizationRole,
  requestPasswordReset,
} from '@/api/auth';
import { setCachedCsrfToken } from '@/api/client';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('api/auth', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearCurrentUserCache();
    setCachedCsrfToken('csrf-ok');
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('normalizeOrganizationRole нормализует числовые (1/2/3) и строковые роли', () => {
    expect(normalizeOrganizationRole(1)).toBe('OrgAdmin');
    expect(normalizeOrganizationRole(2)).toBe('Editor');
    expect(normalizeOrganizationRole(3)).toBe('Viewer');
    expect(normalizeOrganizationRole('OrgAdmin')).toBe('OrgAdmin');
    expect(normalizeOrganizationRole('Editor')).toBe('Editor');
    expect(normalizeOrganizationRole('Viewer')).toBe('Viewer');
    expect(normalizeOrganizationRole(null)).toBeNull();
  });

  it('formatUserRoleLabel возвращает русские названия ролей', () => {
    expect(formatUserRoleLabel({ role: 'Editor', isServiceAdmin: true })).toBe('Администратор');
    expect(formatUserRoleLabel({ role: 'OrgAdmin', isServiceAdmin: false })).toBe('Администратор');
    expect(formatUserRoleLabel({ role: 'Editor', isServiceAdmin: false })).toBe('Редактор');
    expect(formatUserRoleLabel({ role: 'Viewer', isServiceAdmin: false })).toBe('Наблюдатель');
  });

  it('requestPasswordReset и confirmPasswordReset используют реальный контракт PasswordChangeController', async () => {
    fetchMock
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));

    const reqRes = await requestPasswordReset('user@example.ru');
    expect(reqRes.ok).toBe(true);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/v1/auth/change-password');

    const confRes = await confirmPasswordReset({
      userId: 7,
      code: '123456',
      newPassword: 'NewPassword123!',
    });
    expect(confRes.ok).toBe(true);
    expect(fetchMock.mock.calls[1][0]).toBe('/api/v1/auth/change-password/7?code=123456');
    const body = JSON.parse(String((fetchMock.mock.calls[1][1] as RequestInit).body));
    expect(body).toEqual({ newPassword: 'NewPassword123!' });
  });

  it('getCurrentUser дедуплицирует параллельные вызовы и сбрасывает кеш при logoutUser', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({
        id: 1,
        email: 'admin@example.ru',
        fullName: 'Админ',
        phone: null,
        position: null,
        organizationId: 1,
        organizationName: 'ООО Проект',
        role: 1,
        isServiceAdmin: true,
      })
    );

    const [u1, u2] = await Promise.all([getCurrentUser(), getCurrentUser()]);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(u1?.role).toBe('OrgAdmin');
    expect(u2?.isServiceAdmin).toBe(true);

    sessionStorage.setItem('memorandum_org_invite_code', '{"code":"TEST1234"}');
    sessionStorage.setItem('memorandum_draft_backup_1', '{"object":{"name":"draft"}}');
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await logoutUser();
    expect(sessionStorage.getItem('memorandum_org_invite_code')).toBeNull();
    expect(sessionStorage.getItem('memorandum_draft_backup_1')).toBeNull();

    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));
    const afterLogout = await getCurrentUser();
    expect(afterLogout).toBeNull();
  });
});
