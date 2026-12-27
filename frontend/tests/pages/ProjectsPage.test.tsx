import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { UserProfile } from '@/api';
import { ProjectsPage } from '@/pages/ProjectsPage/ProjectsPage';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

const sampleProjects = {
  items: [
    {
      id: 1,
      name: 'ЖК «Тестовый»',
      objectName: 'Многоквартирный жилой дом',
      workType: 'Construction',
      objectKind: 'NonIndustrial',
      addressText: 'г. Екатеринбург',
      responsible: { id: 1, fullName: 'Иванов Иван' },
      isArchived: false,
      documentsCount: 2,
      createdAt: '2026-12-19T10:00:00Z',
    },
  ],
  total: 1,
  page: 1,
  pageSize: 20,
};

function withUserOutlet(user: UserProfile) {
  return function Wrapper() {
    return <Outlet context={user} />;
  };
}

describe('ProjectsPage RBAC', () => {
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
    fetchMock.mockImplementation(async (input) => {
      const url = String(input);
      if (url.includes('/api/v1/organizations/current/members')) {
        return jsonResponse([
          { userId: 1, fullName: 'Иванов Иван', email: 'ivanov@example.ru', role: 'OrgAdmin', position: null, isActive: true },
        ]);
      }
      return jsonResponse(sampleProjects);
    });
  });

  afterEach(() => {
    HTMLDialogElement.prototype.showModal = origShowModal;
    HTMLDialogElement.prototype.close = origClose;
    vi.unstubAllGlobals();
  });

  it('скрывает кнопку «Новый проект» для Наблюдателя (Viewer)', async () => {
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

    render(
      <MemoryRouter initialEntries={['/projects']}>
        <Routes>
          <Route element={withUserOutlet(viewer)()}>
            <Route path="/projects" element={<ProjectsPage />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('ЖК «Тестовый»')).toBeInTheDocument();
    });
    expect(screen.queryByRole('link', { name: 'Новый проект' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Изменить' })).not.toBeInTheDocument();
  });

  it('показывает «Новый проект» и «Изменить» для Editor, но скрывает «Удалить» (только OrgAdmin)', async () => {
    const user = userEvent.setup();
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

    render(
      <MemoryRouter initialEntries={['/projects']}>
        <Routes>
          <Route element={withUserOutlet(editor)()}>
            <Route path="/projects" element={<ProjectsPage />} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('ЖК «Тестовый»')).toBeInTheDocument();
    });
    expect(screen.getByRole('link', { name: 'Новый проект' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Изменить' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Удалить' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Изменить' }));
    expect(screen.getByText('Редактирование проекта')).toBeInTheDocument();
  });
});
