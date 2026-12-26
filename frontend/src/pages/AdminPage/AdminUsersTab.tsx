import React, { useEffect, useState } from 'react';
import {
  getAdminUsers,
  ORGANIZATION_ROLE_LABELS,
  setAdminUserActive,
  updateOrganizationMember,
  type AdminOrganizationItem,
  type AdminUserItem,
  type OrganizationRole,
  type UserProfile,
} from '@/api';
import styles from './AdminPage.module.css';

const ASSIGNABLE_ROLES: OrganizationRole[] = ['OrgAdmin', 'Editor', 'Viewer'];

interface AdminUsersTabProps {
  currentUser: UserProfile | null;
  organizations: AdminOrganizationItem[];
  orgFilter: string;
  onOrgFilterChange: (next: string) => void;
  onActionError: (msg: string | null) => void;
}

export const AdminUsersTab: React.FC<AdminUsersTabProps> = React.memo(({
  currentUser,
  organizations,
  orgFilter,
  onOrgFilterChange,
  onActionError,
}) => {
  const [users, setUsers] = useState<AdminUserItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [roleFilter, setRoleFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [busyUserId, setBusyUserId] = useState<number | null>(null);

  useEffect(() => {
    let active = true;
    const timer = window.setTimeout(async () => {
      setLoading(true);
      setError(null);
      const res = await getAdminUsers({
        q: search,
        orgId: orgFilter !== 'all' ? Number(orgFilter) : undefined,
        role: roleFilter !== 'all' ? roleFilter : undefined,
        isActive:
          statusFilter === 'active'
            ? true
            : statusFilter === 'blocked'
              ? false
              : undefined,
        pageSize: 50,
      });
      if (!active) return;
      if (res.ok) {
        setUsers(res.data.items);
      } else {
        setUsers([]);
        setError(res.error);
      }
      setLoading(false);
    }, 150);

    return () => {
      active = false;
      window.clearTimeout(timer);
    };
  }, [search, orgFilter, roleFilter, statusFilter]);

  const handleToggleBlock = async (target: AdminUserItem) => {
    onActionError(null);
    setBusyUserId(target.id);
    const res = await setAdminUserActive(target.id, !target.isActive);
    setBusyUserId(null);

    if (!res.ok) {
      onActionError(res.error);
      return;
    }

    setUsers((prev) => prev.map((u) => (u.id === target.id ? res.data : u)));
  };

  const handleChangeOwnOrgRole = async (target: AdminUserItem, nextRole: OrganizationRole) => {
    onActionError(null);
    setBusyUserId(target.id);
    const res = await updateOrganizationMember(target.id, { role: nextRole });
    setBusyUserId(null);

    if (!res.ok) {
      onActionError(res.error);
      return;
    }

    setUsers((prev) =>
      prev.map((u) => (u.id === target.id ? { ...u, role: res.data.role } : u))
    );
  };

  return (
    <section>
      <div className={styles.toolbar}>
        <div className={styles.searchWrapper}>
          <svg
            className={styles.searchIcon}
            viewBox="0 0 20 20"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
          >
            <circle cx="9" cy="9" r="6" />
            <path d="M13.5 13.5L18 18" />
          </svg>
          <input
            type="text"
            className={styles.searchInput}
            placeholder="Поиск"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            aria-label="Поиск пользователей"
          />
        </div>

        <select
          className={styles.select}
          value={orgFilter}
          onChange={(e) => onOrgFilterChange(e.target.value)}
          aria-label="Организация"
        >
          <option value="all">Организация</option>
          {organizations.map((org) => (
            <option key={org.id} value={String(org.id)}>
              {org.name}
            </option>
          ))}
        </select>

        <select
          className={styles.select}
          value={roleFilter}
          onChange={(e) => setRoleFilter(e.target.value)}
          aria-label="Роль"
        >
          <option value="all">Роль</option>
          {ASSIGNABLE_ROLES.map((role) => (
            <option key={role} value={role}>
              {ORGANIZATION_ROLE_LABELS[role]}
            </option>
          ))}
        </select>

        <select
          className={styles.select}
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value)}
          aria-label="Статус"
        >
          <option value="all">Статус</option>
          <option value="active">Активен</option>
          <option value="blocked">Заблокирован</option>
        </select>
      </div>

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>id</th>
              <th scope="col" className={styles.th}>Имя</th>
              <th scope="col" className={styles.th}>Почта</th>
              <th scope="col" className={styles.th}>Организация</th>
              <th scope="col" className={styles.th}>Роль</th>
              <th scope="col" className={styles.th}>Статус</th>
              <th scope="col" className={styles.thAction}>Действие</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Загрузка пользователей...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : users.length === 0 ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Пользователи не найдены.
                </td>
              </tr>
            ) : (
              users.map((u) => {
                const isSelf = currentUser?.id === u.id;
                const canEditRole =
                  !isSelf &&
                  u.organizationId !== null &&
                  u.organizationId === currentUser?.organizationId &&
                  currentUser?.role === 'OrgAdmin';
                const isBusy = busyUserId === u.id;

                return (
                  <tr key={u.id} className={styles.tableRow}>
                    <td className={styles.td}>{u.id}</td>
                    <td className={styles.td}>
                      <span className={styles.boldText}>{u.fullName}</span>
                    </td>
                    <td className={styles.td}>{u.email}</td>
                    <td className={styles.td}>{u.organizationName || '—'}</td>
                    <td className={styles.td}>
                      {u.role === null ? (
                        <span>{u.isServiceAdmin ? 'Администратор сервиса' : '—'}</span>
                      ) : (
                        <select
                          className={styles.roleSelect}
                          value={u.role}
                          disabled={!canEditRole || isBusy}
                          title={
                            !canEditRole
                              ? 'Смена роли доступна администратору внутри своей организации'
                              : undefined
                          }
                          aria-label={`Роль пользователя ${u.fullName}`}
                          onChange={(e) =>
                            void handleChangeOwnOrgRole(u, e.target.value as OrganizationRole)
                          }
                        >
                          {ASSIGNABLE_ROLES.map((r) => (
                            <option key={r} value={r}>
                              {ORGANIZATION_ROLE_LABELS[r]}
                            </option>
                          ))}
                        </select>
                      )}
                    </td>
                    <td className={styles.td}>
                      <span
                        className={
                          u.isActive ? styles.statusVerified : styles.statusHasErrors
                        }
                      >
                        {u.isActive ? 'Активен' : 'Заблокирован'}
                      </span>
                    </td>
                    <td className={styles.tdAction}>
                      <button
                        type="button"
                        className={u.isActive ? styles.blockButton : styles.unblockButton}
                        disabled={isSelf || isBusy}
                        onClick={() => void handleToggleBlock(u)}
                      >
                        {u.isActive ? 'Заблокировать' : 'Разблокировать'}
                      </button>
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>
    </section>
  );
});
