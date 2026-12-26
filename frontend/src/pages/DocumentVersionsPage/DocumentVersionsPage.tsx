import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  createDocumentVersion,
  getDocumentDetails,
  getDocumentVersions,
  getDocumentVersionSnapshot,
  restoreDocumentVersion,
  updateDocumentVersion,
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
    return Object.entries(parsed)
      .filter(([key]) => !key.startsWith('__'))
      .map(([key, val]) => [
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
  const [updatingCurrent, setUpdatingCurrent] = useState(false);

  const [previewSnapshot, setPreviewSnapshot] = useState<DocumentVersionSnapshot | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const previewDialogRef = useRef<HTMLDialogElement | null>(null);
  const previewReqIdRef = useRef(0);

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

  const currentVersion = useMemo(() => {
    if (versions.length === 0) return null;
    return versions.find((v) => v.isCurrent) ?? versions[0];
  }, [versions]);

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
    const schemaSuffix = res.data.schemaCode ? `, схема ${res.data.schemaCode}` : '';
    setNotice(`Сохранена новая версия (ред. ${res.data.number}${schemaSuffix}).`);
    await loadData();
  };

  const handleUpdateCurrentVersion = async () => {
    if (!currentVersion) return;
    setUpdatingCurrent(true);
    setError(null);
    setNotice(null);

    const res = await updateDocumentVersion(documentId, currentVersion.number, comment);
    setUpdatingCurrent(false);

    if (!res.ok) {
      setError(res.error);
      return;
    }

    setComment('');
    const schemaSuffix = res.data.schemaCode ? `, схема ${res.data.schemaCode}` : '';
    setNotice(`Обновлена текущая версия (ред. ${res.data.number}${schemaSuffix}).`);
    await loadData();
  };

  const handleOpenPreview = async (versionNumber: number) => {
    const reqId = ++previewReqIdRef.current;
    setError(null);
    setPreviewLoading(true);
    const res = await getDocumentVersionSnapshot(documentId, versionNumber);
    if (previewReqIdRef.current !== reqId) return;
    setPreviewLoading(false);

    if (!res.ok) {
      setError(res.error);
      return;
    }
    setPreviewSnapshot(res.data);
  };

  const handleClosePreview = () => {
    previewReqIdRef.current += 1;
    setPreviewLoading(false);
    setPreviewSnapshot(null);
  };

  const handleLoadCurrentVersion = async () => {
    if (!currentVersion) return;
    setRestoring(true);
    setError(null);
    setNotice(null);
    const res = await restoreDocumentVersion(documentId, currentVersion.number);
    setRestoring(false);
    if (!res.ok) {
      setError(res.error);
      return;
    }
    navigate(`/documents/${documentId}/edit`);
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
    const schemaSuffix = res.data.document.schemaCode
      ? ` (схема ${res.data.document.schemaCode})`
      : '';
    setNotice(`Выбрана версия ред. ${targetNumber}${schemaSuffix}.`);
    await loadData();
  };

  const doc = details?.document;
  const projectDocsUrl = doc ? `/projects/${doc.projectId}/documents` : '/documents';
  const isArchived = doc?.status === 'archived';
  const canMutate = !isArchived && !isViewer;
  const busy = saving || updatingCurrent || restoring;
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

      <div
        className={styles.tableWrapper}
        role="region"
        aria-label="Список версий документа"
        tabIndex={0}
      >
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>
                Версия
              </th>
              <th scope="col" className={styles.th}>
                Схема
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
                <td colSpan={5} className={styles.emptyCell}>
                  Загрузка истории версий...
                </td>
              </tr>
            ) : versions.length === 0 ? (
              <tr>
                <td colSpan={5} className={styles.emptyCell}>
                  {isViewer || isArchived
                    ? 'Снимков версий пока нет.'
                    : 'Снимков версий пока нет. Создайте первую версию ниже.'}
                </td>
              </tr>
            ) : (
              versions.map((ver) => {
                const isCurrent = currentVersion?.number === ver.number;
                const versionTitle = ver.comment
                  ? `ред. ${ver.number} - ${ver.comment}`
                  : `ред. ${ver.number}`;
                const schemaLabel = ver.schemaCode || doc?.schemaCode || '—';

                return (
                  <tr key={ver.number} className={styles.tableRow}>
                    <td className={styles.td}>
                      <span className={styles.versionTitle}>{versionTitle}</span>
                    </td>
                    <td className={styles.td}>
                      <span className={styles.schemaBadge}>{schemaLabel}</span>
                    </td>
                    <td className={styles.td}>{ver.createdBy || 'Система'}</td>
                    <td className={styles.tdDate}>
                      {formatDateTimeRu(ver.updatedAt || ver.createdAt)}
                    </td>
                    <td className={styles.tdActions}>
                      <div className={styles.rowActions}>
                        <button
                          type="button"
                          className={styles.secondaryPillSmall}
                          onClick={() => void handleOpenPreview(ver.number)}
                        >
                          Предпросмотр
                        </button>
                        {isCurrent ? (
                          <span className={styles.currentBadge}>Текущая</span>
                        ) : (
                          !isViewer && (
                            <button
                              type="button"
                              className={styles.secondaryPillSmall}
                              disabled={isArchived || busy}
                              onClick={() => setPendingRestore(ver)}
                            >
                              Выбрать
                            </button>
                          )
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      {/* Карточка управления версиями — только для ролей с правами редактирования */}
      {!isViewer && isArchived && (
        <div role="status" className={styles.noticeBanner}>
          Документ находится в архиве: создание, обновление и восстановление версий недоступны.
        </div>
      )}

      {!isViewer && !isArchived && (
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
              name="comment"
              type="text"
              className={styles.textInput}
              placeholder="Введите текст"
              value={comment}
              onChange={(e) => setComment(e.target.value)}
              disabled={!canMutate || busy}
            />

            <div className={styles.cardActions}>
              <button
                type="button"
                className={styles.secondaryPillButton}
                disabled={!canMutate || busy || !currentVersion}
                title={
                  !currentVersion
                    ? 'Сначала сохраните хотя бы одну версию документа'
                    : `Загрузить снимок ред. ${currentVersion.number} в редактор`
                }
                onClick={() => void handleLoadCurrentVersion()}
              >
                {restoring ? 'Загрузка...' : 'Загрузить текущую версию'}
              </button>
              <button
                type="button"
                className={styles.secondaryPillButton}
                disabled={!canMutate || busy || !currentVersion}
                title={
                  !currentVersion
                    ? 'Сначала сохраните хотя бы одну версию документа'
                    : `Перезаписать ред. ${currentVersion.number} текущим содержимым редактора`
                }
                onClick={() => void handleUpdateCurrentVersion()}
              >
                {updatingCurrent ? 'Обновление...' : 'Обновить текущую версию'}
              </button>
              <button
                type="submit"
                className={styles.primaryPillButton}
                disabled={!canMutate || busy}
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
        onClose={handleClosePreview}
      >
        <div className={styles.snapshotHeader}>
          <h2 id="snapshot-title" className={styles.dialogTitle}>
            {previewSnapshot
              ? `Снимок ред. ${previewSnapshot.number}${
                  previewSnapshot.schemaCode ? ` · схема ${previewSnapshot.schemaCode}` : ''
                }`
              : 'Загрузка снимка...'}
          </h2>
          <button
            type="button"
            autoFocus
            className={styles.secondaryPillSmall}
            onClick={handleClosePreview}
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

      {/* Модалка подтверждения переключения на версию */}
      <dialog
        ref={restoreDialogRef}
        className={styles.confirmDialog}
        aria-labelledby="restore-version-title"
        onClose={() => setPendingRestore(null)}
      >
        <h2 id="restore-version-title" className={styles.dialogTitle}>
          Выбрать ред. {pendingRestore?.number}?
        </h2>
        <p className={styles.dialogText}>
          В редактор будет загружено содержимое версии ред. {pendingRestore?.number}
          {pendingRestore?.schemaCode ? ` (схема ${pendingRestore.schemaCode})` : ''}. Новая
          запись в истории при этом не создаётся.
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
            {restoring ? 'Переключение...' : 'Выбрать'}
          </button>
        </div>
      </dialog>
    </div>
  );
};

export default DocumentVersionsPage;
