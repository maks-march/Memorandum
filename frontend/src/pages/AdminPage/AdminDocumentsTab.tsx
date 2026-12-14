// frontend/src/pages/AdminPage/AdminDocumentsTab.tsx
//
// Вкладка «Документы» (макет 16): все документы всех организаций с фильтрами
// и теми же действиями, что в списке документов — открыть, в редактор,
// история версий, архивировать, удалить.
//
// Данные — GET /admin/documents: страница всех документов организаций с фильтрами
// по статусу, виду документа, проекту и поиском по заголовку.

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { useNavigate } from 'react-router-dom';
import {
  archiveDocument,
  deleteDocument,
  getAdminDocuments,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  DOCUMENT_KIND_LABELS,
  getDocumentKinds,
  documentKindLabel,
  type DocumentItem,
  type DocumentKindItem,
  type DocumentKindCode,
  type DocumentStatusCode,
} from '@/api';
import {
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  LoadingSkeleton,
  StatusBadge,
} from '@/components/ui/Ui';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

const STATUS_OPTIONS: DocumentStatusCode[] = ['draft', 'has_errors', 'verified', 'archived'];

export const AdminDocumentsTab: React.FC = () => {
  const navigate = useNavigate();

  const [documents, setDocuments] = useState<DocumentItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [query, setQuery] = useState('');
  const [status, setStatus] = useState<'all' | DocumentStatusCode>('all');
  const [kindFilter, setKindFilter] = useState('all');
  // Сервер отдаёт страницу: без «всего» и номера страницы список обрывается молча.
  const [page, setPage] = useState(1);
  const [total, setTotal] = useState(0);
  const pageSize = 20;

  const [openMenuId, setOpenMenuId] = useState<number | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [pendingDelete, setPendingDelete] = useState<DocumentItem | null>(null);
  /** Виды документа из GET /document-kinds: подписи задаёт администратор при загрузке. */
  const [kinds, setKinds] = useState<DocumentKindItem[]>([]);

  useEffect(() => {
    let isMounted = true;

    getDocumentKinds().then((result) => {
      if (isMounted && result.ok) setKinds(result.data);
    });

    return () => {
      isMounted = false;
    };
  }, []);

  const load = useCallback(async () => {
    setLoading(true);

    const result = await getAdminDocuments({
      q: query,
      // Сервер фильтрует документы по проекту; организация в запросе не участвует.
      status: status === 'all' ? undefined : status,
      kind: kindFilter === 'all' ? undefined : (kindFilter as DocumentKindCode),
      page,
      pageSize,
    });

    if (result.ok) {
      setDocuments(result.data.items);
      setTotal(result.data.total);
      setFailure(null);
    } else {
      setDocuments([]);
      setTotal(0);
      setFailure(toFailure(result));
    }

    setLoading(false);
  }, [query, status, kindFilter, page]);

  // Смена фильтра возвращает на первую страницу: иначе выборка «съезжает».
  useEffect(() => {
    setPage(1);
  }, [query, status, kindFilter]);

  useEffect(() => {
    const timeoutId = setTimeout(() => void load(), 150);
    return () => clearTimeout(timeoutId);
  }, [load]);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  const toggleArchive = async (document: DocumentItem) => {
    setOpenMenuId(null);
    setBusyId(document.id);

    const result =
      document.status === 'archived'
        ? await unarchiveDocument(document.id)
        : await archiveDocument(document.id);

    setBusyId(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setNotice(
      document.status === 'archived' ? 'Документ возвращён из архива' : 'Документ отправлен в архив'
    );
    void load();
  };

  const confirmDelete = async () => {
    if (!pendingDelete) return;

    setBusyId(pendingDelete.id);
    const result = await deleteDocument(pendingDelete.id);
    setBusyId(null);
    setPendingDelete(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setNotice('Документ удалён');
    void load();
  };

  /** Виды для фильтра: перечень сервера, иначе — известные клиенту подписи. */
  const kindOptions: [string, string][] =
    kinds.length > 0
      ? kinds.map((item) => [item.code, item.title])
      : Object.entries(DOCUMENT_KIND_LABELS);
  const lastPage = Math.max(1, Math.ceil(total / pageSize));

  return (
    <>
      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'forbidden'
              ? 'Раздел доступен администратору сервиса.'
              : undefined
          }
        />
      )}
      {notice && <ErrorAlert message={notice} title="Готово" />}

      <div className={styles.filters}>
        <input
          className={styles.searchInput}
          placeholder="Поиск"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          aria-label="Поиск документов"
        />

        <select
          className={styles.filterSelect}
          value={status}
          onChange={(event) => setStatus(event.target.value as 'all' | DocumentStatusCode)}
          aria-label="Статус"
        >
          <option value="all">Статус</option>
          {STATUS_OPTIONS.map((code) => (
            <option key={code} value={code}>
              {DOCUMENT_STATUS_LABELS[code]}
            </option>
          ))}
        </select>

        <select
          className={styles.filterSelect}
          value={kindFilter}
          onChange={(event) => setKindFilter(event.target.value)}
          aria-label="Вид документа"
        >
          <option value="all">Вид документа</option>
          {kindOptions.map(([code, label]) => (
            <option key={code} value={code}>
              {label}
            </option>
          ))}
        </select>
      </div>

      {loading ? (
        <LoadingSkeleton blocks={2} />
      ) : documents.length === 0 ? (
        <EmptyState
          title="Документов нет"
          hint={failure ? 'Проверьте права: раздел доступен администратору сервиса.' : 'Под фильтры ничего не подходит.'}
        />
      ) : (
        <div className={styles.tableCard}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Проект</th>
                <th>Документ</th>
                <th>Организация</th>
                <th>Автор</th>
                <th>Изменён</th>
                <th>Статус</th>
                <th>Схема</th>
                <th aria-label="Действия" />
              </tr>
            </thead>
            <tbody>
              {documents.map((document) => (
                <tr key={document.id}>
                  <td className={styles.nameCell}>{document.projectName}</td>
                  <td>{document.title}</td>
                  <td>{document.organizationName}</td>
                  <td>{document.author ?? '—'}</td>
                  <td>{formatDateTime(document.updatedAt)}</td>
                  <td>
                    <StatusBadge status={document.status} />
                  </td>
                  <td>
                    {document.schemaCode}
                    {document.kind ? ` · ${document.kindTitle ?? documentKindLabel(document.kind)}` : ''}
                  </td>
                  <td className={styles.actionsCell}>
                    <button
                      type="button"
                      className={styles.moreButton}
                      aria-label={`Действия для документа ${document.title}`}
                      aria-expanded={openMenuId === document.id}
                      disabled={busyId === document.id}
                      onClick={() => setOpenMenuId(openMenuId === document.id ? null : document.id)}
                    >
                      <svg width="16" height="4" viewBox="0 0 16 4" fill="currentColor" aria-hidden="true">
                        <circle cx="2" cy="2" r="1.5" />
                        <circle cx="8" cy="2" r="1.5" />
                        <circle cx="14" cy="2" r="1.5" />
                      </svg>
                    </button>

                    {openMenuId === document.id && (
                      <div className={styles.rowMenu} role="menu">
                        <button
                          type="button"
                          role="menuitem"
                          className={styles.rowMenuItem}
                          onClick={() => navigate(`/documents/${document.id}`)}
                        >
                          Открыть
                        </button>
                        <button
                          type="button"
                          role="menuitem"
                          className={styles.rowMenuItem}
                          onClick={() => navigate(`/documents/${document.id}?tab=sections`)}
                        >
                          В редактор
                        </button>
                        <button
                          type="button"
                          role="menuitem"
                          className={styles.rowMenuItem}
                          onClick={() => navigate(`/documents/${document.id}?tab=versions`)}
                        >
                          История версий
                        </button>
                        <button
                          type="button"
                          role="menuitem"
                          className={clsx(styles.rowMenuItem, styles.rowMenuItemArchive)}
                          onClick={() => void toggleArchive(document)}
                        >
                          {document.status === 'archived' ? 'Вернуть из архива' : 'Архивировать'}
                        </button>
                        <button
                          type="button"
                          role="menuitem"
                          className={clsx(styles.rowMenuItem, styles.rowMenuItemDanger)}
                          onClick={() => {
                            setOpenMenuId(null);
                            setPendingDelete(document);
                          }}
                        >
                          Удалить
                        </button>
                      </div>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {!loading && documents.length > 0 && lastPage > 1 && (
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
            Страница {page} из {lastPage} · всего {total}
          </span>
          <button
            type="button"
            className={styles.pagerButton}
            disabled={page >= lastPage}
            onClick={() => setPage((prev) => Math.min(lastPage, prev + 1))}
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
            ? `«${pendingDelete.title}» исчезнет из списков у всей организации.`
            : ''
        }
        confirmLabel="Удалить"
        variant="danger"
        busy={busyId !== null}
        onConfirm={() => void confirmDelete()}
        onCancel={() => setPendingDelete(null)}
      />
    </>
  );
};

export default AdminDocumentsTab;
