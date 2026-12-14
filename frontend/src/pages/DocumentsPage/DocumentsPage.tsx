// frontend/src/pages/DocumentsPage/DocumentsPage.tsx
import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import clsx from 'clsx';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  archiveDocument,
  deleteDocument,
  DEFAULT_DOCUMENT_KIND,
  documentKindLabel,
  schemaKindOf,
  getDocuments,
  getDocumentKinds,
  getSchemaVersions,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  type DocumentItem,
  type DocumentKindItem,
  type DocumentStatusCode,
} from '@/api';
import {
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  LoadingSkeleton,
  StatusBadge,
} from '@/components/ui/Ui';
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
 * Экран списка документов (записки, заключения, задания):
 * - без projectId — «Все документы» (/documents);
 * - с projectId — «Документы проекта» (/projects/:projectId/documents)
 *   с хлебными крошками и кнопками «Импорт XML» / «Создать документ».
 *
 * Поиск, статус, автор, сортировка и страница считаются на сервере. Вид документа
 * сервер не фильтрует (только точный код версии), поэтому выбор вида сужает уже
 * полученную страницу — она запрашивается с увеличенным размером.
 */
/** Сколько строк запрашивать, когда вид документа отбирается уже на клиенте. */
const KIND_FILTER_PAGE_SIZE = 100;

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
  // Сервер отдаёт страницу: «всего» и номер нужны, иначе список обрывается молча.
  const [page, setPage] = useState(1);
  const [total, setTotal] = useState(0);
  const pageSize = 20;
  const [loading, setLoading] = useState(true);
  // Схем много: фильтр хранит и версию, и вид документа.
  const [schemaOptions, setSchemaOptions] = useState<
    { code: string; kind: string; title: string }[]
  >([]);
  // Виды документа из GET /document-kinds: из них строится меню «Создать» и фильтр.
  const [kindItems, setKindItems] = useState<DocumentKindItem[]>([]);
  const availableKinds = useMemo(() => kindItems.map((item) => item.code), [kindItems]);
  const [createMenuOpen, setCreateMenuOpen] = useState(false);
  const [actionError, setActionError] = useState<Failure | null>(null);
  const [busyDocId, setBusyDocId] = useState<number | null>(null);
  const [pendingDelete, setPendingDelete] = useState<DocumentItem | null>(null);
  const { failure, fail, clear } = useFailure();

  const [searchQuery, setSearchQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<'all' | DocumentStatusCode>('all');
  const [schemaFilter, setSchemaFilter] = useState('all');
  // Фильтр по автору есть в макете (27, 28), но в запросе его заменяет authorId.
  const [authorFilter, setAuthorFilter] = useState('all');
  const [authorOptions, setAuthorOptions] = useState<{ id: number; name: string }[]>([]);
  const [sortBy, setSortBy] = useState<(typeof SORT_OPTIONS)[number]['value']>('-updatedAt');

  const [openMenuDocId, setOpenMenuDocId] = useState<number | null>(null);
  const menuAnchorRef = useRef<HTMLTableCellElement | null>(null);

  const searchInputId = useId();
  const sortSelectId = useId();
  const titleId = useId();

  // Загрузка списка: поиск с задержкой, чтобы не бить по серверу на каждую букву.
  const loadDocuments = useCallback(
    async (signal?: { cancelled: boolean }) => {
      // Отбор по виду сервер не умеет: он идёт по пришедшей странице.
      const filtersByKind = schemaFilter.startsWith('kind:') || schemaFilter.startsWith('schema:');

      const result = await getDocuments({
        projectId: isProjectView ? numericProjectId : undefined,
        q: searchQuery,
        status: statusFilter === 'all' ? undefined : statusFilter,
        // Сервер умеет фильтровать только по коду версии; вид отбираем на клиенте.
        schemaCode:
          schemaFilter.startsWith('schema:') ? (schemaFilter.split(':')[2] ?? undefined) : undefined,
        authorId: authorFilter === 'all' ? undefined : Number(authorFilter),
        sort: sortBy,
        page: filtersByKind ? 1 : page,
        // При отборе по виду страница сервера иначе обрезала бы выборку.
        pageSize: filtersByKind ? KIND_FILTER_PAGE_SIZE : pageSize,
      });

      if (signal?.cancelled) return;

      if (!result.ok) {
        setDocuments([]);
        fail(result);
      } else {
        clear();

        const filterKind = schemaFilter.startsWith('kind:')
          ? schemaFilter.slice('kind:'.length)
          : schemaFilter.startsWith('schema:')
            ? schemaFilter.split(':')[1]
            : null;

        const items = filterKind
          ? result.data.items.filter((doc) => (doc.kind ?? DEFAULT_DOCUMENT_KIND) === filterKind)
          : result.data.items;

        setDocuments(items);
        // При отборе по виду «всего» считаем по отобранным строкам.
        setTotal(filtersByKind ? items.length : result.data.total);
      }

      setLoading(false);
    },
    [
      isProjectView,
      numericProjectId,
      searchQuery,
      statusFilter,
      schemaFilter,
      authorFilter,
      sortBy,
      page,
      fail,
      clear,
    ]
  );

  // Фильтры и поиск меняют выборку: возвращаемся на первую страницу.
  useEffect(() => {
    setPage(1);
  }, [searchQuery, statusFilter, schemaFilter, authorFilter, isProjectView, numericProjectId]);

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

  // Авторы для фильтра: собираются из пришедших документов (автор приходит строкой).
  useEffect(() => {
    setAuthorOptions((prev) => {
      const known = new Map(prev.map((author) => [author.id, author.name]));
      let changed = false;

      for (const doc of documents) {
        if (!doc.author || doc.authorId === undefined) continue;
        if (!known.has(doc.authorId)) {
          known.set(doc.authorId, doc.author);
          changed = true;
        }
      }

      return changed
        ? [...known.entries()].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name, 'ru'))
        : prev;
    });
  }, [documents]);

  // Коды схем для фильтра: активные версии с сервера.
  useEffect(() => {
    let isMounted = true;
    getSchemaVersions().then((result) => {
      if (isMounted && result.ok) {
        setSchemaOptions(
          result.data.map((schema) => ({
            code: schema.code,
            kind: schemaKindOf(schema),
            title: schema.title,
          }))
        );
      }
    });
    return () => {
      isMounted = false;
    };
  }, []);

  // Виды документа для меню «Создать» и фильтра — отдельной ручкой: сервер отдаёт
  // код и название вида, которое задал администратор при загрузке схемы.
  useEffect(() => {
    let isMounted = true;
    getDocumentKinds().then((result) => {
      if (isMounted && result.ok) setKindItems(result.data);
    });
    return () => {
      isMounted = false;
    };
  }, []);

  // Закрытие меню «Создать документ» по клику вне меню и по Escape.
  useEffect(() => {
    if (!createMenuOpen) return;

    const handleEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setCreateMenuOpen(false);
    };

    const handleAnyClick = (event: MouseEvent) => {
      const target = event.target as HTMLElement | null;
      if (!target?.closest('[data-create-menu]')) setCreateMenuOpen(false);
    };

    document.addEventListener('keydown', handleEscape);
    document.addEventListener('mousedown', handleAnyClick);
    return () => {
      document.removeEventListener('keydown', handleEscape);
      document.removeEventListener('mousedown', handleAnyClick);
    };
  }, [createMenuOpen]);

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

  /** Удаление из списка: подтверждение → запрос → перечитывание списка. */
  const handleDelete = async () => {
    if (!pendingDelete) return;

    setBusyDocId(pendingDelete.id);
    const result = await deleteDocument(pendingDelete.id);
    setBusyDocId(null);
    setPendingDelete(null);

    if (!result.ok) {
      setActionError(toFailure(result));
      return;
    }

    await loadDocuments();
  };

  const pageTitle = isProjectView ? 'Документы проекта' : 'Все документы';

  useEffect(() => {
    document.title = `${pageTitle} | Memorandum`;
  }, [pageTitle]);

  const sortOptions = useMemo(() => SORT_OPTIONS, []);

  // Виды для фильтра: перечень с сервера, иначе — из активных схем, иначе —
  // из уже пришедших документов, чтобы фильтр не пустовал без ручки видов.
  const availableKindsForFilter = useMemo(() => {
    if (availableKinds.length > 0) return availableKinds;

    const fromSchemas = Array.from(new Set(schemaOptions.map((option) => option.kind)));
    if (fromSchemas.length > 0) return fromSchemas;

    return Array.from(
      new Set(documents.map((doc) => doc.kind).filter((kind): kind is string => Boolean(kind)))
    );
  }, [availableKinds, schemaOptions, documents]);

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
          {/* В макетах 27–28 под заголовком счётчика нет */}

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
            <div className={styles.createWrap} data-create-menu>
              <button
                type="button"
                className={styles.primaryPillButton}
                aria-haspopup="menu"
                aria-expanded={createMenuOpen}
                onClick={() => setCreateMenuOpen((prev) => !prev)}
              >
                Создать документ
              </button>

              {createMenuOpen && (
                <div className={styles.createMenu} role="menu">
                  {(availableKinds.length > 0 ? availableKinds : [DEFAULT_DOCUMENT_KIND]).map(
                    (kind) => (
                      <Link
                        key={kind}
                        to={`/projects/${numericProjectId}/documents/new?kind=${encodeURIComponent(kind)}`}
                        state={{ projectName: projectTitle, kind }}
                        role="menuitem"
                        className={styles.createMenuItem}
                        onClick={() => setCreateMenuOpen(false)}
                      >
                        {kindItems.find((item) => item.code === kind)?.title ??
                          documentKindLabel(kind)}
                      </Link>
                    )
                  )}

                  {availableKinds.length <= 1 && (
                    <p className={styles.createMenuHint}>
                      Другие виды появятся, когда администратор сервиса загрузит для них комплект
                      схемы.
                    </p>
                  )}
                </div>
              )}
            </div>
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
          value={authorFilter}
          onChange={(e) => setAuthorFilter(e.target.value)}
          aria-label="Автор"
        >
          <option value="all">Автор</option>
          {authorOptions.map((author) => (
            <option key={author.id} value={author.id}>
              {author.name}
            </option>
          ))}
        </select>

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
          aria-label="Вид документа и схема"
        >
          <option value="all">Вид документа</option>
          {/* Вид — отдельной строкой, его версии — вложенными: сервер фильтрует
              только по коду схемы и не знает вида, поэтому отбор идёт на клиенте. */}
          {availableKindsForFilter.map((kind) => (
            <optgroup
              key={kind}
              label={kindItems.find((item) => item.code === kind)?.title ?? documentKindLabel(kind)}
            >
              <option value={`kind:${kind}`}>
                Все версии ·{' '}
                {kindItems.find((item) => item.code === kind)?.title ?? documentKindLabel(kind)}
              </option>
              {schemaOptions
                .filter((option) => option.kind === kind)
                .map((option) => (
                  <option key={`${option.kind}-${option.code}`} value={`schema:${option.kind}:${option.code}`}>
                    {option.code}
                    {option.title ? ` — ${option.title}` : ''}
                  </option>
                ))}
            </optgroup>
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
            searchQuery.trim() ||
            statusFilter !== 'all' ||
            schemaFilter !== 'all' ||
            authorFilter !== 'all'
              ? 'Под выбранные фильтры ничего не подходит — измените условия поиска.'
              : isProjectView
                ? 'Создайте документ или импортируйте XML в проект.'
                : 'Документы появятся, когда вы создадите первый документ проекта.'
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
                      {/* Вид документа: в одной таблице лежат записки, заключения и задания. */}
                      <span className={styles.kindTag}>
                        {doc.kindTitle ?? documentKindLabel(doc.kind ?? DEFAULT_DOCUMENT_KIND)}
                      </span>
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
                      <span className={styles.schemaText}>
                        {/* Код версии без вида неоднозначен: «01.07» есть у разных видов */}
                        {doc.schemaCode}
                        {doc.kind ? ` · ${doc.kindTitle ?? documentKindLabel(doc.kind)}` : ''}
                      </span>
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
                            Открыть
                          </button>

                          <button
                            type="button"
                            role="menuitem"
                            className={styles.rowMenuItem}
                            onClick={() => {
                              setOpenMenuDocId(null);
                              navigate(`/documents/${doc.id}?tab=sections`);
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
                              navigate(`/documents/${doc.id}?tab=versions`);
                            }}
                          >
                            История версий
                          </button>

                          <button
                            type="button"
                            role="menuitem"
                            className={clsx(
                              styles.rowMenuItem,
                              doc.status !== 'archived' && styles.rowMenuItemArchive
                            )}
                            onClick={() => void handleToggleArchive(doc)}
                          >
                            {doc.status === 'archived' ? 'Вернуть из архива' : 'Архивировать'}
                          </button>

                          <button
                            type="button"
                            role="menuitem"
                            className={clsx(styles.rowMenuItem, styles.rowMenuItemDanger)}
                            onClick={() => {
                              setOpenMenuDocId(null);
                              setPendingDelete(doc);
                            }}
                          >
                            Удалить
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

      {!loading && documents.length > 0 && Math.ceil(total / pageSize) > 1 && (
        <div className={styles.pager}>
          <button
            type="button"
            className={styles.pagerButton}
            disabled={page <= 1}
            onClick={() => setPage((prev) => Math.max(1, prev - 1))}
          >
            Назад
          </button>
          <span className={styles.pagerInfo}>
            {schemaFilter.startsWith('kind:') || schemaFilter.startsWith('schema:')
              ? `Найдено документов: ${total}`
              : `Страница ${page} из ${Math.max(1, Math.ceil(total / pageSize))} · всего ${total}`}
          </span>
          <button
            type="button"
            className={styles.pagerButton}
            disabled={page >= Math.ceil(total / pageSize)}
            onClick={() => setPage((prev) => Math.min(Math.ceil(total / pageSize), prev + 1))}
          >
            Вперёд
          </button>
        </div>
      )}

      <ConfirmDialog
        open={pendingDelete !== null}
        title="Удалить документ?"
        text={
          pendingDelete
            ? `«${pendingDelete.title}» исчезнет из списков. Вернуть его сможет администратор организации.`
            : ''
        }
        confirmLabel="Удалить"
        variant="danger"
        busy={busyDocId !== null}
        onConfirm={() => void handleDelete()}
        onCancel={() => setPendingDelete(null)}
      />


    </div>
  );
};

export default DocumentsPage;
