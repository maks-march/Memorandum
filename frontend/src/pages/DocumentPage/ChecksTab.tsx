// frontend/src/pages/DocumentPage/ChecksTab.tsx
//
// Проверка документа: история проверок. Самого запуска проверки на сервере
// ещё нет (POST /documents/{id}/validate), поэтому кнопки «Проверить» здесь
// нет — экран честно показывает, что проверок не было.

import React, { useCallback, useEffect, useState } from 'react';
import { getDocumentChecks, type DocumentCheck } from '@/api';
import { Button, EmptyState, ErrorAlert, InfoAlert, LoadingSkeleton } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import styles from './DocumentPage.module.css';

export const ChecksTab: React.FC<{ documentId: number }> = ({ documentId }) => {
  const [checks, setChecks] = useState<DocumentCheck[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);

  const load = useCallback(async () => {
    const result = await getDocumentChecks(documentId);

    if (!result.ok) {
      setFailure(toFailure(result));
      setChecks([]);
    } else {
      setFailure(null);
      setChecks(result.data);
    }

    setLoading(false);
  }, [documentId]);

  useEffect(() => {
    setLoading(true);
    void load();
  }, [load]);

  if (loading) return <LoadingSkeleton blocks={2} />;

  return (
    <div className={ui.card}>
      <div className={ui.cardHeader}>
        <h2 className={ui.cardTitle}>Проверка документа</h2>
        <Button variant="secondary" onClick={() => void load()}>
          Обновить
        </Button>
      </div>

      {failure && <ErrorAlert message={failure.message} />}

      <InfoAlert
        message="Запуск проверки появится позже."
        hint="История проверок доступна; новых проверок пока не создаётся."
      />

      {checks.length === 0 ? (
        <EmptyState
          title="Проверок ещё не было"
          hint="Когда документ проверят, здесь появится результат: ошибки и предупреждения по разделам."
        />
      ) : (
        <ul className={styles.checkList}>
          {checks.map((check) => (
            <li key={check.id} className={styles.checkCard}>
              <div className={styles.checkHead}>
                <span>
                  {check.ok ? 'Проверка пройдена' : 'Найдены замечания'} · схема {check.schemaCode}
                </span>
                <span className={styles.timelineMeta}>
                  <span>{formatDateTime(check.checkedAt)}</span>
                  <span>{check.checkedBy || 'автор неизвестен'}</span>
                </span>
              </div>

              <div className={styles.timelineMeta}>
                <span>Ошибок: {check.counts.errors}</span>
                <span>Предупреждений: {check.counts.warnings}</span>
              </div>

              {check.errors.map((issue) => (
                <div key={`${check.id}-${issue.fieldId}-${issue.code}`} className={styles.checkIssue}>
                  <span
                    className={
                      issue.severity.toLowerCase() === 'warning'
                        ? `${styles.checkSeverity} ${styles.checkSeverityWarning}`
                        : styles.checkSeverity
                    }
                  >
                    {issue.severity.toLowerCase() === 'warning' ? 'Предупреждение' : 'Ошибка'}
                  </span>
                  <div>
                    <div>{issue.message}</div>
                    <div className={styles.participantMuted}>
                      Поле: {issue.fieldId} · раздел: {issue.section}
                      {issue.xmlPath ? ` · ${issue.xmlPath}` : ''}
                    </div>
                  </div>
                </div>
              ))}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
};

export default ChecksTab;
