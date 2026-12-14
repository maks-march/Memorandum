// frontend/src/pages/AdminPage/AdminPage.tsx
//
// Администрирование (/admin) — экраны 14–17: одна страница с вкладками
// «Организации», «Документы», «XML-схемы», «Пользователи», «Журнал», «Ошибки».
//
// Почему вкладки, а не отдельные разделы сайдбара: в макете это один пункт
// «Администрирование», внутри — переключатель слева от кнопки действия.
// Схемы остаются доступны и прямым адресом /admin/schemas — на него ведут
// ссылки из карточки версии.
//
// Роли: SA видит все организации, OA — только свою (сервер отвечает 403
// на чужие разделы, экран показывает текст, а не пустой список).

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { useSearchParams } from 'react-router-dom';
import {
  getAdminOrganizations,
  getCurrentUser,
  type AdminOrganizationItem,
  type UserProfile,
} from '@/api';
import { EmptyState, ErrorAlert, InfoAlert, LoadingSkeleton } from '@/components/ui/Ui';
import { toFailure, type Failure } from '@/lib/errors';
import { AdminDocumentsTab } from './AdminDocumentsTab';
import { AdminSchemasTab } from './AdminSchemasTab';
import { AdminUsersTab } from './AdminUsersTab';
import { AdminAuditTab } from './AdminAuditTab';
import { AdminErrorsTab } from './AdminErrorsTab';
import styles from './AdminPage.module.css';

type TabCode = 'organizations' | 'documents' | 'schemas' | 'users' | 'audit' | 'errors';

const TABS: { code: TabCode; label: string }[] = [
  { code: 'organizations', label: 'Организации' },
  { code: 'documents', label: 'Документы' },
  { code: 'schemas', label: 'XML-схемы' },
  // Пользователи, журнал и ошибки — разделы администратора сервиса: сервер
  // отвечает на них 403 всем остальным, экран показывает текст ошибки.
  { code: 'users', label: 'Пользователи' },
  { code: 'audit', label: 'Журнал' },
  { code: 'errors', label: 'Ошибки' },
];

/** Вкладка из адреса: ссылки на схемы и пользователей приходят с других экранов. */
function initialTab(): TabCode {
  const requested = new URLSearchParams(window.location.search).get('tab');
  return TABS.some((tab) => tab.code === requested) ? (requested as TabCode) : 'organizations';
}

export const AdminPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const [user, setUser] = useState<UserProfile | null>(null);
  const [organizations, setOrganizations] = useState<{ id: number; name: string }[]>([]);
  const [tab, setTab] = useState<TabCode>(() => {
    const fromQuery = searchParams.get('tab');
    return TABS.some((item) => item.code === fromQuery) ? (fromQuery as TabCode) : initialTab();
  });

  useEffect(() => {
    document.title = 'Администрирование | Memorandum';
    void getCurrentUser().then(setUser);
  }, []);

  // Организации нужны фильтрам вкладок: грузятся один раз на страницу.
  useEffect(() => {
    void getAdminOrganizations().then((result) => {
      if (result.ok) setOrganizations(result.data.map((item) => ({ id: item.id, name: item.name })));
    });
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

      {tab === 'organizations' && <OrganizationsTab />}
      {tab === 'documents' && <AdminDocumentsTab />}
      {tab === 'schemas' && <AdminSchemasTab currentUser={user} />}
      {tab === 'users' && <AdminUsersTab currentUser={user} organizations={organizations} />}
      {tab === 'audit' && <AdminAuditTab />}
      {tab === 'errors' && <AdminErrorsTab />}
    </div>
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
                <th>Участники</th>
                <th title="Проекты организации">Проекты</th>
                <th title="Документы организации">Документы</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((organization) => (
                <tr key={organization.id}>
                  <td>{String(organization.id).padStart(2, '0')}</td>
                  <td className={styles.nameCell}>{organization.name}</td>
                  <td>{organization.adminName ?? '—'}</td>
                  <td>{organization.membersCount}</td>
                  <td>{organization.projectsCount}</td>
                  <td>{organization.documentsCount}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <InfoAlert
        message="Сотрудники"
        hint="Сотрудники ведутся на странице своей организации: чужой состав через админку не открывается."
      />
    </>
  );
};

export default AdminPage;
