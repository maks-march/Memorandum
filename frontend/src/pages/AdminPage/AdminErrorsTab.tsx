// frontend/src/pages/AdminPage/AdminErrorsTab.tsx
//
// Вкладка «Ошибки» (GET /admin/errors): журнал приложения с уровнем, кодом,
// путём запроса и TraceId — по нему ошибка ищется в логах.
//
// Журнал группирует повторы: одна и та же ошибка даёт одну строку со счётчиком
// и временем последнего случая, поэтому экран не тонет в одинаковых записях.

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { getAdminErrors, type AppErrorItem, type AppErrorPage } from '@/api';
import { Button, EmptyState, ErrorAlert, LoadingSkeleton } from '@/components/ui/Ui';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

const PAGE_SIZE = 20;

const LEVEL_LABELS: Record<string, string> = {
  Warning: 'Предупреждение',
  Error: 'Ошибка',
  Fatal: 'Критическая',
};

export const AdminErrorsTab: React.FC = () => {
  const [page, setPage] = useState<AppErrorPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [pageNumber, setPageNumber] = useState(1);
  const [level, setLevel] = useState('all');

  const load = useCallback(async () => {
    setLoading(true);
    setFailure(null);

    const result = await getAdminErrors({
      level: level === 'all' ? undefined : level,
      page: pageNumber,
      pageSize: PAGE_SIZE,
    });

    if (result.ok) setPage(result.data);
    else {
      setFailure(toFailure(result));
      setPage(null);
    }

    setLoading(false);
  }, [level, pageNumber]);

  useEffect(() => {
    void load();
  }, [load]);

  const pages = page ? Math.max(1, Math.ceil(page.total / page.pageSize)) : 1;

  return (
    <>
      <div className={styles.filters}>
        <select
          className={styles.filterSelect}
          value={level}
          aria-label="Уровень"
          onChange={(event) => {
            setLevel(event.target.value);
            setPageNumber(1);
          }}
        >
          <option value="all">Все уровни</option>
          {Object.entries(LEVEL_LABELS).map(([code, label]) => (
            <option key={code} value={code}>
              {label}
            </option>
          ))}
        </select>
      </div>

      {failure && <ErrorAlert message={failure.message} />}
      {loading && <LoadingSkeleton blocks={2} />}

      {!loading && page && page.items.length === 0 && (
        <EmptyState
          title="Ошибок нет"
          hint="Журнал пуст: за выбранный уровень записей не было."
        />
      )}

      {!loading && page && page.items.length > 0 && (
        <>
          <div className={clsx(styles.tableCard)}>
            <table className={styles.table}>
              <thead>
                <tr>
                  <th scope="col">Уровень</th>
                  <th scope="col">Код</th>
                  <th scope="col">Сообщение</th>
                  <th scope="col">Путь</th>
                  <th scope="col">Повторов</th>
                  <th scope="col">Последний раз</th>
                </tr>
              </thead>

              <tbody>
                {page.items.map((item: AppErrorItem) => (
                  <tr key={item.id} className={item.level === 'Fatal' ? styles.rowMuted : undefined}>
                    <td>
                      <span
                        className={
                          item.level === 'Warning' ? styles.statusActive : styles.statusBlocked
                        }
                      >
                        {LEVEL_LABELS[item.level] ?? item.level}
                      </span>
                    </td>
                    <td>
                      <code>{item.code}</code>
                      {item.traceId && <span className={styles.hint}>{item.traceId}</span>}
                    </td>
                    <td>{item.message}</td>
                    <td>
                      <code>{item.path ?? '—'}</code>
                    </td>
                    <td>{item.repeatCount}</td>
                    <td>{formatDateTime(item.lastOccurredAt)}</td>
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
