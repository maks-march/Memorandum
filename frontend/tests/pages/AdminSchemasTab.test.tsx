import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { AdminSchemasTab } from '@/pages/AdminPage/AdminSchemasTab';
import {
  deleteAdminSchemaVersion,
  getAdminSchemaVersions,
  setAdminSchemaVersionDefault,
} from '@/api';

vi.mock('@/api', () => ({
  compileAdminSchemaVersion: vi.fn(),
  deleteAdminSchemaVersion: vi.fn(),
  getAdminSchemaVersions: vi.fn(),
  setAdminSchemaVersionDefault: vi.fn(),
  updateAdminSchemaVersion: vi.fn(),
}));

const schemas = [
  { code: '01', title: 'Версия 1', kind: 'note', kindTitle: 'Записка', effectiveFrom: '2025-01-01', effectiveTo: null, publishedAt: '2025-01-01', uploadedByName: null, isActive: true, isDefault: true, isPublic: true, registryCode: null, isRunnable: true, compileMessage: null, documentsCount: 0 },
  { code: '02', title: 'Версия 2', kind: 'note', kindTitle: 'Записка', effectiveFrom: '2025-02-01', effectiveTo: null, publishedAt: '2025-02-01', uploadedByName: null, isActive: true, isDefault: false, isPublic: true, registryCode: null, isRunnable: true, compileMessage: null, documentsCount: 2 },
  { code: '03', title: 'Версия 3', kind: 'note', kindTitle: 'Записка', effectiveFrom: '2025-03-01', effectiveTo: null, publishedAt: '2025-03-01', uploadedByName: null, isActive: true, isDefault: false, isPublic: true, registryCode: null, isRunnable: true, compileMessage: null, documentsCount: 0 },
];

const success = { ok: true as const, data: schemas };

beforeEach(() => {
  vi.clearAllMocks();
  vi.mocked(getAdminSchemaVersions).mockResolvedValue(success);
  vi.mocked(deleteAdminSchemaVersion).mockResolvedValue({ ok: true, data: undefined });
  vi.mocked(setAdminSchemaVersionDefault).mockResolvedValue({ ok: true, data: {} });
  vi.spyOn(window, 'confirm').mockReturnValue(true);
  if (!HTMLDialogElement.prototype.showModal) {
    HTMLDialogElement.prototype.showModal = function showModal() { this.setAttribute('open', ''); };
  }
  if (!HTMLDialogElement.prototype.close) {
    HTMLDialogElement.prototype.close = function close() { this.removeAttribute('open'); };
  }
});

afterEach(() => vi.restoreAllMocks());

describe('AdminSchemasTab', () => {
  it('показывает причины блокировки удаления для схемы по умолчанию и используемой схемы', async () => {
    render(<AdminSchemasTab onActionError={vi.fn()} />);
    await screen.findAllByRole('button', { name: 'Назначить по умолчанию' });

    const editButtons = screen.getAllByRole('button', { name: 'Изменить' });
    fireEvent.click(editButtons[0]);
    expect(screen.getByRole('button', { name: 'Удалить' })).toBeDisabled();
    expect(screen.getByText(/Сначала закройте это окно и назначьте по умолчанию другую активную версию/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Отмена' }));
    fireEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[1]);
    expect(screen.getByRole('button', { name: 'Удалить' })).toBeDisabled();
    expect(screen.getByText(/по версии создано документов \(2\)/)).toBeInTheDocument();
  });

  it('показывает backend 409 и перечитывает перечень после гонки при удалении', async () => {
    const onActionError = vi.fn();
    vi.mocked(deleteAdminSchemaVersion).mockResolvedValue({
      ok: false, status: 409, error: 'Конфликт', detail: 'По версии теперь есть документы.',
    });
    render(<AdminSchemasTab onActionError={onActionError} />);
    await screen.findAllByRole('button', { name: 'Назначить по умолчанию' });
    fireEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[2]);
    fireEvent.click(screen.getByRole('button', { name: 'Удалить' }));

    await waitFor(() => expect(onActionError).toHaveBeenCalledWith('По версии теперь есть документы.'));
    expect(deleteAdminSchemaVersion).toHaveBeenCalledWith('03', 'note');
    expect(getAdminSchemaVersions).toHaveBeenCalledTimes(2);
  });

  it('предлагает явное назначение активной версии по умолчанию', async () => {
    render(<AdminSchemasTab onActionError={vi.fn()} />);
    await screen.findAllByRole('button', { name: 'Назначить по умолчанию' });
    fireEvent.click(screen.getAllByRole('button', { name: 'Изменить' })[2]);
    fireEvent.click(screen.getByRole('button', { name: 'Назначить эту версию по умолчанию' }));
    await waitFor(() => expect(setAdminSchemaVersionDefault).toHaveBeenCalledWith('03', 'note'));
    expect(window.confirm).toHaveBeenCalled();
  });
});
