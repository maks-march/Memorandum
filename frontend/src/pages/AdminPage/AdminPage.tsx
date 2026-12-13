// frontend/src/pages/AdminPage/AdminPage.tsx
//
// Администрирование (/admin) — экраны 14–18: одна страница с вкладками
// «Пользователи», «Организации», «Документы», «XML-схемы».
//
// Почему вкладки, а не отдельные разделы сайдбара: в макете это один пункт
// «Администрирование», внутри — переключатель слева от кнопки действия.
// Схемы и пользователи остаются доступны и прямыми адресами (/admin/schemas,
// /admin/users) — на них ведут ссылки из карточек и писем.
//
// Роли: SA видит все организации, OA — только свою (сервер отвечает 403
// на чужие разделы, экран показывает текст, а не пустой список).

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { Link, useSearchParams } from 'react-router-dom';
import {
  getAdminOrganizations,
  getAdminUsers,
  getCurrentUser,
  setUserActive,
  type AdminOrganizationItem,
  type AdminUserItem,
  type UserProfile,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import { toFailure, type Failure } from '@/lib/errors';
import { AdminDocumentsTab } from './AdminDocumentsTab';
import { AdminSchemasTab } from './AdminSchemasTab';
import styles from './AdminPage.module.css';

type TabCode = 'users' | 'organizations' | 'documents' | 'schemas';

const TABS: { code: TabCode; label: string }[] = [
  { code: 'users', label: 'Пользователи' },
  { code: 'organizations', label: 'Организации' },
  { code: 'documents', label: 'Документы' },
  { code: 'schemas', label: 'XML-схемы' },
];

const ROLE_LABELS: Record<string, string> = {
  ServiceAdmin: 'Администратор сервиса',
  OrgAdmin: 'Администратор',
  Editor: 'Редактор',
  Viewer: 'Наблюдатель',
};

/** Вкладка из адреса: ссылки на схемы и пользователей приходят с других экранов. */
function initialTab(): TabCode {
  const requested = new URLSearchParams(window.location.search).get('tab');
  return TABS.some((tab) => tab.code === requested) ? (requested as TabCode) : 'users';
}

export const AdminPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const [user, setUser] = useState<UserProfile | null>(null);
  const [tab, setTab] = useState<TabCode>(() => {
    const fromQuery = searchParams.get('tab');
    return TABS.some((item) => item.code === fromQuery) ? (fromQuery as TabCode) : initialTab();
  });

  useEffect(() => {
    document.title = 'Администрирование | Memorandum';
    void getCurrentUser().then(setUser);
  }, []);

  const switchTab = (next: TabCode) => {
    setTab(next);
    setSearchParams({ tab: next }, { replace: true });
  };

  return (
    <div className={styles.container}>
      <div className={styles.headerRow}>
        <h1 className={styles.title}>Администрирование</h1>

        <div className={styles.tabBar} role="tablist" aria-label="Разделы администрирования">
          {TABS.map((item) => (
            <button
              key={item.code}
              type="button"
              role="tab"
              aria-selected={tab === item.code}
              className={clsx(styles.tab, tab === item.code && styles.tabActive)}
              onClick={() => switchTab(item.code)}
            >
              {item.label}
            </button>
          ))}
        </div>
      </div>

      {tab === 'users' && <UsersTab currentUser={user} />}
      {tab === 'organizations' && <OrganizationsTab />}
      {tab === 'documents' && <AdminDocumentsTab />}
      {tab === 'schemas' && <AdminSchemasTab currentUser={user} />}
    </div>
  );
};

/* ------------------------------------------------------------------ */
/* Пользователи (макет 18)                                            */
/* ------------------------------------------------------------------ */

