import React, { useMemo, useState } from 'react';
import type { AdminOrganizationItem } from '@/api';
import styles from './AdminPage.module.css';

interface AdminOrganizationsTabProps {
  organizations: AdminOrganizationItem[];
  loaded: boolean;
  error: string | null;
  onShowMembers: (orgId: number) => void;
}

export const AdminOrganizationsTab: React.FC<AdminOrganizationsTabProps> = React.memo(({
  organizations,
  loaded,
  error,
  onShowMembers,
}) => {
  const [search, setSearch] = useState('');

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return organizations;
    return organizations.filter(
      (o) =>
        o.name.toLowerCase().includes(q) ||
        (o.adminName || '').toLowerCase().includes(q) ||
        String(o.id).includes(q)
    );
  }, [organizations, search]);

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
            aria-label="Поиск организаций"
          />
        </div>
      </div>

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>id</th>
              <th scope="col" className={styles.th}>Название</th>
              <th scope="col" className={styles.th}>Администратор</th>
              <th scope="col" className={styles.th}>Количество участников</th>
              <th scope="col" className={styles.thAction}>Действие</th>
            </tr>
          </thead>
          <tbody>
            {!loaded ? (
              <tr>
                <td colSpan={5} className={styles.emptyCell}>
                  Загрузка организаций...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={5} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : filtered.length === 0 ? (
              <tr>
                <td colSpan={5} className={styles.emptyCell}>
                  Организации не найдены.
                </td>
              </tr>
            ) : (
              filtered.map((org) => (
                <tr key={org.id} className={styles.tableRow}>
                  <td className={styles.td}>{String(org.id).padStart(2, '0')}</td>
                  <td className={styles.td}>
                    <span className={styles.boldText}>{org.name}</span>
                  </td>
                  <td className={styles.td}>{org.adminName || '—'}</td>
                  <td className={styles.td}>{org.membersCount}</td>
                  <td className={styles.tdAction}>
                    <button
                      type="button"
                      className={styles.secondaryPillSmall}
                      onClick={() => onShowMembers(org.id)}
                    >
                      Сотрудники
                    </button>
                  </td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </section>
  );
});
