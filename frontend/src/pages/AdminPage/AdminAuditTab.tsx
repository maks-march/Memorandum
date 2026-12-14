// frontend/src/pages/AdminPage/AdminAuditTab.tsx
//
// Вкладка «Журнал» (GET /admin/audit): кто, что и когда сделал.
// Записи идут от новых к старым, фильтры — сущность, её идентификатор и автор.
//
// Отдельная вкладка нужна для разбора спорных случаев: по журналу видно, кто
// снял версию, кто удалил документ и кто менял участников.

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { getAdminAudit, type AuditEntryItem, type AuditPage } from '@/api';
import { Button, EmptyState, ErrorAlert, LoadingSkeleton } from '@/components/ui/Ui';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

const PAGE_SIZE = 20;

/** Действия домена — по-русски; незнакомое действие показывается кодом. */
const ACTION_LABELS: Record<string, string> = {
  Created: 'Создано',
  Updated: 'Изменено',
  Deleted: 'Удалено',
  Archived: 'В архив',
  Unarchived: 'Из архива',
  Restored: 'Восстановлено',
  Verified: 'Проверено',
  Imported: 'Импорт XML',
  Filled: 'Заполнено',
  Uploaded: 'Загружено',
  Compiled: 'Пересобрано',
  Activated: 'Включено',
  Deactivated: 'Выключено',
};

/** Сущности — так же: код домена, но с понятной подписью. */
const ENTITY_LABELS: Record<string, string> = {
  Document: 'Документ',
  DocumentVersion: 'Версия документа',
  Project: 'Проект',
  Organization: 'Организация',
  SchemaVersion: 'Версия схемы',
  User: 'Пользователь',
  Participant: 'Участник',
  Attachment: 'Вложение',
};

export const AdminAuditTab: React.FC = () => {
  const [page, setPage] = useState<AuditPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [pageNumber, setPageNumber] = useState(1);
  const [entity, setEntity] = useState('all');
  const [authorId, setAuthorId] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setFailure(null);

    const userId = Number(authorId);
    const result = await getAdminAudit({
      entity: entity === 'all' ? undefined : entity,
      userId: Number.isInteger(userId) && userId > 0 ? userId : undefined,
      page: pageNumber,
      pageSize: PAGE_SIZE,
    });

    if (result.ok) setPage(result.data);
    else {
      setFailure(toFailure(result));
      setPage(null);
    }

    setLoading(false);
  }, [entity, authorId, pageNumber]);

  useEffect(() => {
    void load();
  }, [load]);

  const pages = page ? Math.max(1, Math.ceil(page.total / page.pageSize)) : 1;

  return (
    <>
      <div className={styles.filters}>
        <select
          className={styles.filterSelect}
          value={entity}
          aria-label="Сущность"
          onChange={(event) => {
            setEntity(event.target.value);
            setPageNumber(1);
          }}
        >
          <option value="all">Все сущности</option>
          {Object.entries(ENTITY_LABELS).map(([code, label]) => (
            <option key={code} value={code}>
              {label}
            </option>
          ))}
        </select>

        <input
          type="number"
          min={1}
          className={styles.searchInput}
          placeholder="Идентификатор автора"
          value={authorId}
          aria-label="Идентификатор автора"
          onChange={(event) => {
            setAuthorId(event.target.value);
            setPageNumber(1);
          }}
        />
      </div>

      {failure && <ErrorAlert message={failure.message} />}
      {loading && <LoadingSkeleton blocks={2} />}

      {!loading && page && page.items.length === 0 && (
        <EmptyState title="Записей нет" hint="Под выбранные фильтры журнал пуст." />
      )}

      {!loading && page && page.items.length > 0 && (
        <>
          <div className={clsx(styles.tableCard)}>
            <table className={styles.table}>
              <thead>
                <tr>
                  <th scope="col">Когда</th>
                  <th scope="col">Кто</th>
                  <th scope="col">Что</th>
                  <th scope="col">Объект</th>
                  <th scope="col">Организация</th>
                </tr>
              </thead>

              <tbody>
                {page.items.map((entry: AuditEntryItem) => (
                  <tr key={entry.id}>
                    <td>{formatDateTime(entry.createdAt)}</td>
                    <td>{entry.userName ?? 'Система'}</td>
                    <td>{ACTION_LABELS[entry.action] ?? entry.action}</td>
                    <td>
                      {ENTITY_LABELS[entry.entity] ?? entry.entity}
                      {entry.entityId ? ` №${entry.entityId}` : ''}
                    </td>
                    <td>{entry.organizationName ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className={styles.pager}>
            <Button
              variant="secondary"
              disabled={pageNumber <= 1 || loading}
              onClick={() => setPageNumber((prev) => Math.max(1, prev - 1))}
            >
              Назад
            </Button>
            <span className={styles.pagerInfo}>
              Страница {page.page} из {pages} · всего {page.total}
            </span>
            <Button
              variant="secondary"
              disabled={pageNumber >= pages || loading}
              onClick={() => setPageNumber((prev) => Math.min(pages, prev + 1))}
            >
              Вперёд
            </Button>
          </div>
        </>
      )}
    </>
  );
};