const UsersTab: React.FC<{ currentUser: UserProfile | null }> = ({ currentUser }) => {
  const [users, setUsers] = useState<AdminUserItem[]>([]);
  const [organizations, setOrganizations] = useState<AdminOrganizationItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [pending, setPending] = useState<AdminUserItem | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);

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
    // Список организаций нужен только для колонки «Организация» — грузим отдельно.
    void getAdminOrganizations().then((result) => {
      if (result.ok) setOrganizations(result.data);
    });
  }, []);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  const toggle = async () => {
    if (!pending) return;

    setBusyId(pending.id);
    const result = await setUserActive(pending.id, !pending.isActive);
    setBusyId(null);
    setPending(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setUsers((prev) =>
      prev.map((user) => (user.id === result.data.id ? { ...user, ...result.data } : user))
    );
    setNotice(
      `${pending.fullName}: ${result.data.isActive ? 'доступ открыт' : 'доступ закрыт'}`
    );
  };

  const visible = users.filter((user) => {
    const needle = query.trim().toLowerCase();
    if (!needle) return true;
    return (
      user.fullName.toLowerCase().includes(needle) ||
      user.email.toLowerCase().includes(needle) ||
      (user.organizationName ?? '').toLowerCase().includes(needle)
    );
  });

  return (
    <>
      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'forbidden'
              ? 'Раздел доступен администратору организации или сервиса.'
              : undefined
          }
        />
      )}
      {notice && <SuccessAlert message={notice} />}

      <div className={styles.filters}>
        <input
          className={styles.searchInput}
          placeholder="Поиск"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          aria-label="Поиск пользователей"
        />
        <Button variant="ghost" onClick={() => void load()}>
          Обновить
        </Button>
      </div>

      {loading ? (
        <LoadingSkeleton blocks={2} />
      ) : visible.length === 0 ? (
        <EmptyState title="Пользователей нет" hint="Измените поисковый запрос." />
      ) : (
        <div className={styles.tableCard}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Имя</th>
                <th>Почта</th>
                <th>Организация</th>
                <th>Роль</th>
                <th>Статус</th>
                <th aria-label="Действие" />
              </tr>
            </thead>
            <tbody>
              {visible.map((item) => {
                const isMe = item.id === currentUser?.id;
                const orgName =
                  item.organizationName ??
                  organizations.find((org) => org.id === item.organizationId)?.name ??
                  '—';

                return (
                  <tr key={item.id}>
                    <td className={styles.nameCell}>{item.fullName}</td>
                    <td>{item.email}</td>
                    <td>{orgName}</td>
                    <td>{item.role ? (ROLE_LABELS[item.role] ?? item.role) : '—'}</td>
                    <td>
                      <span className={item.isActive ? styles.statusActive : styles.statusBlocked}>
                        {item.isActive ? 'Активен' : 'Заблокирован'}
                      </span>
                    </td>
                    <td className={styles.actionsCell}>
                      {isMe ? (
                        <span className={styles.meBadge}>Это Вы</span>
                      ) : (
                        <button
                          type="button"
                          className={styles.pillAction}
                          disabled={busyId === item.id}
                          onClick={() => setPending(item)}
                        >
                          {item.isActive ? 'Заблокировать' : 'Разблокировать'}
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      <ConfirmDialog
        open={pending !== null}
        title={pending?.isActive ? 'Заблокировать доступ?' : 'Открыть доступ?'}
        text={
          pending
            ? pending.isActive
              ? `${pending.fullName} больше не сможет войти. Документы, которые он вёл, останутся на месте.`
              : `${pending.fullName} снова сможет войти в систему.`
            : ''
        }
        confirmLabel={pending?.isActive ? 'Заблокировать' : 'Разблокировать'}
        variant={pending?.isActive ? 'danger' : 'primary'}
        busy={busyId !== null}
        onConfirm={() => void toggle()}
        onCancel={() => setPending(null)}
      />
    </>
  );
};

/* ------------------------------------------------------------------ */
/* Организации (макет 17)                                             */
/* ------------------------------------------------------------------ */

const OrganizationsTab: React.FC = () => {
  const [organizations, setOrganizations] = useState<AdminOrganizationItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [query, setQuery] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    const result = await getAdminOrganizations();

    if (result.ok) setOrganizations(result.data);
    else setFailure(toFailure(result));

    setLoading(false);
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const visible = organizations.filter((organization) =>
    organization.name.toLowerCase().includes(query.trim().toLowerCase())
  );

  if (loading) return <LoadingSkeleton blocks={2} />;

  return (
    <>
      {failure && <ErrorAlert message={failure.message} />}

      <div className={styles.filters}>
        <input
          className={styles.searchInput}
          placeholder="Поиск"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          aria-label="Поиск организаций"
        />
      </div>

      {visible.length === 0 ? (
        <EmptyState title="Организаций нет" hint="Организация создаётся при регистрации администратора." />
      ) : (
        <div className={styles.tableCard}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>id</th>
                <th>Название</th>
                <th>Администратор</th>
                <th>Количество участников</th>
                <th aria-label="Действие" />
              </tr>
            </thead>
            <tbody>
              {visible.map((organization) => (
                <tr key={organization.id}>
                  <td>{String(organization.id).padStart(2, '0')}</td>
                  <td className={styles.nameCell}>{organization.name}</td>
                  <td>{organization.adminName ?? '—'}</td>
                  <td>{organization.membersCount}</td>
                  <td className={styles.actionsCell}>
                    <Link
                      className={styles.pillLink}
                      to={`/admin?tab=users&orgId=${organization.id}`}
                    >
                      Сотрудники
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <InfoAlert
        message="Сотрудники организации"
        hint="Список открывается на вкладке «Пользователи» с фильтром по организации."
      />
    </>
  );
};

export default AdminPage;
