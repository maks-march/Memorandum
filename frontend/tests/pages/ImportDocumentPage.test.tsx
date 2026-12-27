import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { clearSchemaCaches } from '@/api';
import { ImportDocumentPage } from '@/pages/ImportDocumentPage/ImportDocumentPage';

vi.mock('@/components/layout/DashboardLayout/DashboardLayout', () => ({
  useDashboardUser: () => ({
    id: 1,
    email: 'admin@example.ru',
    fullName: 'Администратор',
    role: 'OrgAdmin',
    isServiceAdmin: true,
    organizationId: 1,
  }),
}));

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('ImportDocumentPage', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearSchemaCaches();
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockImplementation(async (input) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      if (url.includes('/api/v1/auth/csrf')) return jsonResponse({ token: 'csrf-token' });
      if (url.includes('/api/v1/projects/7/documents/import')) {
        return jsonResponse(
          {
            documentId: 42,
            importId: 10,
            detectedSchemaCode: '01.06',
            importedFields: 18,
            warnings: [],
            partial: false,
          },
          201
        );
      }
      if (url.includes('/api/v1/projects/7')) {
        return jsonResponse({ project: { id: 7, name: 'ЖК Северный' } });
      }
      if (url.includes('/api/v1/schema-versions')) {
        return jsonResponse([
          { code: '01.07', kind: 'explanatory-note', kindTitle: 'Пояснительная записка', isDefault: true, isActive: true },
          { code: '01.06', kind: 'explanatory-note', kindTitle: 'Пояснительная записка', isDefault: false, isActive: true },
        ]);
      }
      return jsonResponse({});
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('подставляет имя файла в название, позволяет изменить его, выбрать схему и отправляет title + schemaCode + kind', async () => {
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={[{ pathname: '/projects/7/documents/import', state: { projectName: 'ЖК Северный' } }]}>
        <Routes>
          <Route path="/projects/:projectId/documents/import" element={<ImportDocumentPage />} />
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByLabelText(/Определить автоматически по содержимому файла/i)).toBeChecked();
    });

    const fileInput = screen.getByLabelText(/Выберите XML-файл/i) as HTMLInputElement;
    const xmlFile = new File(['<Construction />'], 'note_draft.xml', { type: 'application/xml' });
    await user.upload(fileInput, xmlFile);

    const titleInput = screen.getByLabelText(/Название документа/i) as HTMLInputElement;
    expect(titleInput.value).toBe('note_draft');

    await user.clear(titleInput);
    await user.type(titleInput, 'Пояснительная записка — Корпус 1');
    await user.click(screen.getByLabelText(/^01\.06$/i));
    await user.click(screen.getByRole('button', { name: 'Импортировать' }));

    await waitFor(() => {
      expect(screen.getByText('Пояснительная записка — Корпус 1')).toBeInTheDocument();
      expect(screen.getByText(/Перенесено полей: 18/i)).toBeInTheDocument();
    });

    const importCall = fetchMock.mock.calls.find(([url]) =>
      String(url).includes('/api/v1/projects/7/documents/import')
    );
    expect(importCall).toBeDefined();
    const sentBody = importCall![1]?.body;
    expect(sentBody).toBeInstanceOf(FormData);
    const fd = sentBody as FormData;
    expect(fd.get('title')).toBe('Пояснительная записка — Корпус 1');
    expect(fd.get('schemaCode')).toBe('01.06');
    expect(fd.get('kind')).toBe('explanatory-note');
  });
});
