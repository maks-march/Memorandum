// frontend/src/pages/AdminPage/SchemaCatalogDialog.tsx
import React, { useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import {
  getSchemaCatalog,
  getSchemaManifestDiff,
  schemaKindOf,
  type SchemaCatalog,
  type SchemaManifestDiffItem,
  type SchemaVersionAdminItem,
} from '@/api';
import { Button, ErrorAlert, LoadingSkeleton } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

type SchemaCatalogDialogProps = {
  /** Версия, состав которой смотрим. */
  version: SchemaVersionAdminItem;
  /** Все версии: из них выбирается версия для сравнения. */
  versions: SchemaVersionAdminItem[];
  onClose: () => void;
};

const DIFF_STATE_LABELS: Record<string, string> = {
  added: 'добавлено',
  removed: 'удалено',
  changed: 'изменено',
};

/**
 * Состав комплекта версии: `GET /admin/schema-versions/{code}/catalog` — типы,
 * ключи, словари и элементы, которые объявляет XSD. Здесь же сравнение каталога
 * с другой версией того же вида: `.../manifest/diff?from=`.
 */
export const SchemaCatalogDialog: React.FC<SchemaCatalogDialogProps> = ({
  version,
  versions,
  onClose,
}) => {
  const kind = schemaKindOf(version);
  const [catalog, setCatalog] = useState<SchemaCatalog | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);

  /** Версия для сравнения: по умолчанию предыдущая по коду того же вида. */
  const sameKind = useMemo(
    () => versions.filter((item) => schemaKindOf(item) === kind && item.code !== version.code),
    [versions, kind, version.code]
  );
  const [compareWith, setCompareWith] = useState(sameKind[0]?.code ?? '');
  const [diff, setDiff] = useState<SchemaManifestDiffItem[] | null>(null);
  const [diffBusy, setDiffBusy] = useState(false);

  useEffect(() => {
    let isMounted = true;

    setLoading(true);
    getSchemaCatalog(version.code, kind).then((result) => {
      if (!isMounted) return;

      setLoading(false);

      if (result.ok) setCatalog(result.data);
      else setFailure(toFailure(result));
    });

    return () => {
      isMounted = false;
    };
  }, [version.code, kind]);

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose();
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [onClose]);

  const runDiff = async () => {
    if (!compareWith) return;

    setDiffBusy(true);

    const result = await getSchemaManifestDiff(version.code, compareWith, kind);

    setDiffBusy(false);

    if (!result.ok) {
      setDiff(null);
      setFailure(toFailure(result));
      return;
    }

    setFailure(null);
    setDiff(result.data);
  };

  return (
    <div className={ui.overlay} role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        className={clsx(ui.modal, styles.modalWide)}
        role="dialog"
        aria-modal="true"
        aria-label={`Состав схемы ${version.code}`}
      >
        <h2 className={ui.modalTitle}>Состав схемы {version.code}</h2>
        <p className={ui.modalText}>
          {version.kindTitle || kind} · что объявляет загруженный XSD
        </p>

        {failure && (
          <ErrorAlert
            message={failure.message}
            hint={
              failure.status === 422
                ? 'Комплект не собран: пересоберите версию или загрузите схему заново.'
                : failure.action === 'conflict'
                  ? 'Код версии есть у нескольких видов: сравнение разных видов не делается.'
                  : undefined
            }
          />
        )}

        {loading ? (
          <LoadingSkeleton blocks={2} />
        ) : catalog ? (
          <>
            <div className={styles.catalogStats}>
              <span className={styles.catalogStat}>
                комплексных типов: <b>{catalog.complexTypes.length}</b>
              </span>
              <span className={styles.catalogStat}>
                простых типов: <b>{catalog.simpleTypes.length}</b>
              </span>
              <span className={styles.catalogStat}>
                элементов: <b>{catalog.elements.length}</b>
              </span>
              <span className={styles.catalogStat}>
                ключей: <b>{catalog.keys}</b>
              </span>
              <span className={styles.catalogStat}>
                словарей: <b>{catalog.dictionaries.length}</b>
              </span>
            </div>

            {catalog.dictionaries.length > 0 && (
              <table className={styles.table}>
                <thead>
                  <tr>
                    <th>Словарь</th>
                    <th>Название</th>
                    <th>Значений</th>
                  </tr>
                </thead>
                <tbody>
                  {catalog.dictionaries.map((dictionary) => (
                    <tr key={dictionary.code}>
                      <td className={styles.nameCell}>{dictionary.code}</td>
                      <td>{dictionary.name}</td>
                      <td>{dictionary.values}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}

            {catalog.elements.length > 0 && (
              <div className={styles.elementsBlock}>
                <span className={styles.catalogStat}>Элементы верхнего уровня</span>
                <p className={styles.elementsList}>
                  {catalog.elements.slice(0, 40).join(', ')}
                  {catalog.elements.length > 40 ? ` и ещё ${catalog.elements.length - 40}` : ''}
                </p>
              </div>
            )}
          </>
        ) : null}

        {sameKind.length > 0 && (
          <div className={styles.diffBlock}>
            <label className={styles.catalogSection}>
              <span>Сравнить с версией</span>
              <select
                className={styles.catalogSelect}
                value={compareWith}
                onChange={(event) => {
                  setCompareWith(event.target.value);
                  setDiff(null);
                }}
              >
                {sameKind.map((item) => (
                  <option key={item.code} value={item.code}>
                    {item.code}
                    {item.title ? ` — ${item.title}` : ''}
                  </option>
                ))}
              </select>
            </label>

            <Button variant="secondary" onClick={() => void runDiff()} disabled={diffBusy}>
              {diffBusy ? 'Сравниваем…' : 'Сравнить каталоги'}
            </Button>

            {diff && (
              <div className={styles.diffResult}>
                {diff.length === 0 ? (
                  <p className={styles.catalogStat}>Каталоги совпадают: полей не прибавилось и не убыло.</p>
                ) : (
                  <ul className={styles.diffList}>
                    {diff.map((item) => (
                      <li key={item.fieldId} className={styles.diffItem}>
                        <code>{item.fieldId}</code>
                        <span className={styles.diffState}>
                          {DIFF_STATE_LABELS[item.state] ?? item.state}
                        </span>
                        {item.state === 'changed' && (
                          <span className={styles.diffValues}>
                            {item.from ?? '—'} → {item.to ?? '—'}
                          </span>
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            )}
          </div>
        )}

        <div className={ui.modalActions}>
          <Button variant="secondary" onClick={onClose}>
            Закрыть
          </Button>
        </div>
      </div>
    </div>
  );
};

export default SchemaCatalogDialog;
