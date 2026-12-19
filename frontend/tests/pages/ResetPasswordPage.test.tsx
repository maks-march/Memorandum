import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setCachedCsrfToken } from '@/api';
import { ResetPasswordPage } from '@/pages/ResetPasswordPage/ResetPasswordPage';

describe('ResetPasswordPage', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    setCachedCsrfToken('csrf-ok');
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('валидирует 6-значный код и длину пароля при ручном вводе', async () => {
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={['/reset-password']}>
        <Routes>
          <Route path="/reset-password" element={<ResetPasswordPage />} />
        </Routes>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText('Код из письма'), '123');
    await user.type(screen.getByLabelText('Идентификатор пользователя из письма'), '7');
    await user.type(screen.getByLabelText('Новый пароль'), 'NewPassword123!');
    await user.type(screen.getByLabelText('Подтвердите пароль'), 'NewPassword123!');
    await user.click(screen.getByRole('button', { name: /Подтвердить/i }));

    expect(screen.getByRole('alert')).toHaveTextContent('Код подтверждения должен состоять из 6 цифр.');
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('поддерживает маршрут /change-password/:userId?code=... и отображает attemptsLeft при ошибке', async () => {
    const user = userEvent.setup();
    fetchMock.mockResolvedValueOnce(
      new Response(
        JSON.stringify({
          title: 'Некорректный запрос',
          status: 400,
          code: 'RESET_CODE_INVALID',
          detail: 'Неверный код.',
          details: { attemptsLeft: 2 },
        }),
        { status: 400, headers: { 'Content-Type': 'application/problem+json' } }
      )
    );

    render(
      <MemoryRouter initialEntries={['/change-password/7?code=654321']}>
        <Routes>
          <Route path="/change-password/:userId" element={<ResetPasswordPage />} />
        </Routes>
      </MemoryRouter>
    );

    // При валидных параметрах URL скрыты поля ручного ввода кода/ID
    expect(screen.queryByLabelText('Код из письма')).not.toBeInTheDocument();

    await user.type(screen.getByLabelText('Новый пароль'), 'NewPassword123!');
    await user.type(screen.getByLabelText('Подтвердите пароль'), 'NewPassword123!');
    await user.click(screen.getByRole('button', { name: /Подтвердить/i }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Неверный код. (осталось попыток: 2)');
    });
    expect(fetchMock.mock.calls[0][0]).toBe('/api/v1/auth/change-password/7?code=654321');
  });

  it('перенаправляет на /login после успешной смены пароля (204)', async () => {
    const user = userEvent.setup();
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));

    render(
      <MemoryRouter initialEntries={['/reset-password?userId=7&code=123456']}>
        <Routes>
          <Route path="/reset-password" element={<ResetPasswordPage />} />
          <Route path="/login" element={<div>Login Page Marker</div>} />
        </Routes>
      </MemoryRouter>
    );

    await user.type(screen.getByLabelText('Новый пароль'), 'StrongPass123!');
    await user.type(screen.getByLabelText('Подтвердите пароль'), 'StrongPass123!');
    await user.click(screen.getByRole('button', { name: /Подтвердить/i }));

    await waitFor(() => {
      expect(screen.getByText('Login Page Marker')).toBeInTheDocument();
    });
  });
});
