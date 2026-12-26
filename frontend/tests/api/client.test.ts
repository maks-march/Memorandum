// @vitest-environment node
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  apiGet,
  apiMutate,
  clearCachedCsrfToken,
  sanitizeServerError,
  setCachedCsrfToken,
} from '@/api/client';

function jsonResponse(body: unknown, status = 200, contentType = 'application/json'): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': contentType },
  });
}

describe('api/client', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearCachedCsrfToken();
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('получает CSRF-токен и отправляет его в заголовке X-XSRF-TOKEN', async () => {
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ xsrfToken: 'tok-1' }))
      .mockResolvedValueOnce(jsonResponse({ id: 42 }, 201));

    const res = await apiMutate<{ id: number }>('/api/v1/projects', {
      method: 'POST',
      jsonBody: { name: 'ЖК' },
    });

    expect(res).toEqual({ ok: true, data: { id: 42 } });
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const secondCallInit = fetchMock.mock.calls[1][1] as RequestInit;
    expect((secondCallInit.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('tok-1');
  });

  it('автоматически перевыпускает CSRF и повторяет запрос при HTTP 400 ANTIFORGERY_TOKEN_INVALID', async () => {
    setCachedCsrfToken('stale-token');

    fetchMock
      .mockResolvedValueOnce(
        jsonResponse(
          {
            title: 'Ошибка проверки антифоржери-токена',
            status: 400,
            code: 'ANTIFORGERY_TOKEN_INVALID',
            detail: 'Перевыпустите токен',
          },
          400,
          'application/problem+json'
        )
      )
      .mockResolvedValueOnce(jsonResponse({ xsrfToken: 'fresh-token' }))
      .mockResolvedValueOnce(jsonResponse({ ok: true }, 200));

    const res = await apiMutate<{ ok: boolean }>('/api/v1/projects', {
      method: 'POST',
      jsonBody: { name: 'ЖК' },
    });

    expect(res).toEqual({ ok: true, data: { ok: true } });
    expect(fetchMock).toHaveBeenCalledTimes(3);
    const retryInit = fetchMock.mock.calls[2][1] as RequestInit;
    expect((retryInit.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('fresh-token');
  });

  it('парсит ProblemDetails с details.attemptsLeft и field errors', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse(
        {
          title: 'Некорректный запрос',
          status: 400,
          code: 'RESET_CODE_INVALID',
          detail: 'Неверный код подтверждения.',
          details: { attemptsLeft: 2 },
        },
        400,
        'application/problem+json'
      )
    );

    const res = await apiGet('/api/v1/test');
    expect(res.ok).toBe(false);
    if (!res.ok) {
      expect(res.code).toBe('RESET_CODE_INVALID');
      expect(res.error).toBe('Неверный код подтверждения.');
      expect(res.problem?.details?.attemptsLeft).toBe(2);
    }
  });

  it('корректно обрабатывает 204 No Content', async () => {
    setCachedCsrfToken('tok');
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));

    const res = await apiMutate<void>('/api/v1/documents/1/archive', { method: 'POST' });
    expect(res).toEqual({ ok: true, data: undefined });
  });

  it('очищает сырой стектрейс C# и HTML-страницы ошибок', async () => {
    const rawStack =
      'Memorandum.Domain.Common.ValidationException: Поле «Название раздела» не должно быть длиннее 300 символов. at Memorandum.Domain.Common.Guard.Required(String value, String fieldName) in /src/Guard.cs:line 16';
    expect(sanitizeServerError(rawStack, 500)).toBe(
      'Поле «Название раздела» не должно быть длиннее 300 символов.'
    );
    expect(sanitizeServerError('<!DOCTYPE html><html><body>502</body></html>', 502)).toBe(
      'Ошибка сервера (HTTP 502)'
    );

    fetchMock.mockResolvedValueOnce(
      new Response(rawStack, { status: 500, headers: { 'Content-Type': 'text/plain; charset=utf-8' } })
    );
    const res = await apiGet('/api/v1/admin/schema-versions');
    expect(res.ok).toBe(false);
    if (!res.ok) {
      expect(res.error).toBe('Поле «Название раздела» не должно быть длиннее 300 символов.');
    }

    const fkDbError =
      'Microsoft.EntityFrameworkCore.DbUpdateException: An error occurred while saving the entity changes.\n ---> Npgsql.PostgresException (0x80004005): 23503: update or delete on table "schema_versions" violates foreign key constraint "fk_document_checks_schema_versions"';
    expect(sanitizeServerError(fkDbError, 500)).toBe(
      'Операция невозможна: на запись ссылаются связанные данные.'
    );
    expect(
      sanitizeServerError(
        'Microsoft.EntityFrameworkCore.DbUpdateException: An error occurred while saving.',
        500
      )
    ).toBe('Ошибка базы данных на сервере (HTTP 500)');
  });
});
