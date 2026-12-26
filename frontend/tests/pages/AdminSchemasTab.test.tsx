import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setCachedCsrfToken } from '@/api/client';
import { AdminSchemasTab } from '@/pages/AdminPage/AdminSchemasTab';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('AdminSchemasTab', () => {
  const fetchMock = vi.fn<typeof fetch>();
  const origShowModal = HTMLDialogElement.prototype.showModal;
  const origClose = HTMLDialogElement.prototype.close;

  beforeEach(() => {
    setCachedCsrfToken('csrf-schemas');
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();

    HTMLDialogElement.prototype.showModal = vi.fn(function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    });
    HTMLDialogElement.prototype.close = vi.fn(function (this: HTMLDialogElement) {
      this.removeAttribute('open');
    });
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  afterEach(() => {
    HTMLDialogElement.prototype.showModal = origShowModal;
    HTMLDialogElement.prototype.close = origClose;
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it('не отправляет пустой effectiveTo при сохранении и показывает ошибку прямо внутри диалога', async () => {
    let patchBody: FormData | null = null;
    fetchMock.mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      if (url.includes('/api/v1/admin/schema-versions/01.08/compile')) {
        return jsonResponse(
          { title: 'Ошибка компиляции', detail: 'Схема не скомпилировалась', status: 422 },
          422
        );
      }
      if (url.includes('/api/v1/admin/schema-versions/01.08') && init?.method === 'PATCH') {
        patchBody = init.body as FormData;
        return jsonResponse({ code: '01.08', isPublic: true });
      }
      if (url.includes('/api/v1/admin/schema-versions')) {
        return jsonResponse([
          {
            code: '01.08',
            title: 'Редакция 01.08',
            kind: 'explanatory-note',
            kindTitle: 'Пояснительная записка',
            effectiveFrom: '2026-12-20T00:00:00Z',
            effectiveTo: null,
            publishedAt: '2026-12-20T00:00:00Z',
            uploadedByName: 'Админ',
            isActive: true,
            isDefault: false,
            isPublic: false,
            registryCode: null,
            isRunnable: true,
            compileMessage: null,
            documentsCount: 0,
          },
          {
            code: '01.07',
            title: 'Редакция 01.07',
            kind: 'explanatory-note',
            kindTitle: 'Пояснительная записка',
            effectiveFrom: '2026-01-01T00:00:00Z',
            effectiveTo: null,
            publishedAt: '2026-01-01T00:00:00Z',
            uploadedByName: 'Система',
            isActive: true,
            isDefault: true,
            isPublic: true,
            registryCode: 'П9.5',
            isRunnable: true,
            compileMessage: null,
            documentsCount: 0,
          },
        ]);
      }
      return jsonResponse({}, 404);
    });

    const onActionError = vi.fn();
    render(<AdminSchemasTab onActionError={onActionError} />);

    expect(await screen.findByText('01.08')).toBeInTheDocument();
    expect(screen.getByText('(по умолчанию)')).toBeInTheDocument();

    const editButtons = screen.getAllByRole('button', { name: 'Изменить' });
    await userEvent.click(editButtons[0]);

    // Пересборка с ошибкой 422 должна показать алерт внутри диалога, а не под ним
    await userEvent.click(screen.getByRole('button', { name: 'Пересобрать' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Схема не скомпилировалась');

    // Сохранение с пустым effectiveTo не должно добавлять пустой ключ effectiveTo в FormData
    await userEvent.click(screen.getByRole('radio', { name: 'Для всех пользователей' }));
    await userEvent.click(screen.getByRole('button', { name: 'Сохранить' }));

    await waitFor(() => {
      expect(patchBody).not.toBeNull();
    });
    expect(patchBody!.has('effectiveTo')).toBe(false);
    expect(patchBody!.get('isPublic')).toBe('true');

    // Для схемы по умолчанию кнопка «Удалить» заблокирована
    await userEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[1]);
    expect(screen.getByRole('button', { name: 'Удалить' })).toBeDisabled();
  });

  it('показывает backend 409 и перечитывает перечень после гонки при удалении, а также позволяет назначить схему по умолчанию', async () => {
    let defaultRequestedUrl: string | null = null;
    let schemasLoadCount = 0;

    fetchMock.mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      if (url.includes('/api/v1/admin/schema-versions/03/default') && init?.method === 'POST') {
        defaultRequestedUrl = url;
        return jsonResponse({ code: '03', isDefault: true });
      }
      if (url.includes('/api/v1/admin/schema-versions/03') && init?.method === 'DELETE') {
        return jsonResponse(
          { title: 'Конфликт', detail: 'По версии теперь есть документы.', status: 409 },
          409
        );
      }
      if (url.includes('/api/v1/admin/schema-versions')) {
        schemasLoadCount += 1;
        return jsonResponse([
          {
            code: '01',
            title: 'Версия 1',
            kind: 'note',
            kindTitle: 'Записка',
            effectiveFrom: '2025-01-01T00:00:00Z',
            effectiveTo: null,
            publishedAt: '2025-01-01T00:00:00Z',
            uploadedByName: null,
            isActive: true,
            isDefault: true,
            isPublic: true,
            registryCode: null,
            isRunnable: true,
            compileMessage: null,
            documentsCount: 0,
          },
          {
            code: '02',
            title: 'Версия 2',
            kind: 'note',
            kindTitle: 'Записка',
            effectiveFrom: '2025-02-01T00:00:00Z',
            effectiveTo: null,
            publishedAt: '2025-02-01T00:00:00Z',
            uploadedByName: null,
            isActive: true,
            isDefault: false,
            isPublic: true,
            registryCode: null,
            isRunnable: true,
            compileMessage: null,
            documentsCount: 2,
          },
          {
            code: '03',
            title: 'Версия 3',
            kind: 'note',
            kindTitle: 'Записка',
            effectiveFrom: '2025-03-01T00:00:00Z',
            effectiveTo: null,
            publishedAt: '2025-03-01T00:00:00Z',
            uploadedByName: null,
            isActive: true,
            isDefault: false,
            isPublic: true,
            registryCode: null,
            isRunnable: true,
            compileMessage: null,
            documentsCount: 0,
          },
        ]);
      }
      return jsonResponse({}, 404);
    });

    const onActionError = vi.fn();
    render(<AdminSchemasTab onActionError={onActionError} />);

    expect(await screen.findByText('03')).toBeInTheDocument();

    // Используемая схема (documentsCount = 2) показывает причину и блокирует удаление
    await userEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[1]);
    expect(screen.getByRole('button', { name: 'Удалить' })).toBeDisabled();
    expect(screen.getByText(/по версии создано документов \(2\)/i)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Отмена' }));

    // Назначение по умолчанию и 409 при удалении (через inline-подтверждение, без window.confirm)
    await userEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[2]);
    await userEvent.click(screen.getByRole('button', { name: 'Назначить по умолчанию' }));
    await waitFor(() => {
      expect(defaultRequestedUrl).toContain('/api/v1/admin/schema-versions/03/default?kind=note');
    });

    await userEvent.click(screen.getByRole('button', { name: 'Удалить' }));
    await userEvent.click(screen.getByRole('button', { name: 'Подтвердить удаление' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('По версии теперь есть документы.');
    expect(schemasLoadCount).toBeGreaterThanOrEqual(2);
  });
});
