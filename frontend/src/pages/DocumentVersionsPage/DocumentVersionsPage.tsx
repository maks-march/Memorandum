import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  createDocumentVersion,
  getDocumentDetails,
  getDocumentVersions,
  getDocumentVersionSnapshot,
  getFormManifest,
  restoreDocumentVersion,
  updateDocumentVersion,
  type DocumentDetails,
  type DocumentVersionItem,
  type DocumentVersionSnapshot,
  type FormManifest,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import {
  humanizeGroupSegment,
  normalizeXmlPath,
} from '@/pages/DocumentEditorPage/editorData';
import { formatDateTimeRu } from '@/utils/format';
import styles from './DocumentVersionsPage.module.css';

function flattenSnapshotObject(
  node: unknown,
  pathPrefix: string[],
  out: Array<{ path: string[]; value: string }>
): void {
  if (node === null || node === undefined) return;
  if (typeof node === 'string') {
    const trimmed = node.trim();
    if (trimmed) out.push({ path: pathPrefix, value: trimmed });
    return;
  }
  if (typeof node === 'number' || typeof node === 'boolean') {
    out.push({ path: pathPrefix, value: typeof node === 'boolean' ? (node ? 'Да' : 'Нет') : String(node) });
    return;
  }
  if (Array.isArray(node)) {
    if (node.every((item) => item === null || typeof item !== 'object')) {
      const joined = node
        .map((item) => (typeof item === 'boolean' ? (item ? 'Да' : 'Нет') : String(item ?? '')))
        .filter(Boolean)
        .join(', ');
      if (joined) out.push({ path: pathPrefix, value: joined });
      return;
    }
    node.forEach((item, idx) => {
      const nextPrefix =
        pathPrefix.length > 0
          ? [...pathPrefix.slice(0, -1), `${pathPrefix[pathPrefix.length - 1]} #${idx + 1}`]
          : [`#${idx + 1}`];
      flattenSnapshotObject(item, nextPrefix, out);
    });
    return;
  }
  if (typeof node === 'object') {
    for (const [key, val] of Object.entries(node as Record<string, unknown>)) {
      if (key.startsWith('__')) continue;
      flattenSnapshotObject(val, [...pathPrefix, key], out);
    }
  }
}

interface SnapshotEntry {
  id: string;
  label: string;
  value: string;
}

