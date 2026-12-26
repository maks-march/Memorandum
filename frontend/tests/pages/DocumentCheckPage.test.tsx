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

  it('DocumentCheckPage показывает русское название блока для XSD-ошибки без fieldId и передаёт xmlPath при «Перейти»', async () => {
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
        return jsonResponse({
          schemaCode: '01.07',
          schemaTitle: '01.07',
          sections: [{ code: 'construction', title: 'Пояснительная записка', order: 1, fields: [] }],
          fields: [
            {
              fieldId: 'Construction.DesignerNote.Text.#text',
              section: 'construction',
              label: 'Текст примечания',
              kind: 'Text',
              required: false,
              dictionary: null,
              format: null,
              hint: null,
              group: 'Construction.DesignerNote.Text',
              xmlPath: '/Construction/DesignerNote/Text/#text',
              sortOrder: 1,
            },
          ],
        });
      }
      if (url.endsWith('/checks')) {
        return jsonResponse([
          {
            id: 2,
            ok: false,
            schemaCode: '01.07',
            checkedAt: '2026-12-26T12:00:00Z',
            checkedBy: 'Редактор',
            errors: [
              {
                fieldId: '',
                section: 'construction',
                code: 'xsd_incomplete',
                severity: 'Error',
                message: 'Блок «Примечание разработчика» (DesignerNote): заполнен не полностью.',
                xmlPath: '/Construction[1]/DesignerNote[1]',
                contour: 'xsd',
              },
            ],
            counts: { errors: 1, warnings: 0 },
            contours: ['fields', 'rules', 'xsd'],
            dataVersion: 1,
          },
        ]);
      }
      return jsonResponse(sampleDetails);
    });

    const { default: userEvent } = await import('@testing-library/user-event');
    const user = userEvent.setup();

    let capturedSearch = '';
    const CaptureEditRoute = () => {
      capturedSearch = window.location.search;
      return <div data-testid="edit-landed">Редактор открыт</div>;
    };

    const { useLocation } = await import('react-router-dom');
    const CaptureRouterLocation = () => {
      const loc = useLocation();
      capturedSearch = loc.search;
      return <div data-testid="edit-landed">{loc.search}</div>;
    };
    void CaptureEditRoute;

    render(
      <MemoryRouter initialEntries={['/documents/10/check']}>
        <Routes>
          <Route element={withUserOutlet(editor)()}>
            <Route path="/documents/:id/check" element={<DocumentCheckPage />} />
            <Route path="/documents/:id/edit" element={<CaptureRouterLocation />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Примечание разработчика')).toBeInTheDocument();
    });
    expect(screen.getByText('Пояснительная записка')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Перейти' }));

    await waitFor(() => {
      expect(screen.getByTestId('edit-landed')).toBeInTheDocument();
    });
    expect(capturedSearch).toContain('section=construction');
    expect(capturedSearch).toContain('xmlPath=%2FConstruction%5B1%5D%2FDesignerNote%5B1%5D');
  });

  it('DocumentCheckPage на ?run=1 вызывает POST /validate ровно один раз и блокирует «Скачать XML» при canDownloadXml=false', async () => {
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

    let validateCalls = 0;
    let checksCalls = 0;
    fetchMock.mockImplementation(async (input, init) => {
      const url = String(input);
      const method = (init?.method ?? 'GET').toUpperCase();
      if (url.includes('/api/v1/auth/csrf')) return jsonResponse({ token: 'csrf' });
      if (url.includes('/form-manifest')) {
        return jsonResponse({ schemaCode: '01.07', schemaTitle: '01.07', sections: [], fields: [] });
      }
      if (url.endsWith('/checks')) {
        checksCalls += 1;
        return jsonResponse([]);
      }
      if (url.endsWith('/validate') && method === 'POST') {
        validateCalls += 1;
        return jsonResponse({
          id: 99,
          ok: true,
          schemaCode: '01.07',
          checkedAt: '2026-12-26T12:00:00Z',
          checkedBy: 'Редактор',
          errors: [],
          counts: { errors: 0, warnings: 0 },
          contours: ['fields', 'rules', 'xsd'],
          dataVersion: 1,
        });
      }
      return jsonResponse({ ...sampleDetails, canDownloadXml: false });
    });

    render(
      <MemoryRouter initialEntries={['/documents/10/check?run=1']}>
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
    expect(validateCalls).toBe(1);
    expect(checksCalls).toBe(0);
    expect(screen.getByRole('button', { name: 'Скачать XML' })).toBeDisabled();
  });
});
