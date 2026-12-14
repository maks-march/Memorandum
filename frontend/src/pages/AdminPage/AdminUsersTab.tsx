// frontend/src/pages/AdminPage/AdminUsersTab.tsx
//
// Вкладка «Пользователи» (GET /admin/users): все учётные записи сервиса с
// фильтрами по организации, роли и состоянию. Перечень без страницы — экран
// показывает его одной таблицей, поиск сужает выборку.
//
// Правимое поле одно — блокировка: роль в организации меняет администратор
// организации, а не сервиса. Свою учётную запись закрыть нельзя (409 от сервера).

import React, { useCallback, useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import {
  getAdminUsers,
  setUserActive,
  ROLE_BY_NUMBER,
  type AdminUserItem,
  type UserProfile,
} from '@/api';
import { EmptyState, ErrorAlert, LoadingSkeleton, SuccessAlert } from '@/components/ui/Ui';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

const ROLE_LABELS: Record<string, string> = {
  OrgAdmin: 'Администратор организации',
  Editor: 'Редактор',
  Viewer: 'Читатель',
};

const ROLE_OPTIONS = Object.entries(ROLE_LABELS);

type AdminUsersTabProps = {
  currentUser: UserProfile | null;
  organizations: { id: number; name: string }[];
};

/** Подпись роли: код домена, а если пришёл номер — по таблице ролей. */
function roleLabel(role: string | null): string {
  if (!role) return 'Без роли';

  const code = ROLE_BY_NUMBER[Number(role)] ?? role;

  return ROLE_LABELS[code] ?? code;
}

export const AdminUsersTab: React.FC<AdminUsersTabProps> = ({ currentUser, organizations }) => {
  const [users, setUsers] = useState<AdminUserItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);

  const [query, setQuery] = useState('');
  const [orgFilter, setOrgFilter] = useState<'all' | number>('all');
  const [roleFilter, setRoleFilter] = useState<'all' | string>('all');
  const [stateFilter, setStateFilter] = useState<'all' | 'active' | 'blocked'>('all');

  const load = useCallback(async () => {
    setLoading(true);
    setFailure(null);

    const result = await getAdminUsers();

    if (result.ok) setUsers(result.data);
    else setFailure(toFailure(result));

    setLoading(false);
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 5000);

    return () => clearTimeout(timeoutId);
  }, [notice]);

  const toggle = async (user: AdminUserItem) => {
    setBusyId(user.id);
    const result = await setUserActive(user.id, !user.isActive);
    setBusyId(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setUsers((prev) => prev.map((item) => (item.id === user.id ? result.data : item)));
    setNotice(`${result.data.fullName}: доступ ${result.data.isActive ? 'открыт' : 'закрыт'}`);
  };

  const visible = useMemo(() => {
    const needle = query.trim().toLowerCase();

    return users.filter((user) => {
      const matchesQuery =
        !needle ||
        user.fullName.toLowerCase().includes(needle) ||
        user.email.toLowerCase().includes(needle);

      const roleCode = user.role ? (ROLE_BY_NUMBER[Number(user.role)] ?? user.role) : null;
      const matchesOrg = orgFilter === 'all' || user.organizationId === orgFilter;
      const matchesRole = roleFilter === 'all' || roleCode === roleFilter;
      const matchesState =
        stateFilter === 'all' || (stateFilter === 'active' ? user.isActive : !user.isActive);

      return matchesQuery && matchesOrg && matchesRole && matchesState;
    });
  }, [users, query, orgFilter, roleFilter, stateFilter]);

  if (loading) return <LoadingSkeleton blocks={2} />;
  if (failure && users.length === 0) return <ErrorAlert message={failure.message} />;

  return (
    <>
      {notice && <SuccessAlert message={notice} />}
      {failure && <ErrorAlert message={failure.message} />}

      <div className={styles.filters}>
        <input
          type="search"
          className={styles.searchInput}
          placeholder="ФИО или адрес входа"
          value={query}
          aria-label="Поиск пользователя"
          onChange={(event) => setQuery(event.target.value)}
        />

        <select
          className={styles.filterSelect}
          value={String(orgFilter)}
          aria-label="Организация"
          onChange={(event) =>
            setOrgFilter(event.target.value === 'all' ? 'all' : Number(event.target.value))
          }
        >
          <option value="all">Все организации</option>
          {organizations.map((organization) => (
            <option key={organization.id} value={organization.id}>
              {organization.name}
            </option>
          ))}
        </select>

        <select
          className={styles.filterSelect}
          value={roleFilter}
          aria-label="Роль"
          onChange={(event) => setRoleFilter(event.target.value)}
        >
          <option value="all">Все роли</option>
          {ROLE_OPTIONS.map(([code, label]) => (
            <option key={code} value={code}>
              {label}
            </option>
          ))}
        </select>

        <select
          className={styles.filterSelect}
          value={stateFilter}
          aria-label="Состояние"
          onChange={(event) => setStateFilter(event.target.value as typeof stateFilter)}
        >
          <option value="all">Все состояния</option>
          <option value="active">Доступ открыт</option>
          <option value="blocked">Заблокированы</option>
        </select>
      </div>

      {visible.length === 0 ? (
        <EmptyState
          title="Пользователей нет"
          hint="Под выбранные фильтры ничего не подходит — измените условия."
        />
      ) : (
        <div className={clsx(styles.tableCard)}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th scope="col">Пользователь</th>
                <th scope="col">Организация</th>
                <th scope="col">Роль</th>
                <th scope="col">Состояние</th>
                <th scope="col">Заведён</th>
                <th scope="col">Действие</th>
              </tr>
            </thead>

            <tbody>
              {visible.map((user) => {
                const isMe = currentUser?.id === user.id;

                return (
                  <tr key={user.id} className={!user.isActive ? styles.rowMuted : undefined}>
                    <td>
                      <div className={styles.nameCell}>
                        <span>{user.fullName}</span>
                        {user.isServiceAdmin && (
                          <span className={styles.meBadge}>админ сервиса</span>
                        )}
                        {isMe && <span className={styles.meBadge}>это вы</span>}
                      </div>
                      <span className={styles.hint}>{user.email}</span>
                    </td>
                    <td>{user.organizationName ?? '—'}</td>
                    <td>{roleLabel(user.role)}</td>
                    <td>
                      <span className={user.isActive ? styles.statusActive : styles.statusBlocked}>
                        {user.isActive ? 'Открыт' : 'Заблокирован'}
                      </span>
                    </td>
                    <td>{formatDateTime(user.createdAt)}</td>
                    <td className={styles.actionsCell}>
                      <button
                        type="button"
                        className={styles.button}
                        disabled={busyId === user.id || isMe}
                        title={isMe ? 'Свою учётную запись закрыть нельзя' : undefined}
                        onClick={() => void toggle(user)}
                      >
                        {user.isActive ? 'Заблокировать' : 'Разблокировать'}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      <p className={styles.hint}>
        Показано {visible.length} из {users.length}. Роль в организации меняет администратор
        организации; здесь можно только закрыть или открыть доступ к сервису.
      </p>
    </>
  );
};
