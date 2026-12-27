// frontend/src/pages/DocumentsPage/DocumentsPage.tsx
import React, { useCallback, useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  archiveDocument,
  deleteDocument,
  getDocuments,
  getSchemaVersions,
  unarchiveDocument,
  type DocumentItem,
  type DocumentStatus,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import {
  formatDocumentDate,
  STATUS_LABELS,
  STATUS_SORT_ORDER,
  useProjectInfo,
} from './documentHelpers';
import styles from './DocumentsPage.module.css';

const STATUS_STYLE_CLASS: Record<DocumentStatus, string> = {
  draft: styles.statusDraft,
  verified: styles.statusVerified,
  has_errors: styles.statusHasErrors,
  archived: styles.statusArchived,
};

type LocationState = {
  projectName?: string;
} | null;

/**
 * Экран списка пояснительных записок (строго по макетам Figma):
 * - Без projectId: «Все документы» (/documents)
 * - С projectId: «Документы проекта» (/projects/:projectId/documents)
 *   с хлебными крошками и кнопками «Импорт XML» / «Создать записку»
 */
export const DocumentsPage: React.FC = () => {
  const { projectId: projectIdParam } = useParams<{ projectId?: string }>();
  const location = useLocation();
  const navigate = useNavigate();
  const currentUser = useDashboardUser();
  const isViewer = Boolean(
    currentUser && currentUser.role !== 'OrgAdmin' && currentUser.role !== 'Editor'
  );

  const numericProjectId =
    projectIdParam !== undefined ? Number(projectIdParam) : undefined;
  const hasInvalidProjectParam =
    projectIdParam !== undefined &&
    (!Number.isInteger(numericProjectId) || (numericProjectId ?? 0) <= 0);
  const isProjectView =
    numericProjectId !== undefined && !hasInvalidProjectParam;

  const locationState = location.state as LocationState;
  const { name: projectTitle, isArchived: isProjectArchived } = useProjectInfo(
    isProjectView ? numericProjectId : undefined,
    locationState?.projectName
  );

  const [documents, setDocuments] = useState<DocumentItem[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const pageSize = 20;
  const [loading, setLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [schemaOptionsFromApi, setSchemaOptionsFromApi] = useState<string[]>([]);
  const [pendingDeleteDoc, setPendingDeleteDoc] = useState<DocumentItem | null>(null);
  const [deleting, setDeleting] = useState(false);
  const deleteDialogRef = useRef<HTMLDialogElement | null>(null);
  const fetchReqIdRef = useRef(0);

  // Фильтры и сортировка
  const [searchQuery, setSearchQuery] = useState('');
  const [organizationFilter, setOrganizationFilter] = useState('all');
  const [authorFilter, setAuthorFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [schemaFilter, setSchemaFilter] = useState('all');
  const [sortBy, setSortBy] = useState('-updatedAt');

  // Открытое контекстное меню строки (`...`)
  const [openMenuDocId, setOpenMenuDocId] = useState<number | null>(null);
  const menuAnchorRef = useRef<HTMLTableCellElement | null>(null);
  const menuPopupRef = useRef<HTMLDivElement | null>(null);

  const searchInputId = useId();
  const sortSelectId = useId();
  const titleId = useId();

  // Сброс фильтров и страницы при переключении проекта или фильтров
  useEffect(() => {
    setOrganizationFilter('all');
    setAuthorFilter('all');
    setOpenMenuDocId(null);
    setActionError(null);
    setPage(1);
  }, [numericProjectId]);

  useEffect(() => {
    setPage(1);
  }, [searchQuery, statusFilter, schemaFilter, sortBy]);

  // Загружаем версии схем для выпадающего списка фильтра «Схема XML»
  useEffect(() => {
    let isMounted = true;
    getSchemaVersions().then((res) => {
      if (isMounted && res.ok) {
        setSchemaOptionsFromApi(res.data.map((s) => s.code));
      }
    });
    return () => {
      isMounted = false;
    };
  }, []);

  const fetchDocuments = useCallback(async () => {
    const reqId = ++fetchReqIdRef.current;
    if (hasInvalidProjectParam) {
      setDocuments([]);
      setTotal(0);
      setErrorMessage('Некорректный идентификатор проекта');
      setLoading(false);
      return;
    }

    setLoading(true);
    const { items, total: totalCount, error } = await getDocuments({
      projectId: isProjectView ? numericProjectId : undefined,
      q: searchQuery,
      status: statusFilter,
      schemaCode: schemaFilter,
      sort: sortBy,
      page,
      pageSize,
    });
    if (fetchReqIdRef.current !== reqId) return;
    setDocuments(items);
    setTotal(totalCount);
    setErrorMessage(error || null);
    setLoading(false);
  }, [hasInvalidProjectParam, isProjectView, numericProjectId, searchQuery, statusFilter, schemaFilter, sortBy, page]);

  // Запрос документов с сервера при изменении проекта, поиска, статуса, схемы, сортировки или страницы
  useEffect(() => {
    const timeoutId = setTimeout(() => {
      void fetchDocuments();
    }, 120);

    return () => {
      clearTimeout(timeoutId);
    };
  }, [fetchDocuments]);

  // Закрытие меню строки по клику вне меню, скроллу, ресайзу и клавише Escape
  useEffect(() => {
    if (openMenuDocId === null) return;

    const handleOutsideClick = (event: MouseEvent) => {
      if (
        menuAnchorRef.current &&
        !menuAnchorRef.current.contains(event.target as Node)
      ) {
        setOpenMenuDocId(null);
      }
    };

    const handleEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpenMenuDocId(null);
      }
    };

    const handleViewportChange = () => {
      setOpenMenuDocId(null);
    };

    document.addEventListener('mousedown', handleOutsideClick);
    document.addEventListener('keydown', handleEscape);
    window.addEventListener('scroll', handleViewportChange, true);
    window.addEventListener('resize', handleViewportChange);
    return () => {
      document.removeEventListener('mousedown', handleOutsideClick);
      document.removeEventListener('keydown', handleEscape);
      window.removeEventListener('scroll', handleViewportChange, true);
      window.removeEventListener('resize', handleViewportChange);
    };
  }, [openMenuDocId]);

  // Позиционирование меню поверх таблицы без появления полосы прокрутки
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

  // Динамические опции для селектов из реально полученных документов
  const organizationOptions = useMemo(() => {
    const unique = new Set<string>();
    documents.forEach((doc) => {
      if (doc.organizationName) unique.add(doc.organizationName);
    });
    return Array.from(unique).sort((a, b) => a.localeCompare(b, 'ru'));
  }, [documents]);

  const authorOptions = useMemo(() => {
    const unique = new Set<string>();
    documents.forEach((doc) => {
      if (doc.author) unique.add(doc.author);
    });
    return Array.from(unique).sort((a, b) => a.localeCompare(b, 'ru'));
  }, [documents]);

  const schemaOptions = useMemo(() => {
    const unique = new Set<string>(schemaOptionsFromApi);
    documents.forEach((doc) => {
      if (doc.schemaCode) unique.add(doc.schemaCode);
    });
    return Array.from(unique).sort((a, b) => b.localeCompare(a, 'ru'));
  }, [documents, schemaOptionsFromApi]);

  // Фильтрация по полям, не имеющим отдельного query-фильтра (Организация / Автор)
  const visibleDocuments = useMemo(() => {
    const filtered = documents.filter((doc) => {
      if (organizationFilter !== 'all' && doc.organizationName !== organizationFilter) {
        return false;
      }
      if (authorFilter !== 'all' && doc.author !== authorFilter) {
        return false;
      }
      return true;
    });

    if (sortBy === '-updatedAt' || sortBy === '-createdAt' || sortBy === 'createdAt') {
      return filtered;
    }

    return [...filtered].sort((a, b) => {
      if (sortBy === 'title') {
        return a.title.localeCompare(b.title, 'ru');
      }
      if (sortBy === '-title') {
        return b.title.localeCompare(a.title, 'ru');
      }
      if (sortBy === 'status') {
        return STATUS_SORT_ORDER[a.status] - STATUS_SORT_ORDER[b.status];
      }
      if (sortBy === 'updatedAt') {
        return new Date(a.updatedAt).getTime() - new Date(b.updatedAt).getTime();
      }
      return new Date(b.updatedAt).getTime() - new Date(a.updatedAt).getTime();
    });
  }, [documents, organizationFilter, authorFilter, sortBy]);

  useEffect(() => {
    const dialog = deleteDialogRef.current;
    if (!dialog) return;
    if (pendingDeleteDoc && !dialog.open) {
      dialog.showModal();
    } else if (!pendingDeleteDoc && dialog.open) {
      dialog.close();
    }
  }, [pendingDeleteDoc]);

  const handleToggleArchive = async (doc: DocumentItem) => {
    setOpenMenuDocId(null);
    setActionError(null);

    const res =
      doc.status === 'archived'
        ? await unarchiveDocument(doc.id)
        : await archiveDocument(doc.id);

    if (!res.ok) {
      setActionError(res.error);
      return;
    }

    // Перечитываем страницу с сервера, чтобы получить восстановленный доархивный статус (verified / has_errors / draft)
    await fetchDocuments();
  };

  const handleConfirmDelete = async () => {
    if (!pendingDeleteDoc) return;
    setDeleting(true);
    setActionError(null);
    const res = await deleteDocument(pendingDeleteDoc.id);
    setDeleting(false);

    if (!res.ok) {
      setActionError(res.error);
      setPendingDeleteDoc(null);
      return;
    }

    setPendingDeleteDoc(null);
    if (documents.length <= 1 && page > 1) {
      setPage((prev) => Math.max(1, prev - 1));
    } else {
      await fetchDocuments();
    }
  };

  const pageTitle = isProjectView ? 'Документы проекта' : 'Все документы';
  const columnCount = isProjectView ? 6 : 7;

  useEffect(() => {
    document.title =
      isProjectView && projectTitle
        ? `${projectTitle} — ${pageTitle} | Memorandum`
        : `${pageTitle} | Memorandum`;
  }, [isProjectView, projectTitle, pageTitle]);

  return (
    <div className={styles.container}>
      {isProjectView && (
        <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
          <Link to="/projects" className={styles.breadcrumbLink}>
            Проекты
          </Link>
          <span aria-hidden="true">/</span>
          <span className={styles.breadcrumbCurrent}>{projectTitle}</span>
        </nav>
      )}

      <div className={styles.headerRow}>
        <div className={styles.headerTitleGroup}>
          <h1 id={titleId} className={styles.title}>
            {pageTitle}
          </h1>
          {isProjectView && projectTitle && (
            <p className={styles.projectSubtitle}>{projectTitle}</p>
          )}
        </div>

        {isProjectView && !isViewer && !isProjectArchived && (
          <div className={styles.headerActions}>
            <Link
              to={`/projects/${numericProjectId}/documents/import`}
              state={{ projectName: projectTitle }}
              className={styles.secondaryPillButton}
            >
              Импорт XML
            </Link>
            <Link
              to={`/projects/${numericProjectId}/documents/new`}
              state={{ projectName: projectTitle }}
              className={styles.primaryPillButton}
            >
              Создать записку
            </Link>
          </div>
        )}
      </div>

      {isProjectView && isProjectArchived && (
        <div role="status" className={styles.actionError}>
          Проект находится в архиве: создание, импорт и изменение документов недоступны.
        </div>
      )}

      {/* Панель поиска и фильтров */}
      <search className={styles.toolbar} aria-label="Поиск и фильтрация документов">
        <div className={styles.searchWrapper}>
          <label htmlFor={searchInputId} className={styles.visuallyHidden}>
            Поиск документов
          </label>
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
            id={searchInputId}
            type="text"
            className={styles.searchInput}
            placeholder="Поиск"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            autoCorrect="off"
            autoCapitalize="none"
            spellCheck={false}
          />
        </div>

        {!isProjectView && (
          <select
            className={styles.select}
            value={organizationFilter}
            onChange={(e) => setOrganizationFilter(e.target.value)}
            aria-label="Организация"
          >
            <option value="all">Организация</option>
            {organizationOptions.map((org) => (
              <option key={org} value={org}>
                {org}
              </option>
            ))}
          </select>
        )}

        <select
          className={styles.select}
          value={authorFilter}
          onChange={(e) => setAuthorFilter(e.target.value)}
          aria-label="Автор"
        >
          <option value="all">Автор</option>
          {authorOptions.map((author) => (
            <option key={author} value={author}>
              {author}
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
          {schemaOptions.map((code) => (
            <option key={code} value={code}>
              {code}
            </option>
          ))}
        </select>
      </search>

      {/* Вторая строка: сортировка справа */}
      <div className={styles.sortRow}>
        <label htmlFor={sortSelectId} className={styles.sortLabel}>
          Сортировка:
        </label>
        <select
          id={sortSelectId}
          className={`${styles.select} ${styles.sortSelect}`}
          value={sortBy}
          onChange={(e) => setSortBy(e.target.value)}
        >
          <option value="-updatedAt">Сначала новые (изменены)</option>
          <option value="updatedAt">Сначала старые (изменены)</option>
          <option value="-createdAt">Сначала новые (созданы)</option>
          <option value="createdAt">Сначала старые (созданы)</option>
          <option value="title">По названию (А–Я)</option>
          <option value="-title">По названию (Я–А)</option>
          <option value="status">По статусу</option>
        </select>
      </div>

      {actionError && (
        <div role="alert" className={styles.actionError}>
          {actionError}
        </div>
      )}

      {/* Таблица документов */}
      <div
        className={styles.tableWrapper}
        tabIndex={0}
        role="region"
        aria-labelledby={titleId}
      >
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              {!isProjectView && (
                <th scope="col" className={styles.th}>
                  Проект
                </th>
              )}
              <th scope="col" className={styles.th}>
                Документ
              </th>
              {!isProjectView && (
                <th scope="col" className={styles.th}>
                  Организация
                </th>
              )}
              <th scope="col" className={styles.th}>
                Автор
              </th>
              {isProjectView && (
                <th scope="col" className={styles.th}>
                  Изменён
                </th>
              )}
              <th scope="col" className={styles.th}>
                Статус
              </th>
              <th scope="col" className={styles.th}>
                Схема
              </th>
              <th scope="col" className={styles.thActions}>
                <span className={styles.visuallyHidden}>Действия</span>
              </th>
            </tr>
          </thead>

          <tbody>
            {loading ? (
              <tr>
                <td colSpan={columnCount} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>Загрузка документов...</div>
                </td>
              </tr>
            ) : visibleDocuments.length === 0 ? (
              <tr>
                <td colSpan={columnCount} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>
                    {errorMessage || 'Документы не найдены.'}
                  </div>
                </td>
              </tr>
            ) : (
              visibleDocuments.map((doc) => {
                const isMenuOpen = openMenuDocId === doc.id;

                return (
                  <tr key={doc.id} className={styles.tableBodyRow}>
                    {!isProjectView && (
                      <td className={styles.td}>
                        <Link
                          to={`/projects/${doc.projectId}/documents`}
                          state={{ projectName: doc.projectName }}
                          className={styles.primaryLink}
                        >
                          {doc.projectName}
                        </Link>
                      </td>
                    )}

                    <td className={styles.td}>
                      <Link
                        to={`/documents/${doc.id}/edit`}
                        state={{ projectName: doc.projectName }}
                        className={
                          isProjectView ? styles.primaryLink : styles.docTitleLink
                        }
                      >
                        {doc.title}
                      </Link>
                    </td>

                    {!isProjectView && (
                      <td className={styles.td}>
                        <span className={styles.mutedText}>{doc.organizationName}</span>
                      </td>
                    )}

                    <td className={styles.td}>
                      <span className={styles.mutedText}>
                        {doc.author || 'Не указан'}
                      </span>
                    </td>

                    {isProjectView && (
                      <td className={styles.td}>
                        <span className={styles.dateText}>
                          {formatDocumentDate(doc.updatedAt)}
                        </span>
                      </td>
                    )}

                    <td className={styles.td}>
                      <span className={STATUS_STYLE_CLASS[doc.status]}>
                        {STATUS_LABELS[doc.status]}
                      </span>
                    </td>

                    <td className={styles.td}>
                      <span className={styles.schemaText}>{doc.schemaCode}</span>
                    </td>

                    <td
                      className={styles.tdActions}
                      ref={isMenuOpen ? menuAnchorRef : undefined}
                    >
                      <button
                        type="button"
                        className={styles.moreButton}
                        aria-label={`Действия для документа ${doc.title}`}
                        aria-expanded={isMenuOpen}
                        aria-haspopup="menu"
                        onClick={() =>
                          setOpenMenuDocId(isMenuOpen ? null : doc.id)
                        }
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

                      {isMenuOpen && (
                        <div ref={menuPopupRef} className={styles.rowMenu} role="menu">
                          <button
                            type="button"
                            role="menuitem"
                            className={styles.rowMenuItem}
                            onClick={() => {
                              setOpenMenuDocId(null);
                              navigate(`/documents/${doc.id}/preview`, {
                                state: { projectName: doc.projectName },
                              });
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
                              navigate(`/documents/${doc.id}/edit`, {
                                state: { projectName: doc.projectName },
                              });
                            }}
                          >
                            {doc.status === 'archived' ? 'Просмотр (архив)' : 'В редактор'}
                          </button>

                          <button
                            type="button"
                            role="menuitem"
                            className={styles.rowMenuItem}
                            onClick={() => {
                              setOpenMenuDocId(null);
                              navigate(`/documents/${doc.id}/versions`, {
                                state: { projectName: doc.projectName },
                              });
                            }}
                          >
                            История версий
                          </button>

                          {!isViewer && (
                            <>
                              <button
                                type="button"
                                role="menuitem"
                                className={`${styles.rowMenuItem} ${styles.rowMenuItemArchive}`}
                                onClick={() => handleToggleArchive(doc)}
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
                        </div>
                      )}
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
              className={styles.paginationButton}
              disabled={page <= 1 || loading}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
            >
              Назад
            </button>
            <button
              type="button"
              className={styles.paginationButton}
              disabled={page >= Math.ceil(total / pageSize) || loading}
              onClick={() => setPage((p) => p + 1)}
            >
              Далее
            </button>
          </div>
        </nav>
      )}

      <dialog
        ref={deleteDialogRef}
        className={styles.confirmDialog}
        aria-labelledby="delete-doc-title"
        onClose={() => setPendingDeleteDoc(null)}
      >
        <h2 id="delete-doc-title" className={styles.dialogTitle}>
          Удалить документ?
        </h2>
        <p className={styles.dialogText}>
          Документ «{pendingDeleteDoc?.title}» будет скрыт из списков. Версии и проверки
          сохранятся в архиве системы.
        </p>
        <div className={styles.dialogActions}>
          <button
            type="button"
            autoFocus
            className={styles.secondaryPillButton}
            onClick={() => setPendingDeleteDoc(null)}
            disabled={deleting}
          >
            Отмена
          </button>
          <button
            type="button"
            className={styles.dangerPillButton}
            onClick={handleConfirmDelete}
            disabled={deleting}
          >
            {deleting ? 'Удаление...' : 'Удалить'}
          </button>
        </div>
      </dialog>
    </div>
  );
};

export default DocumentsPage;
