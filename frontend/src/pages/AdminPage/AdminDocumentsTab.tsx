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
  getAdminOrganizations,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  documentKindLabel,
  type AdminOrganizationItem,
  type DocumentItem,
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
  const [organizations, setOrganizations] = useState<AdminOrganizationItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [query, setQuery] = useState('');
  const [orgId, setOrgId] = useState('all');
  const [status, setStatus] = useState<'all' | DocumentStatusCode>('all');
  const [schemaCode, setSchemaCode] = useState('all');

  const [openMenuId, setOpenMenuId] = useState<number | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [pendingDelete, setPendingDelete] = useState<DocumentItem | null>(null);

  const load = useCallback(async () => {
    setLoading(true);

    const result = await getAdminDocuments({
      q: query,
      orgId: orgId === 'all' ? undefined : Number(orgId),
      status: status === 'all' ? undefined : status,
      // Ключ фильтра — «вид:код»; сервер принимает только код версии.
      schemaCode: schemaCode === 'all' ? undefined : schemaCode.split(':').slice(1).join(':'),
    });

    if (result.ok) {
      setDocuments(result.data.items);
      setFailure(null);
    } else {
      setDocuments([]);
      setFailure(toFailure(result));
    }

    setLoading(false);
  }, [query, orgId, status, schemaCode]);

  useEffect(() => {
    const timeoutId = setTimeout(() => void load(), 150);
    return () => clearTimeout(timeoutId);
  }, [load]);

  useEffect(() => {
    void getAdminOrganizations().then((result) => {
      if (result.ok) setOrganizations(result.data);
    });
  }, []);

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

  // Коды версий повторяются у разных видов документа: ключ фильтра — пара «вид + код».
  const schemaOptions = Array.from(
    new Map(
      documents.map((document) => [
        `${document.kind ?? ''}:${document.schemaCode}`,
        {
          value: document.schemaCode,
          label: document.kind
            ? `${document.schemaCode} · ${document.kindTitle ?? documentKindLabel(document.kind)}`
            : document.schemaCode,
        },
      ])
    ).entries()
  ).map(([key, option]) => ({ key, ...option }));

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
          value={orgId}
          onChange={(event) => setOrgId(event.target.value)}
          aria-label="Организация"
        >
          <option value="all">Организация</option>
          {organizations.map((organization) => (
            <option key={organization.id} value={organization.id}>
              {organization.name}
            </option>
          ))}
        </select>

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
          value={schemaCode}
          onChange={(event) => setSchemaCode(event.target.value)}
          aria-label="Схема XML"
        >
          <option value="all">Схема XML</option>
          {schemaOptions.map((option) => (
            <option key={option.key} value={option.key}>
              {option.label}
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
