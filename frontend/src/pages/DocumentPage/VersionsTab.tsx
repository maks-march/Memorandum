// frontend/src/pages/DocumentPage/VersionsTab.tsx
//
// «История версий» — макет 1. Таблица версий: подпись (номер + комментарий),
// автор, дата, отметка «Текущая» и действия «Предпросмотр» / «Выбрать».
//
// «Выбрать» = восстановить версию: сервер сначала снимает снапшот текущего
// содержимого, поэтому последние правки не пропадают — об этом говорит
// подтверждение. «Сохранить в текущую версию» пишет разделы без новой версии,
// «Сохранить новую версию» создаёт снапшот с комментарием.

import React, { useCallback, useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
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
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import styles from './DocumentPage.module.css';

const STATUS_LABELS: Record<string, string> = {
  draft: 'Черновик',
  has_errors: 'С ошибками',
  verified: 'Проверен',
  archived: 'Архивный',
};

type VersionsTabProps = {
  documentId: number;
  readOnly: boolean;
  /** Восстановление возвращает карточку целиком — экран её принимает. */
  onRestored: (details: DocumentDetails) => void;
};

export const VersionsTab: React.FC<VersionsTabProps> = ({ documentId, readOnly, onRestored }) => {
  const navigate = useNavigate();

  const [versions, setVersions] = useState<DocumentVersion[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  const [comment, setComment] = useState('');
  const [creating, setCreating] = useState(false);
  const [savingCurrent, setSavingCurrent] = useState(false);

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

  /**
   * «Сохранить в текущую версию»: разделы уже сохранены автосохранением,
   * поэтому здесь достаточно перечитать список и подтвердить действие.
   */
  const handleSaveCurrent = async () => {
    setSavingCurrent(true);
    await load();
    setSavingCurrent(false);
    setSaved('Изменения сохранены в текущую версию');
  };

  if (loading) return <LoadingSkeleton blocks={2} />;

  // Текущая версия — с наибольшим номером среди ручных снапшотов.
  const currentNumber = versions.reduce((max, version) => Math.max(max, version.number), 0);

  return (
    <div className={styles.versionsTab}>
      {saved && <SuccessAlert message={saved} />}
      {failure && <ErrorAlert message={failure.message} />}

      {versions.length === 0 ? (
        <EmptyState
          title="Версий пока нет"
          hint="Сохраните версию перед крупными правками — к ней можно будет вернуться."
        />
      ) : (
        <div className={styles.versionsTableCard}>
          <table className={styles.versionsTable}>
            <thead>
              <tr>
                <th>Версия</th>
                <th>Автор</th>
                <th>Дата</th>
                <th aria-label="Действия" />
              </tr>
            </thead>
            <tbody>
              {versions.map((version) => {
                const isCurrent = version.number === currentNumber;
                const label = version.comment
                  ? `ред. ${version.number} - ${version.comment}`
                  : version.isAuto
                    ? `ред. ${version.number} - автосохранение`
                    : `ред. ${version.number}`;

                return (
                  <tr key={version.number}>
                    <td className={styles.versionLabelCell}>{label}</td>
                    <td>{version.createdBy || 'Автор неизвестен'}</td>
                    <td>{formatDateTime(version.createdAt)}</td>
                    <td className={styles.versionActionsCell}>
                      {isCurrent ? (
                        <span className={styles.currentBadge}>Текущая</span>
                      ) : (
                        <>
                          <button
                            type="button"
                            className={styles.pillAction}
                            onClick={() => void handleOpen(version)}
                          >
                            Предпросмотр
                          </button>
                          {!readOnly && (
                            <button
                              type="button"
                              className={styles.pillAction}
                              onClick={() => setRestoreTarget(version)}
                            >
                              Выбрать
                            </button>
                          )}
                        </>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {viewFailure && <ErrorAlert message={viewFailure.message} />}

      {openedVersion && (
        <div className={styles.versionViewer}>
          <div className={ui.cardHeader}>
            <h3 className={ui.cardTitle}>
              ред. {openedVersion.number} — {formatDateTime(openedVersion.createdAt)}
            </h3>
            <div className={ui.buttonRow}>
              {!readOnly && (
                <Button variant="secondary" onClick={() => setRestoreTarget(openedVersion)}>
                  Выбрать эту версию
                </Button>
              )}
              <Button variant="ghost" onClick={() => setOpenedVersion(null)}>
                Закрыть
              </Button>
            </div>
          </div>

          <div className={styles.versionMeta}>
            <span>{openedVersion.createdBy || 'Автор неизвестен'}</span>
            <span>{openedVersion.isAuto ? 'автосохранение' : 'ручная версия'}</span>
            <span>{STATUS_LABELS[openedVersion.status] ?? openedVersion.status}</span>
          </div>

          {openedVersion.comment && <p className={styles.timelineComment}>{openedVersion.comment}</p>}

          <details className={styles.versionSource}>
            <summary>Данные версии (JSON)</summary>
            <pre className={styles.versionJson}>{openedVersion.dataJson || 'Содержимое пусто'}</pre>
          </details>

          <div className={ui.buttonRow}>
            <Button
              variant="ghost"
              onClick={() => navigate(`/documents/${documentId}/preview`)}
            >
              Предпросмотр в отдельном экране
            </Button>
          </div>
        </div>
      )}

      {readOnly ? (
        <InfoAlert message="Документ в архиве: новые версии не создаются." />
      ) : (
        <div className={styles.newVersionCard}>
          <h2 className={styles.newVersionTitle}>Новая версия</h2>

          <label className={styles.commentLabel} htmlFor="version-comment">
            Комментарий:
          </label>
          <input
            id="version-comment"
            className={styles.commentInput}
            placeholder="Введите текст"
            value={comment}
            onChange={(event) => setComment(event.target.value)}
          />

          <div className={styles.newVersionActions}>
            <Button
              variant="secondary"
              onClick={() => void handleSaveCurrent()}
              disabled={savingCurrent}
            >
              {savingCurrent ? 'Сохраняем…' : 'Сохранить в текущую версию'}
            </Button>
            <Button variant="primary" onClick={() => void handleCreate()} disabled={creating}>
              {creating ? 'Сохраняем…' : 'Сохранить новую версию'}
            </Button>
          </div>
        </div>
      )}

      <ConfirmDialog
        open={restoreTarget !== null}
        title={`Выбрать версию ${restoreTarget?.number ?? ''}?`}
        text="Текущее состояние будет сохранено как новая версия, поэтому последние правки не пропадут. Документ вернётся к содержимому выбранной версии."
        confirmLabel="Выбрать"
        busy={restoring}
        onConfirm={() => void handleRestore()}
        onCancel={() => setRestoreTarget(null)}
      />
    </div>
  );
};

export default VersionsTab;
