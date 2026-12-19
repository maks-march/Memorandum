import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { UserProfile } from '@/api';
import { DocumentCheckPage } from '@/pages/DocumentCheckPage/DocumentCheckPage';
import { DocumentPreviewPage } from '@/pages/DocumentPreviewPage/DocumentPreviewPage';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

const sampleDetails = {
  document: {
    id: 10,
    projectId: 2,
    projectName: 'ЖК Северный',
    title: 'Пояснительная записка',
    organizationName: 'ООО Проект',
    author: 'Иванов И.И.',
    status: 'verified',
    schemaCode: '01.07',
    updatedAt: '2026-12-19T12:00:00Z',
    kind: 'explanatory-note',
  },
  object: {
    objectName: 'Жилой дом',
    workType: 'MajorRepair',
    objectKind: 'NonIndustrial',
    addressText: 'г. Екатеринбург',
    regionCode: '66',
    oktmoCode: '65701000',
    oktmoName: 'Екатеринбург',
  },
  responsible: null,
  sections: [{ code: 'object', title: 'Сведения об объекте', filled: true, dataJson: '{}' }],
  completion: { percent: 100, sections: [], filledFields: 1, totalFields: 1 },
  participants: [],
  canDownloadXml: true,
};

function withUserOutlet(user: UserProfile) {
  return function Wrapper() {
    return <Outlet context={user} />;
  };
}

describe('DocumentCheckPage & DocumentPreviewPage', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('DocumentCheckPage для Viewer не запускает POST /validate и скрывает «Проверить повторно»', async () => {
    const viewer: UserProfile = {
      id: 6,
      email: 'viewer@example.ru',
      fullName: 'Наблюдатель',
      phone: null,
      position: null,
      organizationId: 1,
      organizationName: 'ООО Проект',
      role: 'Viewer',
      isServiceAdmin: false,
    };

    fetchMock.mockImplementation(async (input) => {
      const url = String(input);
      if (url.includes('/form-manifest')) {
        return jsonResponse({ schemaCode: '01.07', schemaTitle: '01.07', sections: [], fields: [] });
      }
      if (url.endsWith('/checks')) {
        return jsonResponse([]);
      }
      return jsonResponse(sampleDetails);
    });

    render(
      <MemoryRouter initialEntries={['/documents/10/check']}>
        <Routes>
          <Route element={withUserOutlet(viewer)()}>
            <Route path="/documents/:id/check" element={<DocumentCheckPage />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Проверки документа ещё не выполнялись.')).toBeInTheDocument();
    });
    expect(screen.queryByRole('button', { name: /Проверить повторно/i })).not.toBeInTheDocument();
    const postCalls = fetchMock.mock.calls.filter((c) => (c[1] as RequestInit | undefined)?.method === 'POST');
    expect(postCalls).toHaveLength(0);
  });

  it('DocumentCheckPage показывает успех при ok:true даже если есть неблокирующие Warning', async () => {
    const editor: UserProfile = {
      id: 2,
      email: 'editor@example.ru',
      fullName: 'Редактор',
      phone: null,
      position: null,
      organizationId: 1,
      organizationName: 'ООО Проект',
      role: 'Editor',
      isServiceAdmin: false,
    };

    fetchMock.mockImplementation(async (input) => {
      const url = String(input);
      if (url.includes('/form-manifest')) {
        return jsonResponse({ schemaCode: '01.07', schemaTitle: '01.07', sections: [], fields: [] });
      }
      if (url.endsWith('/checks')) {
        return jsonResponse([
          {
            id: 1,
            ok: true,
            schemaCode: '01.07',
            checkedAt: '2026-12-19T12:00:00Z',
            checkedBy: 'Редактор',
            errors: [
              {
                fieldId: '',
                section: 'extra',
                code: 'PARTIAL_CHECK',
                severity: 'Warning',
                message: 'Информационное предупреждение',
                xmlPath: '',
                contour: 'fields',
              },
            ],
            counts: { errors: 0, warnings: 1 },
            contours: ['fields', 'rules', 'xsd'],
            dataVersion: 1,
          },
        ]);
      }
      return jsonResponse(sampleDetails);
    });

    render(
      <MemoryRouter initialEntries={['/documents/10/check']}>
        <Routes>
          <Route element={withUserOutlet(editor)()}>
            <Route path="/documents/:id/check" element={<DocumentCheckPage />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Ошибок не обнаружено!')).toBeInTheDocument();
    });
    expect(screen.getByRole('button', { name: 'Скачать XML' })).toBeEnabled();
  });

  it('DocumentPreviewPage изолирует HTML в <iframe sandbox=""> и локализует коды enum', async () => {
    const viewer: UserProfile = {
      id: 6,
      email: 'viewer@example.ru',
      fullName: 'Наблюдатель',
      phone: null,
      position: null,
      organizationId: 1,
      organizationName: 'ООО Проект',
      role: 'Viewer',
      isServiceAdmin: false,
    };

    fetchMock.mockImplementation(async (input) => {
      const url = String(input);
      if (url.endsWith('/preview.html')) {
        return new Response(
          '<html><body><div>статус verified</div><td>MajorRepair</td><td>NonIndustrial</td><td>Gip</td></body></html>',
          { status: 200, headers: { 'Content-Type': 'text/html; charset=utf-8' } }
        );
      }
      return jsonResponse(sampleDetails);
    });

    render(
      <MemoryRouter initialEntries={['/documents/10/preview']}>
        <Routes>
          <Route element={withUserOutlet(viewer)()}>
            <Route path="/documents/:id/preview" element={<DocumentPreviewPage />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      const iframe = screen.getByTitle('Предпросмотр: Пояснительная записка') as HTMLIFrameElement;
      expect(iframe).toBeInTheDocument();
      expect(iframe.getAttribute('sandbox')).toBe('');
      const srcDoc = iframe.getAttribute('srcdoc') ?? '';
      expect(srcDoc).toContain('статус: проверен');
      expect(srcDoc).toContain('>Капитальный ремонт<');
      expect(srcDoc).toContain('>Непроизводственный<');
      expect(srcDoc).toContain('>ГИП<');
    });
  });
});
