import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  createDocumentVersion,
  getDocumentDetails,
  getDocumentVersions,
  getDocumentVersionSnapshot,
  restoreDocumentVersion,
  type DocumentDetails,
  type DocumentVersionItem,
  type DocumentVersionSnapshot,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import { formatDateTimeRu } from '@/utils/format';
import styles from './DocumentVersionsPage.module.css';

function parseSnapshotEntries(dataJson: string | null): Array<[string, string]> {
  if (!dataJson) return [];
  try {
    const parsed = JSON.parse(dataJson) as Record<string, unknown>;
    return Object.entries(parsed).map(([key, val]) => [
      key,
      typeof val === 'string' ? val : JSON.stringify(val, null, 2),
    ]);
  } catch {
    return [['Содержимое', dataJson]];
  }
}

export const DocumentVersionsPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const user = useDashboardUser();
  const documentId = Number(id);
  const isViewer = Boolean(user && user.role === 'Viewer' && !user.isServiceAdmin);

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [versions, setVersions] = useState<DocumentVersionItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [comment, setComment] = useState('');
  const [saving, setSaving] = useState(false);

  const [previewSnapshot, setPreviewSnapshot] = useState<DocumentVersionSnapshot | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const previewDialogRef = useRef<HTMLDialogElement | null>(null);

  const [pendingRestore, setPendingRestore] = useState<DocumentVersionItem | null>(null);
  const [restoring, setRestoring] = useState(false);
  const restoreDialogRef = useRef<HTMLDialogElement | null>(null);

  useEffect(() => {
    document.title = 'История версий | Memorandum';
  }, []);

  const loadData = useCallback(async () => {
    if (!Number.isInteger(documentId) || documentId <= 0) {
      setError('Некорректный идентификатор документа');
      setLoading(false);
      return;
    }

    setLoading(true);
    setError(null);

    const [detailsRes, versionsRes] = await Promise.all([
      getDocumentDetails(documentId),
      getDocumentVersions(documentId),
    ]);

    if (detailsRes.ok) {
      setDetails(detailsRes.data);
    } else {
      setError(detailsRes.error);
    }

    if (versionsRes.ok) {
      setVersions(versionsRes.data);
    } else if (detailsRes.ok) {
      setError(versionsRes.error);
    }

    setLoading(false);
  }, [documentId]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  useEffect(() => {
    const dialog = previewDialogRef.current;
    if (!dialog) return;
    if ((previewSnapshot || previewLoading) && !dialog.open) {
      dialog.showModal();
    } else if (!previewSnapshot && !previewLoading && dialog.open) {
      dialog.close();
    }
  }, [previewSnapshot, previewLoading]);

  useEffect(() => {
    const dialog = restoreDialogRef.current;
    if (!dialog) return;
    if (pendingRestore && !dialog.open) {
      dialog.showModal();
    } else if (!pendingRestore && dialog.open) {
      dialog.close();
    }
  }, [pendingRestore]);

  const handleCreateVersion = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setError(null);
    setNotice(null);

    const res = await createDocumentVersion(documentId, comment);
    setSaving(false);

    if (!res.ok) {
      setError(res.error);
      return;
    }

    setComment('');
    setNotice(`Сохранена новая версия (ред. ${res.data.number}).`);
    await loadData();
  };

  const handleOpenPreview = async (versionNumber: number) => {
    setError(null);
    setPreviewLoading(true);
    const res = await getDocumentVersionSnapshot(documentId, versionNumber);
    setPreviewLoading(false);

    if (!res.ok) {
      setError(res.error);
      return;
    }
    setPreviewSnapshot(res.data);
  };

  const handleConfirmRestore = async () => {
    if (!pendingRestore) return;
    setRestoring(true);
    setError(null);
    setNotice(null);

    const targetNumber = pendingRestore.number;
    const res = await restoreDocumentVersion(documentId, targetNumber);
    setRestoring(false);
    setPendingRestore(null);

    if (!res.ok) {
      setError(res.error);
      return;
    }

    setDetails(res.data);
    setNotice(`Восстановлена версия ред. ${targetNumber}. Предыдущее состояние сохранено в истории.`);
    await loadData();
  };

  const doc = details?.document;
  const projectDocsUrl = doc ? `/projects/${doc.projectId}/documents` : '/documents';
  const isArchived = doc?.status === 'archived';
  const canMutate = !isArchived && !isViewer;
  const snapshotEntries = previewSnapshot ? parseSnapshotEntries(previewSnapshot.dataJson) : [];

  return (
    <div className={styles.container}>
      <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
        <Link to="/projects" className={styles.breadcrumbLink}>
          Проекты
        </Link>
        <span aria-hidden="true">/</span>
        <Link
          to={projectDocsUrl}
          state={doc ? { projectName: doc.projectName } : undefined}
          className={styles.breadcrumbLink}
        >
          {doc?.projectName || 'Проект'}
        </Link>
        <span aria-hidden="true">/</span>
        <Link to={`/documents/${documentId}/edit`} className={styles.breadcrumbLink}>
          {doc?.title || `Документ #${documentId}`}
        </Link>
      </nav>

      <h1 className={styles.title}>История версий</h1>

      {error && (
        <div role="alert" className={styles.errorBanner}>
          {error}
        </div>
      )}

      {notice && (
        <div role="status" className={styles.noticeBanner}>
          {notice}
        </div>
      )}

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>
                Версия
              </th>
              <th scope="col" className={styles.th}>
                Автор
              </th>
              <th scope="col" className={styles.th}>
                Дата
              </th>
              <th scope="col" className={styles.thActions}>
                <span className={styles.visuallyHidden}>Действия</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  Загрузка истории версий...
                </td>
              </tr>
            ) : versions.length === 0 ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  {isViewer || isArchived
                    ? 'Снимков версий пока нет.'
                    : 'Снимков версий пока нет. Создайте первую версию ниже.'}
                </td>
              </tr>
            ) : (
              versions.map((ver, index) => {
                const isCurrent = index === 0;
                const versionTitle = ver.comment
                  ? `ред. ${ver.number} - ${ver.comment}`
                  : `ред. ${ver.number}`;

                return (
                  <tr key={ver.number} className={styles.tableRow}>
                    <td className={styles.td}>
                      <span className={styles.versionTitle}>{versionTitle}</span>
                    </td>
                    <td className={styles.td}>{ver.createdBy || 'Система'}</td>
                    <td className={styles.tdDate}>{formatDateTimeRu(ver.createdAt)}</td>
                    <td className={styles.tdActions}>
                      {isCurrent ? (
                        <span className={styles.currentBadge}>Текущая</span>
                      ) : (
                        <div className={styles.rowActions}>
                          <button
                            type="button"
                            className={styles.secondaryPillSmall}
                            onClick={() => void handleOpenPreview(ver.number)}
                          >
                            Предпросмотр
                          </button>
                          {!isViewer && (
                            <button
                              type="button"
                              className={styles.secondaryPillSmall}
                              disabled={isArchived}
                              onClick={() => setPendingRestore(ver)}
                            >
                              Выбрать
                            </button>
                          )}
                        </div>
                      )}
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      {/* Карточка «Новая версия» (Figma Page 1) — только для ролей с правами редактирования */}
      {!isViewer && (
        <section className={styles.newVersionCard} aria-labelledby="new-version-title">
          <h2 id="new-version-title" className={styles.cardTitle}>
            Новая версия
          </h2>

          <form onSubmit={handleCreateVersion}>
            <label htmlFor="version-comment-input" className={styles.fieldLabel}>
              Комментарий:
            </label>
            <input
              id="version-comment-input"
              type="text"
              className={styles.textInput}
              placeholder="Введите текст"
              value={comment}
              onChange={(e) => setComment(e.target.value)}
              disabled={!canMutate || saving}
            />

            <div className={styles.cardActions}>
              <button
                type="button"
                className={styles.secondaryPillButton}
                onClick={() => navigate(`/documents/${documentId}/edit`)}
              >
                Сохранить в текущую версию
              </button>
              <button
                type="submit"
                className={styles.primaryPillButton}
                disabled={!canMutate || saving}
              >
                {saving ? 'Сохранение...' : 'Сохранить новую версию'}
              </button>
            </div>
          </form>
        </section>
      )}

      {/* Модалка предпросмотра снимка */}
      <dialog
        ref={previewDialogRef}
        className={styles.snapshotDialog}
        aria-labelledby="snapshot-title"
        onClose={() => setPreviewSnapshot(null)}
      >
        <div className={styles.snapshotHeader}>
          <h2 id="snapshot-title" className={styles.dialogTitle}>
            {previewSnapshot
              ? `Снимок ред. ${previewSnapshot.number}`
              : 'Загрузка снимка...'}
          </h2>
          <button
            type="button"
            autoFocus
            className={styles.secondaryPillSmall}
            onClick={() => setPreviewSnapshot(null)}
          >
            Закрыть
          </button>
        </div>

        {previewLoading ? (
          <p className={styles.dialogText}>Загрузка данных версии...</p>
        ) : snapshotEntries.length === 0 ? (
          <p className={styles.dialogText}>В этом снимке нет сохранённых полей.</p>
        ) : (
          <div className={styles.snapshotBody}>
            {snapshotEntries.map(([key, value]) => (
              <div key={key} className={styles.snapshotRow}>
                <span className={styles.snapshotKey}>{key}</span>
                <pre className={styles.snapshotValue}>{value}</pre>
              </div>
            ))}
          </div>
        )}
      </dialog>

      {/* Модалка подтверждения восстановления */}
      <dialog
        ref={restoreDialogRef}
        className={styles.confirmDialog}
        aria-labelledby="restore-version-title"
        onClose={() => setPendingRestore(null)}
      >
        <h2 id="restore-version-title" className={styles.dialogTitle}>
          Восстановить ред. {pendingRestore?.number}?
        </h2>
        <p className={styles.dialogText}>
          Текущее состояние документа автоматически сохранится в истории перед восстановлением.
        </p>
        <div className={styles.dialogActions}>
          <button
            type="button"
            autoFocus
            className={styles.secondaryPillButton}
            onClick={() => setPendingRestore(null)}
            disabled={restoring}
          >
            Отмена
          </button>
          <button
            type="button"
            className={styles.primaryPillButton}
            onClick={() => void handleConfirmRestore()}
            disabled={restoring}
          >
            {restoring ? 'Восстановление...' : 'Восстановить'}
          </button>
        </div>
      </dialog>
    </div>
  );
};

export default DocumentVersionsPage;
