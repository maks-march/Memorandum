import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { clearCurrentUserCache } from '@/api';
import { DashboardLayout } from '@/components/layout/DashboardLayout/DashboardLayout';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('DashboardLayout RBAC & Auth Guard', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearCurrentUserCache();
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('перенаправляет неавторизованного пользователя на /login', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));

    render(
      <MemoryRouter initialEntries={['/projects']}>
        <Routes>
          <Route path="/login" element={<div>Login Redirected</div>} />
          <Route element={<DashboardLayout />}>
            <Route path="/projects" element={<div>Projects View</div>} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Login Redirected')).toBeInTheDocument();
    });
  });

  it('показывает «Администрирование» для ServiceAdmin и пускает на /admin', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({
        id: 1,
        email: 'admin@example.ru',
        fullName: 'Админ Сервиса',
        phone: null,
        position: null,
        organizationId: 1,
        organizationName: 'ООО Проект',
        role: 1,
        isServiceAdmin: true,
      })
    );

    render(
      <MemoryRouter initialEntries={['/admin']}>
        <Routes>
          <Route element={<DashboardLayout />}>
            <Route path="/projects" element={<div>Projects View</div>} />
            <Route path="/admin" element={<div>Admin Panel Marker</div>} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Admin Panel Marker')).toBeInTheDocument();
    });
    expect(screen.getByRole('link', { name: 'Администрирование' })).toBeInTheDocument();
  });

  it('скрывает «Администрирование» для OrgAdmin (не ServiceAdmin) и редиректит с /admin на /projects', async () => {
    fetchMock.mockResolvedValueOnce(
      jsonResponse({
        id: 2,
        email: 'orgadmin@example.ru',
        fullName: 'Админ Орг',
        phone: null,
        position: null,
        organizationId: 2,
        organizationName: 'ООО Тест',
        role: 1,
        isServiceAdmin: false,
      })
    );

    render(
      <MemoryRouter initialEntries={['/admin']}>
        <Routes>
          <Route element={<DashboardLayout />}>
            <Route path="/projects" element={<div>Projects View</div>} />
            <Route path="/admin" element={<div>Admin Panel Marker</div>} />
          </Route>
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText('Projects View')).toBeInTheDocument();
    });
    expect(screen.queryByText('Admin Panel Marker')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Администрирование' })).not.toBeInTheDocument();
  });
});
