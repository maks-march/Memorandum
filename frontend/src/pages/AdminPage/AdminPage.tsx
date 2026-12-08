// frontend/src/pages/AdminPage/AdminPage.tsx
import React, { useEffect, useState } from 'react';
import { getCurrentUser, requestInviteCode, type InviteCode, type UserProfile } from '@/api';
import styles from './AdminPage.module.css';

type InviteRole = 'Editor' | 'Viewer';

const ROLE_LABELS: Record<InviteRole, string> = {
  Editor: 'Редактор — работает с проектами и документами',
  Viewer: 'Наблюдатель — только чтение',
};

/**
 * Экран «Администрирование»:
 * - сведения о текущем администраторе;
 * - выдача кода приглашения сотрудника (POST /api/v1/auth/invite-code).
 *   Код показывается один раз: в хранилище лежит только его хеш.
 */
export const AdminPage: React.FC = () => {
  const [user, setUser] = useState<UserProfile | null>(null);
  const [role, setRole] = useState<InviteRole>('Editor');
  const [invite, setInvite] = useState<InviteCode | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    document.title = 'Администрирование | Memorandum';
    getCurrentUser().then((u) => {
      if (u) setUser(u);
    });
  }, []);

  // Приглашать может только администратор организации: остальным сервер ответит 403.
  const isOrgAdmin = user?.role === 'OrgAdmin';
  const isServiceAdmin = user?.isServiceAdmin === true;

  const handleIssue = async () => {
    setError(null);
    setInvite(null);
    setCopied(false);
    setIsSubmitting(true);

    const result = await requestInviteCode(role);

    setIsSubmitting(false);

    if (!result.ok) {
      setError(
        result.status === 403
          ? 'Приглашать сотрудников может только администратор организации.'
          : result.error
      );
      return;
    }

    setInvite(result.data);
  };

  const handleCopy = async () => {
    if (!invite) return;

    try {
      await navigator.clipboard.writeText(invite.code);
      setCopied(true);
    } catch {
      // Буфер обмена может быть недоступен: код виден на экране, его можно переписать.
      setCopied(false);
    }
  };

  return (
    <div className={styles.container}>
      <h1 className={styles.title}>Администрирование</h1>

      <div className={styles.card}>
        <div className={styles.section}>
          <span className={styles.label}>Панель управления</span>
          <span className={styles.value}>
            Раздел администрирования системы и управления пользователями
          </span>
        </div>

        <div className={styles.section}>
          <span className={styles.label}>Текущий администратор</span>
          <span className={styles.value}>
            {user?.fullName || 'Пользователь'} ({user?.email || '—'})
          </span>
          <span className={styles.hint}>
            {user?.role ? `Роль в организации: ${user.role}` : 'Роль не определена'}
            {isServiceAdmin ? ' · сервисный администратор' : ''}
          </span>
        </div>
      </div>

      <div className={styles.card}>
        <div className={styles.section}>
          <span className={styles.label}>Приглашение сотрудника</span>
          <span className={styles.hint}>
            Код действует сутки и показывается один раз — передайте его сотруднику.
            {!isOrgAdmin && !isServiceAdmin
              ? ' Выдача кода доступна администратору организации.'
              : ''}
          </span>
        </div>

        <div className={styles.row}>
          <select
            className={styles.select}
            value={role}
            onChange={(e) => setRole(e.target.value as InviteRole)}
            aria-label="Роль приглашённого"
            disabled={isSubmitting}
          >
            {(Object.keys(ROLE_LABELS) as InviteRole[]).map((value) => (
              <option key={value} value={value}>
                {ROLE_LABELS[value]}
              </option>
            ))}
          </select>

          <button
            type="button"
            className={styles.button}
            onClick={handleIssue}
            disabled={isSubmitting}
          >
            {isSubmitting ? 'Выдача...' : 'Выдать код'}
          </button>
        </div>

        {error && (
          <p className={styles.error} role="alert">
            {error}
          </p>
        )}

        {invite && (
          <div className={styles.inviteBox}>
            <div className={styles.inviteRow}>
              <span className={styles.code}>{invite.code}</span>
              <button type="button" className={styles.linkButton} onClick={handleCopy}>
                {copied ? 'Скопировано' : 'Скопировать'}
              </button>
            </div>
            <span className={styles.hint}>
              Организация: {invite.organizationName} · роль: {invite.role} · действует до{' '}
              {new Date(invite.expiresAt).toLocaleString('ru-RU')}
            </span>
            <span className={styles.hint}>
              Сотрудник вводит код на странице «Регистрация» → «По коду приглашения».
            </span>
          </div>
        )}
      </div>
    </div>
  );
};

export default AdminPage;
