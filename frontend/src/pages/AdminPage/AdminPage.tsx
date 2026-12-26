import React, { useCallback, useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { getAdminOrganizations, type AdminOrganizationItem } from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import { AdminDocumentsTab } from './AdminDocumentsTab';
import { AdminErrorsTab } from './AdminErrorsTab';
import { AdminOrganizationsTab } from './AdminOrganizationsTab';
import { AdminSchemasTab } from './AdminSchemasTab';
import { AdminUsersTab } from './AdminUsersTab';
import styles from './AdminPage.module.css';

type AdminTab = 'users' | 'organizations' | 'documents' | 'schemas' | 'errors';

const TABS: Array<{ code: AdminTab; label: string }> = [
  { code: 'users', label: 'Пользователи' },
  { code: 'organizations', label: 'Организации' },
  { code: 'documents', label: 'Документы' },
  { code: 'schemas', label: 'XML-схемы' },
  { code: 'errors', label: 'Ошибки' },
];

export const AdminPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const currentUser = useDashboardUser();

  const tabParam = searchParams.get('tab') as AdminTab | null;
  const activeTab: AdminTab = TABS.some((t) => t.code === tabParam)
    ? (tabParam as AdminTab)
    : 'users';

  const [organizations, setOrganizations] = useState<AdminOrganizationItem[]>([]);
  const [orgsLoaded, setOrgsLoaded] = useState(false);
  const [orgsError, setOrgsError] = useState<string | null>(null);
  const [userOrgFilter, setUserOrgFilter] = useState('all');
  const [actionError, setActionError] = useState<string | null>(null);

  useEffect(() => {
    document.title = 'Администрирование | Memorandum';
  }, []);

  useEffect(() => {
    let active = true;
    getAdminOrganizations().then((res) => {
      if (!active) return;
      if (res.ok) {
        setOrganizations(res.data);
        setOrgsError(null);
      } else {
        setOrgsError(res.error);
      }
      setOrgsLoaded(true);
    });
    return () => {
      active = false;
    };
  }, []);

  const switchTab = useCallback(
    (nextTab: AdminTab) => {
      setActionError(null);
      setSearchParams({ tab: nextTab }, { replace: true });
    },
    [setSearchParams]
  );

  const handleShowMembers = useCallback(
    (orgId: number) => {
      setUserOrgFilter(String(orgId));
      switchTab('users');
    },
    [switchTab]
  );

  return (
    <div className={styles.container}>
      <h1 className={styles.title}>Администрирование</h1>

      <div className={styles.tabsRow}>
        <div className={styles.segmentedTabs} role="tablist" aria-label="Разделы администрирования">
          {TABS.map((tab) => (
            <button
              key={tab.code}
              type="button"
              role="tab"
              aria-selected={activeTab === tab.code}
              className={`${styles.tabButton} ${activeTab === tab.code ? styles.tabButtonActive : ''}`}
              onClick={() => switchTab(tab.code)}
            >
              {tab.label}
            </button>
          ))}
        </div>

        {activeTab === 'schemas' && (
          <Link to="/admin/schemas/new" className={styles.primaryPillButton}>
            Добавить
          </Link>
        )}
      </div>

      {actionError && (
        <div role="alert" className={styles.errorBanner}>
          {actionError}
        </div>
      )}

      {activeTab === 'users' && (
        <AdminUsersTab
          currentUser={currentUser}
          organizations={organizations}
          orgFilter={userOrgFilter}
          onOrgFilterChange={setUserOrgFilter}
          onActionError={setActionError}
        />
      )}

      {activeTab === 'organizations' && (
        <AdminOrganizationsTab
          organizations={organizations}
          loaded={orgsLoaded}
          error={orgsError}
          onShowMembers={handleShowMembers}
        />
      )}

      {activeTab === 'documents' && (
        <AdminDocumentsTab
          organizations={organizations}
          onActionError={setActionError}
        />
      )}

      {activeTab === 'schemas' && (
        <AdminSchemasTab onActionError={setActionError} />
      )}

      {activeTab === 'errors' && <AdminErrorsTab />}
    </div>
  );
};

export default AdminPage;
