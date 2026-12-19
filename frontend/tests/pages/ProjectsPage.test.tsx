import { render, screen, waitFor } from '@testing-library/react';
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

  beforeEach(() => {
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
    fetchMock.mockResolvedValue(jsonResponse(sampleProjects));
  });

  afterEach(() => {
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
  });

  it('показывает кнопку «Новый проект» для Редактора (Editor)', async () => {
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
  });
});
