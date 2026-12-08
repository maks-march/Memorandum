// frontend/src/pages/DocumentPage/VersionsTab.tsx
//
// Версии документа: таймлайн снапшотов, просмотр версии в режиме чтения,
// ручной снапшот и восстановление. Восстановление всегда снимает автоснапшот
// текущего содержимого — сервер об этом предупреждает и мы предупреждаем тоже.

import React, { useCallback, useEffect, useState } from 'react';
import {
  createDocumentVersion,
  getDocumentVersion,
  getDocumentVersions,
  restoreDocumentVersion,
  type DocumentDetails,
  type DocumentVersion,
  type DocumentVersionDetails,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  Field,
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import styles from './DocumentPage.module.css';

type VersionsTabProps = {
  documentId: number;
  readOnly: boolean;
  /** Восстановление возвращает карточку целиком — экран её принимает. */
  onRestored: (details: DocumentDetails) => void;
};

export const VersionsTab: React.FC<VersionsTabProps> = ({ documentId, readOnly, onRestored }) => {
  const [versions, setVersions] = useState<DocumentVersion[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  const [comment, setComment] = useState('');
  const [creating, setCreating] = useState(false);

  const [openedVersion, setOpenedVersion] = useState<DocumentVersionDetails | null>(null);
  const [viewFailure, setViewFailure] = useState<Failure | null>(null);

  const [restoreTarget, setRestoreTarget] = useState<DocumentVersion | null>(null);
  const [restoring, setRestoring] = useState(false);

  const load = useCallback(async () => {
    const result = await getDocumentVersions(documentId);

    if (!result.ok) {
      setFailure(toFailure(result));
      setVersions([]);
    } else {
      setFailure(null);
      setVersions(result.data);
    }

    setLoading(false);
  }, [documentId]);

  useEffect(() => {
    setLoading(true);
    void load();
  }, [load]);

  useEffect(() => {
    if (!saved) return;
    const timeoutId = setTimeout(() => setSaved(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [saved]);

  const handleCreate = async () => {
    setCreating(true);
    const result = await createDocumentVersion(documentId, comment);
    setCreating(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setComment('');
    setSaved(`Создана версия ${result.data.number}`);
    await load();
  };

  const handleOpen = async (version: DocumentVersion) => {
    setViewFailure(null);

    const result = await getDocumentVersion(documentId, version.number);

    if (!result.ok) {
      setViewFailure(toFailure(result));
      return;
    }

    setOpenedVersion(result.data);
  };

  const handleRestore = async () => {
    if (!restoreTarget) return;

    setRestoring(true);
    const result = await restoreDocumentVersion(documentId, restoreTarget.number);
    setRestoring(false);
    setRestoreTarget(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setOpenedVersion(null);
    setSaved(`Восстановлена версия ${restoreTarget.number}`);
    onRestored(result.data);
    await load();
  };

  if (loading) return <LoadingSkeleton blocks={2} />;

  return (
    <div className={ui.card}>
      <div className={ui.cardHeader}>
        <h2 className={ui.cardTitle}>Версии документа</h2>
        <Button variant="secondary" onClick={() => void load()}>
          Обновить
        </Button>
      </div>

      {saved && <SuccessAlert message={saved} />}
      {failure && <ErrorAlert message={failure.message} />}

      {!readOnly && (
        <div className={styles.snapshotForm}>
          <Field
            label="Комментарий к новой версии"
            hint="Необязательно. Снапшот сохраняет текущее содержимое всех разделов."
          >
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={comment}
                onChange={(event) => setComment(event.target.value)}
                placeholder="Перед отправкой на проверку"
              />
            )}
          </Field>
          <Button onClick={() => void handleCreate()} disabled={creating}>
            {creating ? 'Сохранение…' : 'Сохранить версию'}
          </Button>
        </div>
      )}

      {readOnly && <InfoAlert message="Документ в архиве: новые версии не создаются." />}

      {viewFailure && <ErrorAlert message={viewFailure.message} />}

      {openedVersion && (
        <div className={styles.versionViewer}>
          <div className={ui.cardHeader}>
            <h3 className={ui.cardTitle}>Версия {openedVersion.number} — режим чтения</h3>
            <Button variant="ghost" onClick={() => setOpenedVersion(null)}>
              Закрыть
            </Button>
          </div>
          <div className={styles.versionMeta}>
            <span>{formatDateTime(openedVersion.createdAt)}</span>
            <span>{openedVersion.createdBy || 'Автор неизвестен'}</span>
            <span>{openedVersion.isAuto ? 'автосохранение' : 'ручная версия'}</span>
            <span>{openedVersion.status}</span>
          </div>
          {openedVersion.comment && <p className={styles.timelineComment}>{openedVersion.comment}</p>}
          <pre className={styles.versionJson}>{openedVersion.dataJson || 'Содержимое пусто'}</pre>
          {!readOnly && (
            <div className={styles.versionActions}>
              <Button onClick={() => setRestoreTarget(openedVersion)}>
                Восстановить эту версию
              </Button>
            </div>
          )}
        </div>
      )}

      {versions.length === 0 ? (
        <EmptyState
          title="Версий пока нет"
          hint="Сохраните версию перед крупными правками — к ней можно будет вернуться."
        />
      ) : (
        <ol className={styles.timeline}>
          {versions.map((version) => (
            <li key={version.number} className={styles.timelineItem}>
              <span className={styles.timelineMarker}>{version.number}</span>
              <div className={styles.timelineBody}>
                <div className={styles.timelineTop}>
                  <span>Версия {version.number}</span>
                  <span className={styles.timelineMeta}>
                    {version.isAuto ? 'автосохранение' : 'ручная'}
                  </span>
                </div>
                <div className={styles.timelineMeta}>
                  <span>{formatDateTime(version.createdAt)}</span>
                  <span>{version.createdBy || 'Автор неизвестен'}</span>
                  <span>статус на момент снапшота: {version.status}</span>
                </div>
                {version.comment && <p className={styles.timelineComment}>{version.comment}</p>}
                <div className={styles.versionActions}>
                  <Button variant="secondary" onClick={() => void handleOpen(version)}>
                    Посмотреть
                  </Button>
                  {!readOnly && (
                    <Button variant="ghost" onClick={() => setRestoreTarget(version)}>
                      Восстановить
                    </Button>
                  )}
                </div>
              </div>
            </li>
          ))}
        </ol>
      )}

      <ConfirmDialog
        open={restoreTarget !== null}
        title={`Восстановить версию ${restoreTarget?.number ?? ''}?`}
        text="Текущее состояние будет сохранено как новая версия, поэтому последние правки не пропадут. После восстановления документ вернётся в состояние выбранной версии."
        confirmLabel="Восстановить"
        busy={restoring}
        onConfirm={() => void handleRestore()}
        onCancel={() => setRestoreTarget(null)}
      />
    </div>
  );
};

export default VersionsTab;
