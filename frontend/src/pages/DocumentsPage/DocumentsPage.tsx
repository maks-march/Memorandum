// frontend/src/pages/DocumentsPage/DocumentsPage.tsx
import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  archiveDocument,
  getDocuments,
  getSchemaVersions,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  type DocumentItem,
  type DocumentStatusCode,
} from '@/api';
import { Button, EmptyState, ErrorAlert, LoadingSkeleton, StatusBadge } from '@/components/ui/Ui';
import { toFailure, useFailure, type Failure } from '@/lib/errors';
import { formatDocumentDate, useProjectTitle } from './documentHelpers';
import styles from './DocumentsPage.module.css';

const STATUS_OPTIONS: DocumentStatusCode[] = ['draft', 'verified', 'has_errors', 'archived'];

const SORT_OPTIONS = [
  { value: '-updatedAt', label: 'По последнему изменению' },
  { value: 'title', label: 'По названию (А–Я)' },
  { value: 'status', label: 'По статусу' },
] as const;

type LocationState = {
  projectName?: string;
} | null;

/**
 * Экран списка пояснительных записок:
 * - без projectId — «Все документы» (/documents);
 * - с projectId — «Документы проекта» (/projects/:projectId/documents)
 *   с хлебными крошками и кнопками «Импорт XML» / «Создать записку».
 *
 * Фильтры, сортировка и страница считаются на сервере: клиент только
 * отправляет коды домена и рисует ответ.
 */
