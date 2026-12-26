import React, { useCallback, useEffect, useRef, useState } from 'react';
import { getAdminErrors, type AdminErrorItem } from '@/api';
import { formatDateTimeRu } from '@/utils/format';
import styles from './AdminPage.module.css';

export const AdminErrorsTab: React.FC = React.memo(() => {
  const [items, setItems] = useState<AdminErrorItem[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const pageSize = 20;
  const [level, setLevel] = useState('all');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const reqIdRef = useRef(0);

  useEffect(() => {
    setPage(1);
  }, [level]);

  const fetchErrors = useCallback(async () => {
    const reqId = ++reqIdRef.current;
    setLoading(true);
    setError(null);
    const res = await getAdminErrors({
      level: level !== 'all' ? level : undefined,
      page,
      pageSize,
    });
    if (reqIdRef.current !== reqId) return;
    if (res.ok) {
      setItems(res.data.items);
      setTotal(res.data.total);
    } else {
      setItems([]);
      setTotal(0);
      setError(res.error);
    }
    setLoading(false);
  }, [level, page]);

  useEffect(() => {
    void fetchErrors();
  }, [fetchErrors]);

  return (
    <section>
      <div className={styles.toolbar}>
        <select
          className={styles.select}
          value={level}
          onChange={(e) => setLevel(e.target.value)}
          aria-label="Уровень ошибки"
        >
          <option value="all">Все уровни</option>
          <option value="Warning">Предупреждение</option>
          <option value="Error">Ошибка</option>
          <option value="Fatal">Критическая</option>
        </select>

        <button
          type="button"
          className={styles.secondaryPillSmall}
          disabled={loading}
          onClick={() => void fetchErrors()}
        >
          {loading ? 'Обновление...' : 'Обновить'}
        </button>
      </div>

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>Уровень</th>
              <th scope="col" className={styles.th}>Код</th>
              <th scope="col" className={styles.th}>Сообщение</th>
              <th scope="col" className={styles.th}>Путь</th>
              <th scope="col" className={styles.th}>Повторов</th>
              <th scope="col" className={styles.th}>Время</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={6} className={styles.emptyCell}>
                  Загрузка журнала ошибок...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={6} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : items.length === 0 ? (
              <tr>
                <td colSpan={6} className={styles.emptyCell}>
                  Технические ошибки не зафиксированы.
                </td>
              </tr>
            ) : (
              items.map((item) => (
                <tr key={item.id} className={styles.tableRow}>
                  <td className={styles.td}>
                    <span
                      className={
                        item.level === 'Warning'
                          ? styles.statusDraft
                          : styles.statusHasErrors
                      }
                    >
                      {item.level}
                    </span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.boldText}>{item.code}</span>
                  </td>
                  <td className={styles.td}>{item.message}</td>
                  <td className={styles.td}>{item.path || '—'}</td>
                  <td className={styles.td}>{item.repeatCount}</td>
                  <td className={styles.td}>{formatDateTimeRu(item.lastOccurredAt)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>

      {total > pageSize && (
        <nav className={styles.paginationRow} aria-label="Страницы журнала ошибок">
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
    </section>
  );
});
