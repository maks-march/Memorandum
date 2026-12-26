import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { UserProfile } from '@/api';
import { DocumentVersionsPage } from '@/pages/DocumentVersionsPage/DocumentVersionsPage';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

const editorUser: UserProfile = {
  id: 2,
  email: 'editor@example.ru',
  fullName: 'Администратор Сервиса',
  phone: null,
  position: null,
  organizationId: 1,
  organizationName: 'ООО Проект',
  role: 'Editor',
  isServiceAdmin: true,
};

const sampleDetails = {
  document: {
    id: 10,
    projectId: 2,
    projectName: 'ЖК Северный',
    title: 'Пояснительная записка',
    organizationName: 'ООО Проект',
    author: 'Администратор Сервиса',
    status: 'draft',
    schemaCode: '01.07',
    updatedAt: '2026-12-25T22:20:00Z',
    kind: 'explanatory-note',
  },
  object: {
    objectName: 'Жилой дом',
    workType: 'Construction',
    objectKind: 'NonIndustrial',
    addressText: 'г. Екатеринбург',
    regionCode: '66',
    oktmoCode: '65701000',
    oktmoName: 'Екатеринбург',
  },
  responsible: null,
  sections: [],
  completion: { percent: 50, sections: [], filledFields: 1, totalFields: 2 },
  participants: [],
  canDownloadXml: false,
};

function withUserOutlet(user: UserProfile) {
  return function Wrapper() {
    return <Outlet context={user} />;
  };
}

describe('DocumentVersionsPage', () => {
  const fetchMock = vi.fn<typeof fetch>();
  const origShowModal = HTMLDialogElement.prototype.showModal;
  const origClose = HTMLDialogElement.prototype.close;

  beforeEach(() => {
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
    HTMLDialogElement.prototype.showModal = vi.fn(function (this: HTMLDialogElement) {
      this.setAttribute('open', '');
    });
    HTMLDialogElement.prototype.close = vi.fn(function (this: HTMLDialogElement) {
      this.removeAttribute('open');
    });
  });

  afterEach(() => {
    HTMLDialogElement.prototype.showModal = origShowModal;
    HTMLDialogElement.prototype.close = origClose;
    vi.unstubAllGlobals();
  });

  it('показывает колонку «Схема», отмечает активную версию по isCurrent и обновляет текущую версию через PUT', async () => {
    const user = userEvent.setup();
    let versionsState = [
      {
        number: 2,
        createdAt: '2026-12-25T22:20:00Z',
        updatedAt: '2026-12-25T22:20:00Z',
        createdBy: 'Администратор Сервиса',
        comment: 'На новой схеме',
        isAuto: false,
        status: 'draft',
        schemaCode: '01.08',
        isCurrent: false,
      },
      {
        number: 1,
        createdAt: '2026-12-25T22:18:00Z',
        updatedAt: '2026-12-25T22:18:00Z',
        createdBy: 'Администратор Сервиса',
        comment: 'Базовая редакция',
        isAuto: false,
        status: 'draft',
        schemaCode: '01.07',
        isCurrent: true,
      },
    ];

    fetchMock.mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      const method = (init?.method ?? 'GET').toUpperCase();
      if (url.includes('/api/v1/auth/csrf')) return jsonResponse({ token: 'csrf' });
      if (url.endsWith('/versions') && method === 'GET') return jsonResponse(versionsState);
      if (url.endsWith('/versions/1') && method === 'PUT') {
        const body = typeof init?.body === 'string' ? (JSON.parse(init.body) as { comment?: string }) : {};
        versionsState = versionsState.map((v) =>
          v.number === 1
            ? { ...v, comment: body.comment || v.comment, updatedAt: '2026-12-26T12:00:00Z' }
            : v
        );
        return jsonResponse(versionsState.find((v) => v.number === 1));
      }
      if (url.endsWith('/versions/2/restore') && method === 'POST') {
        versionsState = versionsState.map((v) => ({ ...v, isCurrent: v.number === 2 }));
        return jsonResponse({
          ...sampleDetails,
          document: { ...sampleDetails.document, schemaCode: '01.08' },
        });
      }
      return jsonResponse(sampleDetails);
    });

    render(
      <MemoryRouter initialEntries={['/documents/10/versions']}>
        <Routes>
          <Route element={withUserOutlet(editorUser)()}>
            <Route path="/documents/:id/versions" element={<DocumentVersionsPage />} />
            <Route path="/documents/:id/edit" element={<div>Экран редактора</div>} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('ред. 1 - Базовая редакция')).toBeInTheDocument();
    });

    // Есть колонка «Схема» и бейджи 01.07 / 01.08
    expect(screen.getByRole('columnheader', { name: 'Схема' })).toBeInTheDocument();
    expect(screen.getByText('01.07')).toBeInTheDocument();
    expect(screen.getByText('01.08')).toBeInTheDocument();

    // Текущая метка стоит на ред. 1 (по isCurrent: true), а не на верхней строке (ред. 2)
    const row1 = screen.getByText('ред. 1 - Базовая редакция').closest('tr')!;
    const row2 = screen.getByText('ред. 2 - На новой схеме').closest('tr')!;
    expect(within(row1).getByText('Текущая')).toBeInTheDocument();
    expect(within(row2).getByRole('button', { name: 'Выбрать' })).toBeInTheDocument();

    // В карточке ровно 3 целевые кнопки
    expect(screen.getByRole('button', { name: 'Загрузить текущую версию' })).toBeInTheDocument();
    const updateBtn = screen.getByRole('button', { name: 'Обновить текущую версию' });
    expect(updateBtn).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Сохранить новую версию' })).toBeInTheDocument();

    // Обновление текущей версии вызывает PUT /versions/1
    await user.type(screen.getByLabelText('Комментарий:'), 'Исправлена смета');
    await user.click(updateBtn);

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('/api/v1/documents/10/versions/1'),
        expect.objectContaining({ method: 'PUT' })
      );
    });
    expect(screen.getByText(/Обновлена текущая версия \(ред\. 1, схема 01\.07\)/i)).toBeInTheDocument();

    // Переключение на ред. 2 открывает диалог без обещания автоснапшота и не создаёт ред. 3
    await user.click(within(row2).getByRole('button', { name: 'Выбрать' }));
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByText(/Новая запись в истории при этом не создаётся/i)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Выбрать' }));

    await waitFor(() => {
      expect(screen.getByText(/Выбрана версия ред\. 2 \(схема 01\.08\)/i)).toBeInTheDocument();
    });

    // Кнопка «Загрузить текущую версию» восстанавливает снимок текущей версии и открывает редактор
    await user.click(screen.getByRole('button', { name: 'Загрузить текущую версию' }));
    await waitFor(() => {
      expect(screen.getByText('Экран редактора')).toBeInTheDocument();
    });
  });
});
