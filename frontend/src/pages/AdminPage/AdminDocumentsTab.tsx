import React, { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import {
  archiveDocument,
  deleteDocument,
  getAdminDocuments,
  getAdminSchemaVersions,
  unarchiveDocument,
  type AdminOrganizationItem,
  type DocumentItem,
  type DocumentStatus,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import { STATUS_LABELS } from '@/pages/DocumentsPage/documentHelpers';
import styles from './AdminPage.module.css';

const STATUS_STYLE_CLASS: Record<DocumentStatus, string> = {
  draft: styles.statusDraft,
  verified: styles.statusVerified,
  has_errors: styles.statusHasErrors,
  archived: styles.statusArchived,
};

interface AdminDocumentsTabProps {
  organizations: AdminOrganizationItem[];
  onActionError: (msg: string | null) => void;
}

export const AdminDocumentsTab: React.FC<AdminDocumentsTabProps> = React.memo(({
  organizations,
  onActionError,
}) => {
  const navigate = useNavigate();
  const currentUser = useDashboardUser();
  const [documents, setDocuments] = useState<DocumentItem[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const pageSize = 20;
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [orgFilter, setOrgFilter] = useState('all');
  const [authorFilter, setAuthorFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [schemaFilter, setSchemaFilter] = useState('all');
  const [sort, setSort] = useState('-updatedAt');
  const [openMenuDocId, setOpenMenuDocId] = useState<number | null>(null);
  const [pendingDeleteDoc, setPendingDeleteDoc] = useState<DocumentItem | null>(null);
  const [deletingDoc, setDeletingDoc] = useState(false);
  const [schemaOptionsFromApi, setSchemaOptionsFromApi] = useState<string[]>([]);

  const menuAnchorRef = useRef<HTMLTableCellElement | null>(null);
  const menuPopupRef = useRef<HTMLDivElement | null>(null);
  const deleteDocDialogRef = useRef<HTMLDialogElement | null>(null);
  const fetchReqIdRef = useRef(0);

  useEffect(() => {
    let active = true;
    getAdminSchemaVersions().then((res) => {
      if (active && res.ok) {
        setSchemaOptionsFromApi(res.data.map((s) => s.code));
      }
    });
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    setPage(1);
  }, [search, orgFilter, statusFilter, schemaFilter, sort]);

  const fetchDocuments = useCallback(async () => {
    const reqId = ++fetchReqIdRef.current;
    setLoading(true);
    setError(null);
    const res = await getAdminDocuments({
      q: search,
      orgId: orgFilter !== 'all' ? Number(orgFilter) : undefined,
      status: statusFilter !== 'all' ? statusFilter : undefined,
      schemaCode: schemaFilter !== 'all' ? schemaFilter : undefined,
      sort,
      page,
      pageSize,
    });
    if (fetchReqIdRef.current !== reqId) return;
    if (res.ok) {
      setDocuments(res.data.items);
      setTotal(res.data.total);
    } else {
      setDocuments([]);
      setTotal(0);
      setError(res.error);
    }
    setLoading(false);
  }, [search, orgFilter, statusFilter, schemaFilter, sort, page]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void fetchDocuments();
    }, 150);

    return () => {
      window.clearTimeout(timer);
    };
  }, [fetchDocuments]);

  useEffect(() => {
    if (openMenuDocId === null) return;
    const handleOutside = (e: MouseEvent) => {
      if (menuAnchorRef.current && !menuAnchorRef.current.contains(e.target as Node)) {
        setOpenMenuDocId(null);
      }
    };
    const handleEsc = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpenMenuDocId(null);
    };
    const handleViewport = () => setOpenMenuDocId(null);
    document.addEventListener('mousedown', handleOutside);
    document.addEventListener('keydown', handleEsc);
    window.addEventListener('scroll', handleViewport, true);
    window.addEventListener('resize', handleViewport);
    return () => {
      document.removeEventListener('mousedown', handleOutside);
      document.removeEventListener('keydown', handleEsc);
      window.removeEventListener('scroll', handleViewport, true);
      window.removeEventListener('resize', handleViewport);
    };
  }, [openMenuDocId]);

  useLayoutEffect(() => {
    if (openMenuDocId === null) return;
    const anchor = menuAnchorRef.current?.querySelector('button');
    const menu = menuPopupRef.current;
    if (!anchor || !menu) return;
    const btnRect = anchor.getBoundingClientRect();
    const menuRect = menu.getBoundingClientRect();
    const margin = 8;
    const spaceBelow = window.innerHeight - btnRect.bottom - margin;
    const top =
      spaceBelow < menuRect.height && btnRect.top > menuRect.height + margin
        ? btnRect.top - menuRect.height - 4
        : btnRect.bottom + 4;
    const right = Math.max(margin, window.innerWidth - btnRect.right);
    menu.style.top = `${Math.max(margin, top)}px`;
    menu.style.right = `${right}px`;
  }, [openMenuDocId]);

  useEffect(() => {
    const dialog = deleteDocDialogRef.current;
    if (!dialog) return;
    if (pendingDeleteDoc && !dialog.open) {
      dialog.showModal();
    } else if (!pendingDeleteDoc && dialog.open) {
      dialog.close();
    }
  }, [pendingDeleteDoc]);

  const docAuthors = useMemo(() => {
    const set = new Set<string>();
    documents.forEach((d) => {
      if (d.author) set.add(d.author);
    });
    return Array.from(set).sort((a, b) => a.localeCompare(b, 'ru'));
  }, [documents]);

  const docSchemas = useMemo(() => {
    const set = new Set<string>(schemaOptionsFromApi);
    documents.forEach((d) => {
      if (d.schemaCode) set.add(d.schemaCode);
    });
    return Array.from(set).sort((a, b) => b.localeCompare(a, 'ru'));
  }, [documents, schemaOptionsFromApi]);

  const visibleDocuments = useMemo(() => {
    if (authorFilter === 'all') return documents;
    return documents.filter((d) => d.author === authorFilter);
  }, [documents, authorFilter]);

  const handleArchiveToggle = async (doc: DocumentItem) => {
    setOpenMenuDocId(null);
    onActionError(null);
    const res =
      doc.status === 'archived'
        ? await unarchiveDocument(doc.id)
        : await archiveDocument(doc.id);
    if (!res.ok) {
      onActionError(res.error);
      return;
    }
    await fetchDocuments();
  };

  const handleConfirmDelete = async () => {
    if (!pendingDeleteDoc) return;
    setDeletingDoc(true);
    onActionError(null);
    const targetId = pendingDeleteDoc.id;
    const res = await deleteDocument(targetId);
    setDeletingDoc(false);
    setPendingDeleteDoc(null);
    if (!res.ok) {
      onActionError(res.error);
      return;
    }
    await fetchDocuments();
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
            aria-label="Поиск документов"
          />
        </div>

        <select
          className={styles.select}
          value={orgFilter}
          onChange={(e) => setOrgFilter(e.target.value)}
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
          value={authorFilter}
          onChange={(e) => setAuthorFilter(e.target.value)}
          aria-label="Автор"
        >
          <option value="all">Автор</option>
          {docAuthors.map((a) => (
            <option key={a} value={a}>
              {a}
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
          <option value="draft">Черновик</option>
          <option value="verified">Проверен</option>
          <option value="has_errors">С ошибками</option>
          <option value="archived">Архивирован</option>
        </select>

        <select
          className={styles.select}
          value={schemaFilter}
          onChange={(e) => setSchemaFilter(e.target.value)}
          aria-label="Схема XML"
        >
          <option value="all">Схема XML</option>
          {docSchemas.map((s) => (
            <option key={s} value={s}>
              {s}
            </option>
          ))}
        </select>
      </div>

      <div className={styles.sortRow}>
        <span className={styles.sortLabel}>Сортировка:</span>
        <select
          className={`${styles.select} ${styles.sortSelect}`}
          value={sort}
          onChange={(e) => setSort(e.target.value)}
          aria-label="Сортировка документов"
        >
          <option value="-updatedAt">По последнему изменению</option>
          <option value="updatedAt">Сначала старые</option>
          <option value="title">По названию (А–Я)</option>
          <option value="-title">По названию (Я–А)</option>
        </select>
      </div>

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>Проект</th>
              <th scope="col" className={styles.th}>Документ</th>
              <th scope="col" className={styles.th}>Организация</th>
              <th scope="col" className={styles.th}>Автор</th>
              <th scope="col" className={styles.th}>Статус</th>
              <th scope="col" className={styles.th}>Схема</th>
              <th scope="col" className={styles.thMore}>
                <span className={styles.visuallyHidden}>Действия</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Загрузка документов...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : visibleDocuments.length === 0 ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Документы не найдены.
                </td>
              </tr>
            ) : (
              visibleDocuments.map((doc) => {
                const isOpen = openMenuDocId === doc.id;
                return (
                  <tr key={doc.id} className={styles.tableRow}>
                    <td className={styles.td}>
                      <span className={styles.boldText}>{doc.projectName}</span>
                    </td>
                    <td className={styles.td}>{doc.title}</td>
                    <td className={styles.td}>{doc.organizationName}</td>
                    <td className={styles.td}>{doc.author || '—'}</td>
                    <td className={styles.td}>
                      <span className={STATUS_STYLE_CLASS[doc.status]}>
                        {STATUS_LABELS[doc.status]}
                      </span>
                    </td>
                    <td className={styles.td}>{doc.schemaCode}</td>
                    <td
                      className={styles.tdMore}
                      ref={isOpen ? menuAnchorRef : undefined}
                    >
                      <button
                        type="button"
                        className={styles.moreButton}
                        aria-label={`Действия для ${doc.title}`}
                        aria-expanded={isOpen}
                        aria-haspopup="menu"
                        onClick={() => setOpenMenuDocId(isOpen ? null : doc.id)}
                      >
                        <svg
                          width="16"
                          height="4"
                          viewBox="0 0 16 4"
                          fill="currentColor"
                          aria-hidden="true"
                        >
                          <circle cx="2" cy="2" r="1.5" />
                          <circle cx="8" cy="2" r="1.5" />
                          <circle cx="14" cy="2" r="1.5" />
                        </svg>
                      </button>

                      {isOpen && (() => {
                        const isOwnOrg =
                          typeof doc.organizationId === 'number' &&
                          doc.organizationId > 0 &&
                          typeof currentUser?.organizationId === 'number'
                            ? doc.organizationId === currentUser.organizationId
                            : Boolean(
                                currentUser?.organizationName &&
                                  doc.organizationName === currentUser.organizationName
                              );
                        const canWriteOwn =
                          isOwnOrg &&
                          (currentUser?.role === 'OrgAdmin' || currentUser?.role === 'Editor');
                        const crossOrgHint =
                          'Документ принадлежит другой организации (изолирован по ТЗ)';
                        return (
                          <div ref={menuPopupRef} className={styles.rowMenu} role="menu">
                            {!isOwnOrg ? (
                              <span className={styles.rowMenuHint}>{crossOrgHint}</span>
                            ) : (
                              <>
                                <button
                                  type="button"
                                  role="menuitem"
                                  className={styles.rowMenuItem}
                                  onClick={() => {
                                    setOpenMenuDocId(null);
                                    navigate(`/documents/${doc.id}/preview`);
                                  }}
                                >
                                  Открыть
                                </button>
                                <button
                                  type="button"
                                  role="menuitem"
                                  className={styles.rowMenuItem}
                                  onClick={() => {
                                    setOpenMenuDocId(null);
                                    navigate(`/documents/${doc.id}/edit`);
                                  }}
                                >
                                  В редактор
                                </button>
                                <button
                                  type="button"
                                  role="menuitem"
                                  className={styles.rowMenuItem}
                                  onClick={() => {
                                    setOpenMenuDocId(null);
                                    navigate(`/documents/${doc.id}/versions`);
                                  }}
                                >
                                  История версий
                                </button>
                                {canWriteOwn && (
                                  <>
                                    <button
                                      type="button"
                                      role="menuitem"
                                      className={`${styles.rowMenuItem} ${styles.rowMenuItemArchive}`}
                                      onClick={() => void handleArchiveToggle(doc)}
                                    >
                                      {doc.status === 'archived' ? 'Восстановить' : 'Архивировать'}
                                    </button>
                                    <button
                                      type="button"
                                      role="menuitem"
                                      className={`${styles.rowMenuItem} ${styles.rowMenuItemDelete}`}
                                      onClick={() => {
                                        setOpenMenuDocId(null);
                                        setPendingDeleteDoc(doc);
                                      }}
                                    >
                                      Удалить
                                    </button>
                                  </>
                                )}
                              </>
                            )}
                          </div>
                        );
                      })()}
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      {total > pageSize && (
        <nav className={styles.paginationRow} aria-label="Страницы списка документов">
          <span className={styles.paginationInfo}>
            Страница {page} из {Math.max(1, Math.ceil(total / pageSize))} · всего {total}
          </span>
          <div className={styles.paginationControls}>
            <button
              type="button"
              className={styles.secondaryPillSmall}
              disabled={page <= 1 || loading}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
            >
              Назад
            </button>
            <button
              type="button"
              className={styles.secondaryPillSmall}
              disabled={page >= Math.ceil(total / pageSize) || loading}
              onClick={() => setPage((p) => p + 1)}
            >
              Далее
            </button>
          </div>
        </nav>
      )}

      <dialog
        ref={deleteDocDialogRef}
        className={styles.editDialog}
        aria-labelledby="admin-delete-doc-title"
        onClose={() => setPendingDeleteDoc(null)}
      >
        <h2 id="admin-delete-doc-title" className={styles.dialogTitle}>
          Удалить документ?
        </h2>
        <p className={styles.dialogText}>
          Документ «{pendingDeleteDoc?.title}» будет скрыт из списков. Версии и проверки
          сохранятся в архиве системы.
        </p>
        <div className={styles.dialogRightBtns}>
          <button
            type="button"
            autoFocus
            className={styles.secondaryPillSmall}
            onClick={() => setPendingDeleteDoc(null)}
            disabled={deletingDoc}
          >
            Отмена
          </button>
          <button
            type="button"
            className={styles.blockButton}
            onClick={() => void handleConfirmDelete()}
            disabled={deletingDoc}
          >
            {deletingDoc ? 'Удаление...' : 'Удалить'}
          </button>
        </div>
      </dialog>
    </section>
  );
});
