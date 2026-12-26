import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setCachedCsrfToken } from '@/api/client';
import { updateAdminSchemaVersion } from '@/api/admin';
import { generateAndDownloadXml, normalizeDocumentStatus } from '@/api/documents';
import { createProject, WORK_TYPE_LABELS } from '@/api/projects';
import { formatDateRu, formatFileSizeRu } from '@/utils/format';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('Domain API adapters & formatters', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    setCachedCsrfToken('csrf-ok');
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('createProject отправляет MajorRepair для «Капитальный ремонт»', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse(
        {
          project: {
            id: 10,
            name: 'Ремонт корпуса',
            objectName: 'Корпус 1',
            workType: 'MajorRepair',
            objectKind: 'NonIndustrial',
            addressText: '',
            responsible: { id: 1, fullName: 'Иван Иванов' },
            isArchived: false,
            documentsCount: 0,
            createdAt: '2026-12-19T00:00:00Z',
          },
        },
        201
      )
    );

    const res = await createProject({
      name: 'Ремонт корпуса',
      objectName: 'Корпус 1',
      addressText: '',
      workType: 'Капитальный ремонт',
    });

    expect(res.ok).toBe(true);
    const sent = JSON.parse(String((fetchMock.mock.calls[0][1] as RequestInit).body));
    expect(sent.workType).toBe('MajorRepair');
    expect(WORK_TYPE_LABELS.MajorRepair).toBe('Капитальный ремонт');
  });

  it('normalizeDocumentStatus корректно нормализует все форматы статусов', () => {
    expect(normalizeDocumentStatus('Draft')).toBe('draft');
    expect(normalizeDocumentStatus('Verified')).toBe('verified');
    expect(normalizeDocumentStatus('HasErrors')).toBe('has_errors');
    expect(normalizeDocumentStatus('has_errors')).toBe('has_errors');
    expect(normalizeDocumentStatus('Archived')).toBe('archived');
    expect(normalizeDocumentStatus('unknown')).toBe('draft');
  });

  it('generateAndDownloadXml для Viewer пропускает POST /xml и сразу скачивает GET /xml/download', async () => {
    const createObjectURL = vi.fn(() => 'blob:mock-url');
    const revokeObjectURL = vi.fn();
    vi.stubGlobal('URL', { ...URL, createObjectURL, revokeObjectURL });
    const clickSpy = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});

    fetchMock.mockResolvedValueOnce(
      new Response('<ExplanatoryNote />', {
        status: 200,
        headers: {
          'Content-Type': 'application/xml',
          'Content-Disposition': 'attachment; filename="PZ-01.07.xml"',
        },
      })
    );

    const res = await generateAndDownloadXml(42, 'fallback.xml', { skipBuild: true });
    expect(res).toEqual({ ok: true, data: 'PZ-01.07.xml' });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/v1/documents/42/xml/download');

    clickSpy.mockRestore();
  });

  it('updateAdminSchemaVersion конвертирует дату YYYY-MM-DD в UTC ISO для PostgreSQL timestamptz', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ code: '01.07' }, 200));

    await updateAdminSchemaVersion('01.07', {
      kind: 'explanatory-note',
      effectiveTo: '2027-01-15',
      isPublic: true,
    });

    const form = (fetchMock.mock.calls[0][1] as RequestInit).body as FormData;
    expect(form.get('effectiveTo')).toBe('2027-01-15T00:00:00Z');
  });

  it('createProject разворачивает ответ ProjectDetailsHttpResponse ({ project, documents }) и возвращает реальный id', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse(
        {
          project: {
            id: 77,
            name: 'ЖК Тестовый',
            objectName: 'Жилой дом',
            workType: 'Construction',
            objectKind: 'NonIndustrial',
            addressText: 'г. Москва',
            isArchived: false,
            documentsCount: 0,
            createdAt: '2026-12-26T10:00:00Z',
          },
          documents: { total: 0, draft: 0, verified: 0, hasErrors: 0, archived: 0 },
        },
        201
      )
    );

    const res = await createProject({
      name: 'ЖК Тестовый',
      objectName: 'Жилой дом',
      addressText: 'г. Москва',
      workType: 'Строительство',
    });

    expect(res.ok).toBe(true);
    if (res.ok) {
      expect(res.data.id).toBe(77);
      expect(res.data.name).toBe('ЖК Тестовый');
      expect(res.data.workType).toBe('Строительство');
    }
  });

  it('formatDateRu и formatFileSizeRu форматируют значения по-русски', () => {
    expect(formatDateRu('2026-06-11T00:00:00Z')).toMatch(/11\.06\.2026/);
    expect(formatDateRu(null)).toBe('—');
    expect(formatFileSizeRu(512)).toBe('512 Б');
    expect(formatFileSizeRu(2048)).toBe('2.0 КБ');
    expect(formatFileSizeRu(3 * 1024 * 1024)).toBe('3.0 МБ');
  });
});