function parseSnapshotEntries(
  dataJson: string | null,
  manifest: FormManifest | null
): SnapshotEntry[] {
  if (!dataJson) return [];
  try {
    const parsed = JSON.parse(dataJson) as Record<string, unknown>;
    const labelByKey = new Map<string, string>();
    const sectionTitles = new Map<string, string>();
    if (manifest) {
      manifest.sections.forEach((s) => sectionTitles.set(s.code.toLowerCase(), s.title));
      manifest.fields.forEach((f) => {
        labelByKey.set(f.fieldId.toLowerCase(), f.label);
        if (f.xmlPath) {
          const norm = normalizeXmlPath(f.xmlPath)
            .split('/')
            .filter(Boolean)
            .join('.')
            .toLowerCase();
          if (norm) labelByKey.set(norm, f.label);
          const withoutRoot = norm.includes('.') ? norm.slice(norm.indexOf('.') + 1) : norm;
          if (withoutRoot) labelByKey.set(withoutRoot, f.label);
        }
      });
    }

    const flat: Array<{ path: string[]; value: string }> = [];
    for (const [secKey, secVal] of Object.entries(parsed)) {
      if (secKey.startsWith('__')) continue;
      flattenSnapshotObject(secVal, [secKey], flat);
    }

    const rawEntries = flat.map(({ path, value }, idx) => {
      const cleanPath = path.map((seg) => seg.replace(/\s+#\d+$/, ''));
      const fullKey = cleanPath.join('.').toLowerCase();
      const withoutSec = cleanPath.slice(1).join('.').toLowerCase();
      const withoutSecAndRoot = cleanPath.slice(2).join('.').toLowerCase();
      const directLabel =
        labelByKey.get(fullKey) ||
        labelByKey.get(withoutSec) ||
        labelByKey.get(withoutSecAndRoot);

      const parentSeg = path.length >= 2 ? path[path.length - 2] : '';
      const parentMatch = parentSeg.match(/^(.+?)\s+(#\d+)$/);
      const parentLabel = parentSeg
        ? parentMatch
          ? `${humanizeGroupSegment(parentMatch[1])} ${parentMatch[2]}`
          : sectionTitles.get(parentSeg.toLowerCase()) || humanizeGroupSegment(parentSeg)
        : '';

      let baseLabel: string;
      if (directLabel) {
        const indexTag = path.find((seg) => /#\d+$/.test(seg));
        const idxMatch = indexTag?.match(/(#\d+)$/);
        baseLabel = idxMatch ? `${directLabel} (${idxMatch[1]})` : directLabel;
      } else {
        baseLabel = path
          .map((seg, i) => {
            if (i === 0) return sectionTitles.get(seg.toLowerCase()) || humanizeGroupSegment(seg);
            const m = seg.match(/^(.+?)\s+(#\d+)$/);
            if (m) return `${humanizeGroupSegment(m[1])} ${m[2]}`;
            return humanizeGroupSegment(seg);
          })
          .join(' › ');
      }

      return {
        id: `${path.join('.')}-${idx}`,
        baseLabel,
        parentLabel,
        value,
      };
    });

    const labelCounts = new Map<string, number>();
    rawEntries.forEach((e) => labelCounts.set(e.baseLabel, (labelCounts.get(e.baseLabel) ?? 0) + 1));

    return rawEntries.map((e) => ({
      id: e.id,
      label:
        (labelCounts.get(e.baseLabel) ?? 0) > 1 && e.parentLabel
          ? `${e.parentLabel} › ${e.baseLabel}`
          : e.baseLabel,
      value: e.value,
    }));
  } catch {
    return [{ id: 'raw-0', label: 'Содержимое', value: dataJson }];
  }
}

export const DocumentVersionsPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const user = useDashboardUser();
  const documentId = Number(id);
  const isViewer = Boolean(user && user.role !== 'OrgAdmin' && user.role !== 'Editor');

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [manifest, setManifest] = useState<FormManifest | null>(null);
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
  const loadReqIdRef = useRef(0);

  const [pendingRestore, setPendingRestore] = useState<DocumentVersionItem | null>(null);
  const [restoring, setRestoring] = useState(false);
  const restoreDialogRef = useRef<HTMLDialogElement | null>(null);

  useEffect(() => {
    document.title = 'История версий | Memorandum';
  }, []);

  const loadData = useCallback(async () => {
    const reqId = ++loadReqIdRef.current;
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
    if (loadReqIdRef.current !== reqId) return;

    if (detailsRes.ok) {
      setDetails(detailsRes.data);
      const manifestRes = await getFormManifest(
        detailsRes.data.document.schemaCode,
        detailsRes.data.document.kind
      );
      if (loadReqIdRef.current === reqId && manifestRes.ok) {
        setManifest(manifestRes.data);
      }
    } else {
      setError(detailsRes.error);
    }

    if (versionsRes.ok) {
      setVersions(versionsRes.data);
    } else if (detailsRes.ok) {
      setError(versionsRes.error);
    }

    if (loadReqIdRef.current === reqId) {
      setLoading(false);
    }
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
    if (saving || updatingCurrent || restoring) return;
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
    if (!currentVersion || saving || updatingCurrent || restoring) return;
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
  const isArchived = doc?.status === 'archived' || Boolean(details?.projectIsArchived);
  const canMutate = !isArchived && !isViewer;
  const busy = saving || updatingCurrent || restoring;
  const snapshotEntries = useMemo(
    () => (previewSnapshot ? parseSnapshotEntries(previewSnapshot.dataJson, manifest) : []),
    [previewSnapshot, manifest]
  );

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
            {snapshotEntries.map((entry) => (
              <div key={entry.id} className={styles.snapshotRow}>
                <span className={styles.snapshotKey}>{entry.label}</span>
                <pre className={styles.snapshotValue}>{entry.value}</pre>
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