export const DocumentsPage: React.FC = () => {
  const { projectId: projectIdParam } = useParams<{ projectId?: string }>();
  const location = useLocation();
  const navigate = useNavigate();

  const numericProjectId = projectIdParam !== undefined ? Number(projectIdParam) : undefined;
  const isProjectView = numericProjectId !== undefined && !Number.isNaN(numericProjectId);

  const locationState = location.state as LocationState;
  const projectTitle = useProjectTitle(
    isProjectView ? numericProjectId : undefined,
    locationState?.projectName
  );

  const [documents, setDocuments] = useState<DocumentItem[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [schemaOptions, setSchemaOptions] = useState<string[]>([]);
  const [actionError, setActionError] = useState<Failure | null>(null);
  const [busyDocId, setBusyDocId] = useState<number | null>(null);
  const { failure, fail, clear } = useFailure();

  const [searchQuery, setSearchQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<'all' | DocumentStatusCode>('all');
  const [schemaFilter, setSchemaFilter] = useState('all');
  const [sortBy, setSortBy] = useState<(typeof SORT_OPTIONS)[number]['value']>('-updatedAt');

  const [openMenuDocId, setOpenMenuDocId] = useState<number | null>(null);
  const menuAnchorRef = useRef<HTMLTableCellElement | null>(null);

  const searchInputId = useId();
  const sortSelectId = useId();
  const titleId = useId();

  // Загрузка списка: поиск с задержкой, чтобы не бить по серверу на каждую букву.
  const loadDocuments = useCallback(
    async (signal?: { cancelled: boolean }) => {
      const result = await getDocuments({
        projectId: isProjectView ? numericProjectId : undefined,
        q: searchQuery,
        status: statusFilter === 'all' ? undefined : statusFilter,
        schemaCode: schemaFilter === 'all' ? undefined : schemaFilter,
        sort: sortBy,
      });

      if (signal?.cancelled) return;

      if (!result.ok) {
        setDocuments([]);
        setTotal(0);
        fail(result);
      } else {
        clear();
        setDocuments(result.data.items);
        setTotal(result.data.total);
      }

      setLoading(false);
    },
    [isProjectView, numericProjectId, searchQuery, statusFilter, schemaFilter, sortBy, fail, clear]
  );

  useEffect(() => {
    const signal = { cancelled: false };
    setLoading(true);

    const timeoutId = setTimeout(() => {
      void loadDocuments(signal);
    }, 150);

    return () => {
      signal.cancelled = true;
      clearTimeout(timeoutId);
    };
  }, [loadDocuments]);

  // Коды схем для фильтра: активные версии с сервера.
  useEffect(() => {
    let isMounted = true;
    getSchemaVersions().then((result) => {
      if (isMounted && result.ok) {
        setSchemaOptions(result.data.map((schema) => schema.code));
      }
    });
    return () => {
      isMounted = false;
    };
  }, []);

  // Закрытие меню строки по клику вне меню и по Escape.
  useEffect(() => {
    if (openMenuDocId === null) return;

    const handleOutsideClick = (event: MouseEvent) => {
      if (menuAnchorRef.current && !menuAnchorRef.current.contains(event.target as Node)) {
        setOpenMenuDocId(null);
      }
    };

    const handleEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setOpenMenuDocId(null);
    };

    document.addEventListener('mousedown', handleOutsideClick);
    document.addEventListener('keydown', handleEscape);
    return () => {
      document.removeEventListener('mousedown', handleOutsideClick);
      document.removeEventListener('keydown', handleEscape);
    };
  }, [openMenuDocId]);

  const handleToggleArchive = async (doc: DocumentItem) => {
    setOpenMenuDocId(null);
    setActionError(null);
    setBusyDocId(doc.id);

    const result =
      doc.status === 'archived'
        ? await unarchiveDocument(doc.id)
        : await archiveDocument(doc.id);

    setBusyDocId(null);

    if (!result.ok) {
      setActionError(toFailure(result));
      return;
    }

    // Восстановление возвращает прежний статус — локально его не угадать.
    await loadDocuments();
  };

  const pageTitle = isProjectView ? 'Документы проекта' : 'Все документы';

  useEffect(() => {
    document.title = `${pageTitle} | Memorandum`;
  }, [pageTitle]);

  const sortOptions = useMemo(() => SORT_OPTIONS, []);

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
        <div>
          <h1 id={titleId} className={styles.title}>
            {pageTitle}
          </h1>
          {!loading && !failure && (
            <p className={styles.subtitleCount}>
              {total === 0 ? 'Нет документов' : `Всего документов: ${total}`}
            </p>
          )}
        </div>

        {isProjectView && (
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

        <select
          className={styles.select}
          value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value as 'all' | DocumentStatusCode)}
          aria-label="Статус"
        >
          <option value="all">Статус</option>
          {STATUS_OPTIONS.map((status) => (
            <option key={status} value={status}>
              {DOCUMENT_STATUS_LABELS[status]}
            </option>
          ))}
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

      <div className={styles.sortRow}>
        <label htmlFor={sortSelectId} className={styles.sortLabel}>
          Сортировка:
        </label>
        <select
          id={sortSelectId}
          className={`${styles.select} ${styles.sortSelect}`}
          value={sortBy}
          onChange={(e) => setSortBy(e.target.value as (typeof SORT_OPTIONS)[number]['value'])}
        >
          {sortOptions.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      </div>

      {failure && (
        <ErrorAlert
          message={failure.message}
          actionLabel={failure.action === 'login' ? 'Войти' : 'Повторить'}
          onAction={() => (failure.action === 'login' ? navigate('/login') : void loadDocuments())}
        />
      )}

      {actionError && (
        <ErrorAlert
          message={actionError.message}
          title="Не удалось изменить документ"
          actionLabel="Закрыть"
          onAction={() => setActionError(null)}
        />
      )}

      {loading ? (
        <LoadingSkeleton blocks={3} />
      ) : documents.length === 0 && !failure ? (
        <EmptyState
          title="Документов нет"
          hint={
            searchQuery.trim() || statusFilter !== 'all' || schemaFilter !== 'all'
              ? 'Под выбранные фильтры ничего не подходит — измените условия поиска.'
              : isProjectView
                ? 'Создайте записку или импортируйте XML в проект.'
                : 'Документы появятся, когда вы создадите первую пояснительную записку.'
          }
        />
      ) : (
        <div className={styles.tableWrapper} tabIndex={0} role="region" aria-labelledby={titleId}>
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
              {documents.map((doc) => {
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
                        to={`/documents/${doc.id}`}
                        className={isProjectView ? styles.primaryCellText : styles.docTitleText}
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
                      <span className={styles.mutedText}>{doc.author || 'Не указан'}</span>
                    </td>

                    {isProjectView && (
                      <td className={styles.td}>
                        <span className={styles.dateText}>{formatDocumentDate(doc.updatedAt)}</span>
                      </td>
                    )}

                    <td className={styles.td}>
                      <StatusBadge status={doc.status} />
                    </td>

                    <td className={styles.td}>
                      <span className={styles.schemaText}>{doc.schemaCode}</span>
                    </td>

                    <td className={styles.tdActions} ref={isMenuOpen ? menuAnchorRef : undefined}>
                      <button
                        type="button"
                        className={styles.moreButton}
                        aria-label={`Действия для документа ${doc.title}`}
                        aria-expanded={isMenuOpen}
                        aria-haspopup="menu"
                        disabled={busyDocId === doc.id}
                        onClick={() => setOpenMenuDocId(isMenuOpen ? null : doc.id)}
                      >
                        <svg width="16" height="4" viewBox="0 0 16 4" fill="currentColor" aria-hidden="true">
                          <circle cx="2" cy="2" r="1.5" />
                          <circle cx="8" cy="2" r="1.5" />
                          <circle cx="14" cy="2" r="1.5" />
                        </svg>
                      </button>

                      {isMenuOpen && (
                        <div className={styles.rowMenu} role="menu">
                          <button
                            type="button"
                            role="menuitem"
                            className={styles.rowMenuItem}
                            onClick={() => {
                              setOpenMenuDocId(null);
                              navigate(`/documents/${doc.id}`);
                            }}
                          >
                            Открыть карточку
                          </button>

                          {!isProjectView && (
                            <button
                              type="button"
                              role="menuitem"
                              className={styles.rowMenuItem}
                              onClick={() => {
                                setOpenMenuDocId(null);
                                navigate(`/projects/${doc.projectId}/documents`, {
                                  state: { projectName: doc.projectName },
                                });
                              }}
                            >
                              Документы проекта
                            </button>
                          )}

                          <button
                            type="button"
                            role="menuitem"
                            className={styles.rowMenuItem}
                            onClick={() => void handleToggleArchive(doc)}
                          >
                            {doc.status === 'archived' ? 'Вернуть из архива' : 'В архив'}
                          </button>
                        </div>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {!loading && documents.length > 0 && (
        <p className={styles.footerHint}>
          <Button variant="secondary" onClick={() => void loadDocuments()} disabled={busyDocId !== null}>
            Обновить список
          </Button>
        </p>
      )}
    </div>
  );
};

export default DocumentsPage;
