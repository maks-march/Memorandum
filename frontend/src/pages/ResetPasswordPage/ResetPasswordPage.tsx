import React, { useEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { confirmPasswordReset } from '@/api';
import styles from './ResetPasswordPage.module.css';

/**
 * Экран «Восстановление пароля - новый пароль» (строго по фрейму Figma node-id=6-813).
 * Поддерживает маршруты `/reset-password?userId=7&code=123456` и `/change-password/7?code=123456`,
 * а также ручной ввод 6-значного кода и ID из письма/лога сервера.
 */
export const ResetPasswordPage: React.FC = () => {
  const navigate = useNavigate();
  const { userId: routeUserId } = useParams<{ userId?: string }>();
  const [searchParams] = useSearchParams();

  const urlUserId = Number(
    routeUserId || searchParams.get('userId') || searchParams.get('uid') || ''
  );
  const urlCode = searchParams.get('code') || searchParams.get('token') || '';
  const hasLinkParams = Number.isInteger(urlUserId) && urlUserId > 0 && /^\d{6}$/.test(urlCode.trim());

  const [codeInput, setCodeInput] = useState(urlCode);
  const [userIdInput, setUserIdInput] = useState(
    Number.isInteger(urlUserId) && urlUserId > 0 ? String(urlUserId) : ''
  );
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  useEffect(() => {
    document.title = 'Новый пароль | Memorandum';
  }, []);

  const handleSubmit = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setError(null);

    const parsedUserId = Number(userIdInput.trim());
    const trimmedCode = codeInput.trim();

    if (!Number.isInteger(parsedUserId) || parsedUserId <= 0 || !trimmedCode) {
      setError('Перейдите по ссылке из письма или укажите код восстановления.');
      return;
    }
    if (!/^\d{6}$/.test(trimmedCode)) {
      setError('Код подтверждения должен состоять из 6 цифр.');
      return;
    }
    if (newPassword.length < 8) {
      setError('Пароль должен быть не короче 8 символов');
      return;
    }
    if (newPassword !== confirmPassword) {
      setError('Пароли не совпадают');
      return;
    }

    setIsSubmitting(true);
    const result = await confirmPasswordReset({
      userId: parsedUserId,
      code: trimmedCode,
      newPassword,
    });
    setIsSubmitting(false);

    if (!result.ok) {
      const attemptsLeft = result.problem?.details?.attemptsLeft;
      const suffix =
        typeof attemptsLeft === 'number' ? ` (осталось попыток: ${attemptsLeft})` : '';
      setError(`${result.error}${suffix}`);
      return;
    }

    navigate('/login', {
      state: { notice: 'Пароль обновлён. Войдите с новым паролем.' },
    });
  };

  return (
    <section className={styles.wrapper}>
      <h1 className={styles.title}>Восстановление доступа</h1>

      <form className={styles.form} onSubmit={handleSubmit} noValidate>
        {!hasLinkParams && (
          <>
            <div className={styles.field}>
              <label className={styles.label} htmlFor="reset-code">
                Код из письма
              </label>
              <input
                id="reset-code"
                type="text"
                inputMode="numeric"
                className={styles.input}
                placeholder="123456"
                value={codeInput}
                onChange={(e) => setCodeInput(e.target.value)}
                disabled={isSubmitting}
              />
            </div>

            <div className={styles.field}>
              <label className={styles.label} htmlFor="reset-userid">
                Идентификатор пользователя из письма
              </label>
              <input
                id="reset-userid"
                type="text"
                inputMode="numeric"
                className={styles.input}
                placeholder="ID"
                value={userIdInput}
                onChange={(e) => setUserIdInput(e.target.value)}
                disabled={isSubmitting}
              />
            </div>
          </>
        )}

        <div className={styles.field}>
          <label className={styles.label} htmlFor="reset-password">
            Новый пароль
          </label>
          <input
            id="reset-password"
            type="password"
            autoComplete="new-password"
            className={styles.input}
            placeholder="••••••••"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            disabled={isSubmitting}
          />
        </div>

        <div className={styles.field}>
          <label className={styles.label} htmlFor="reset-confirm-password">
            Подтвердите пароль
          </label>
          <input
            id="reset-confirm-password"
            type="password"
            autoComplete="new-password"
            className={styles.input}
            placeholder="••••••••"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            disabled={isSubmitting}
          />
        </div>

        {error && (
          <p className={styles.errorText} role="alert">
            {error}
          </p>
        )}

        <button
          type="submit"
          className={styles.submitButton}
          disabled={isSubmitting}
        >
          {isSubmitting ? 'Сохранение...' : 'Подтвердить и вернуться ко входу'}
        </button>

        <div className={styles.retryWrap}>
          <Link to="/forgot-password" className={styles.retryLink}>
            Запросить новый код
          </Link>
          <span aria-hidden="true"> · </span>
          <Link to="/login" className={styles.retryLink}>
            Вернуться ко входу
          </Link>
        </div>
      </form>
    </section>
  );
};

export default ResetPasswordPage;
