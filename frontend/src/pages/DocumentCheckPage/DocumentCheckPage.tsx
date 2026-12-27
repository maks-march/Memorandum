import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  generateAndDownloadXml,
  getDocumentChecks,
  getDocumentDetails,
  getFormManifest,
  validateDocument,
  type DocumentDetails,
  type FormManifest,
  type ValidationResult,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import {
  humanizeGroupSegment,
  humanizeXmlPath,
  normalizeXmlPath,
} from '@/pages/DocumentEditorPage/editorData';
import styles from './DocumentCheckPage.module.css';

export const DocumentCheckPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const [searchParams, setSearchParams] = useSearchParams();
  const navigate = useNavigate();
  const user = useDashboardUser();
  const documentId = Number(id);
  const isViewer = Boolean(user && user.role !== 'OrgAdmin' && user.role !== 'Editor');

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [manifest, setManifest] = useState<FormManifest | null>(null);
  const [check, setCheck] = useState<ValidationResult | null>(null);
  const [loading, setLoading] = useState(true);
  const [validating, setValidating] = useState(false);
  const [downloading, setDownloading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const activeDocIdRef = useRef(documentId);
  activeDocIdRef.current = documentId;

  // Фиксируем ?run=1 через ref, чтобы очистка URL (setSearchParams) не перезапускала загрузку и не гонялась с validateDocument.
  const runParamRef = useRef(searchParams.get('run') === '1');
  useEffect(() => {
    if (searchParams.get('run') === '1') {
      runParamRef.current = true;
    }
  }, [searchParams]);

  useEffect(() => {
    document.title = 'Проверка документа | Memorandum';
  }, []);

  const runValidation = useCallback(async () => {
    if (!Number.isInteger(documentId) || documentId <= 0) return;
    const reqDocId = documentId;
    setValidating(true);
    setError(null);

    const res = await validateDocument(documentId, {
      contours: ['fields', 'rules', 'xsd'],
      force: true,
    });
    if (activeDocIdRef.current !== reqDocId) return;
    setValidating(false);

    if (!res.ok) {
      setError(res.error);
      return;
    }

    setCheck(res.data);
    const refreshed = await getDocumentDetails(documentId);
    if (activeDocIdRef.current !== reqDocId) return;
    if (refreshed.ok) {
      setDetails(refreshed.data);
    }
  }, [documentId]);

  useEffect(() => {
    let active = true;
    setCheck(null);
    setDetails(null);
    setManifest(null);
    if (!Number.isInteger(documentId) || documentId <= 0) {
      setError('Некорректный идентификатор документа');
      setLoading(false);
      return;
    }

    const shouldRunNow = runParamRef.current;
    runParamRef.current = false;

    (async () => {
      setLoading(true);
      setError(null);

      const detailsRes = await getDocumentDetails(documentId);
      if (!active) return;

      if (!detailsRes.ok) {
        setError(detailsRes.error);
        setLoading(false);
        return;
      }

      setDetails(detailsRes.data);

      const [manifestRes, checksRes] = await Promise.all([
        getFormManifest(detailsRes.data.document.schemaCode, detailsRes.data.document.kind),
        shouldRunNow ? Promise.resolve(null) : getDocumentChecks(documentId),
      ]);
      if (!active) return;

      if (manifestRes.ok) {
        setManifest(manifestRes.data);
      }

      const isArchived =
        detailsRes.data.document.status === 'archived' || Boolean(detailsRes.data.projectIsArchived);
      const canRunCheck = !isViewer && !isArchived;

      if (shouldRunNow) {
        setSearchParams({}, { replace: true });
        setLoading(false);
        if (canRunCheck) {
          await runValidation();
        }
        return;
      }

      if (checksRes && checksRes.ok && checksRes.data.length > 0) {
        setCheck(checksRes.data[0]);
        setLoading(false);
      } else {
        setLoading(false);
        if (canRunCheck) {
          await runValidation();
        }
      }
    })();

    return () => {
      active = false;
    };
  }, [documentId, isViewer, runValidation, setSearchParams]);

  const sectionTitleMap = useMemo(() => {
    const map = new Map<string, string>();
    details?.sections.forEach((s) => map.set(s.code.toLowerCase(), s.title));
    manifest?.sections.forEach((s) => map.set(s.code.toLowerCase(), s.title));
    return map;
  }, [details, manifest]);

  const fieldLabelMap = useMemo(() => {
    const map = new Map<string, string>();
    manifest?.fields.forEach((f) => {
      map.set(f.fieldId, f.label);
      map.set(f.fieldId.toLowerCase(), f.label);
      if (f.xmlPath) {
        map.set(f.xmlPath, f.label);
        map.set(normalizeXmlPath(f.xmlPath).toLowerCase(), f.label);
      }
    });
    return map;
  }, [manifest]);

  const handleDownloadXml = async () => {
    if (!details) return;
    setDownloading(true);
    setError(null);
    const safeName = `${details.document.title || 'zapiska'}.xml`.replace(/[\\/:*?"<>|]+/g, '_');
    const res = await generateAndDownloadXml(documentId, safeName, {
      skipBuild: isViewer || Boolean(details.projectIsArchived),
    });
    setDownloading(false);
    if (!res.ok) {
      setError(res.error);
    }
  };

  const doc = details?.document;
  const projectDocsUrl = doc ? `/projects/${doc.projectId}/documents` : '/documents';
  const isArchived = doc?.status === 'archived' || Boolean(details?.projectIsArchived);
  const canValidate = !isViewer && !isArchived;
  const errorsList = check?.errors ?? [];
  const blockingErrorsCount = errorsList.filter((e) => e.severity !== 'Warning').length;
  const hasErrors = check ? !check.ok : false;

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

      <div className={styles.headerRow}>
        <h1 className={styles.title}>Проверка документа</h1>
        {canValidate && (
          <button
            type="button"
            className={styles.primaryPillButton}
            onClick={() => void runValidation()}
            disabled={loading || validating}
          >
            {validating ? 'Проверка...' : 'Проверить повторно'}
          </button>
        )}
      </div>

      {error && (
        <div role="alert" className={styles.errorBanner}>
          {error}
        </div>
      )}

      {loading || (validating && !check) ? (
        <p className={styles.loadingText}>Выполняется проверка документа...</p>
      ) : check && !hasErrors ? (
        <div>
          <div className={styles.successBlock} role="status">
            <p className={styles.successTitle}>Ошибок не обнаружено!</p>
            <p className={styles.successSubtitle}>
              {details?.canDownloadXml
                ? 'Вы можете скачать XML файл по кнопке ниже.'
                : 'Документ изменялся после последней проверки. Нажмите «Проверить повторно», чтобы разблокировать скачивание XML.'}
            </p>

            <div className={styles.successActions}>
              <button
                type="button"
                className={styles.primaryPillButton}
                onClick={() => void handleDownloadXml()}
                disabled={downloading || !details?.canDownloadXml}
                title={
                  !details?.canDownloadXml
                    ? 'Выполните повторную проверку, чтобы подтвердить актуальное содержимое'
                    : undefined
                }
              >
                {downloading ? 'Подготовка...' : 'Скачать XML'}
              </button>
              <Link
                to={`/documents/${documentId}/preview`}
                className={styles.secondaryPillButton}
              >
                Предварительный просмотр
              </Link>
            </div>
          </div>

          {errorsList.length > 0 && (
            <div className={styles.tableWrapper}>
              <table className={styles.table}>
                <thead>
                  <tr className={styles.tableHeadRow}>
                    <th scope="col" className={styles.th}>
                      Раздел
                    </th>
                    <th scope="col" className={styles.th}>
                      Поле
                    </th>
                    <th scope="col" className={styles.th}>
                      Предупреждение
                    </th>
                    <th scope="col" className={styles.thAction}>
                      Действие
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {errorsList.map((item, idx) => {
                    const normalizedPath = normalizeXmlPath(item.xmlPath);
                    const matchedFieldByPath = normalizedPath
                      ? manifest?.fields.find(
                          (f) =>
                            normalizeXmlPath(f.xmlPath).toLowerCase() === normalizedPath.toLowerCase() ||
                            normalizeXmlPath(f.xmlPath).toLowerCase().startsWith(`${normalizedPath.toLowerCase()}/`)
                        )
                      : undefined;
                    const effectiveSection = item.section || matchedFieldByPath?.section || '';
                    const fieldTitle =
                      fieldLabelMap.get(item.fieldId) ||
                      fieldLabelMap.get(item.fieldId.toLowerCase()) ||
                      fieldLabelMap.get(item.xmlPath) ||
                      fieldLabelMap.get(normalizedPath.toLowerCase()) ||
                      humanizeXmlPath(item.xmlPath) ||
                      item.fieldId ||
                      item.xmlPath ||
                      '—';
                    const xmlSegments = normalizedPath.split('/').filter(Boolean);
                    const singleSectionSchema = (manifest?.sections.length ?? 0) === 1;
                    const groupCandidate =
                      singleSectionSchema && xmlSegments.length >= 3
                        ? humanizeGroupSegment(xmlSegments[1])
                        : '';
                    const groupFallback =
                      groupCandidate && groupCandidate.toLowerCase() !== fieldTitle.toLowerCase()
                        ? groupCandidate
                        : '';
                    const sectionTitle =
                      groupFallback ||
                      sectionTitleMap.get(effectiveSection.toLowerCase()) ||
                      effectiveSection ||
                      'Документ';
                    const targetParams = new URLSearchParams();
                    if (effectiveSection) targetParams.set('section', effectiveSection);
                    if (item.fieldId) targetParams.set('field', item.fieldId);
                    if (item.xmlPath) targetParams.set('xmlPath', item.xmlPath);

                    return (
                      <tr
                        key={`warn-${item.section}-${item.fieldId}-${item.xmlPath}-${idx}`}
                        className={styles.tableRow}
                      >
                        <td className={styles.td}>{sectionTitle}</td>
                        <td className={styles.td}>{fieldTitle}</td>
                        <td className={styles.td}>{item.message}</td>
                        <td className={styles.tdAction}>
                          <button
                            type="button"
                            className={styles.goButton}
                            onClick={() => {
                              const qs = targetParams.toString();
                              navigate(
                                qs
                                  ? `/documents/${documentId}/edit?${qs}`
                                  : `/documents/${documentId}/edit`
                              );
                            }}
                          >
                            Перейти
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </div>
      ) : check ? (
        <div>
          <div className={styles.errorSummary} role="status">
            <p className={styles.errorSummaryTitle}>
              Обнаружено ошибок: {blockingErrorsCount > 0 ? blockingErrorsCount : errorsList.length}.
            </p>
            <p className={styles.errorSummarySubtitle}>
              Ознакомьтесь с ними в таблице ниже и исправьте, чтобы иметь возможность
              экспортировать XML файл.
            </p>
          </div>

          <div className={styles.tableWrapper}>
            <table className={styles.table}>
              <thead>
                <tr className={styles.tableHeadRow}>
                  <th scope="col" className={styles.th}>
                    Раздел
                  </th>
                  <th scope="col" className={styles.th}>
                    Поле
                  </th>
                  <th scope="col" className={styles.th}>
                    Ошибка
                  </th>
                  <th scope="col" className={styles.thAction}>
                    Действие
                  </th>
                </tr>
              </thead>
              <tbody>
                {errorsList.map((item, idx) => {
                  const normalizedPath = normalizeXmlPath(item.xmlPath);
                  const matchedFieldByPath = normalizedPath
                    ? manifest?.fields.find(
                        (f) =>
                          normalizeXmlPath(f.xmlPath).toLowerCase() === normalizedPath.toLowerCase() ||
                          normalizeXmlPath(f.xmlPath).toLowerCase().startsWith(`${normalizedPath.toLowerCase()}/`)
                      )
                    : undefined;
                  const effectiveSection = item.section || matchedFieldByPath?.section || '';
                  const fieldTitle =
                    fieldLabelMap.get(item.fieldId) ||
                    fieldLabelMap.get(item.fieldId.toLowerCase()) ||
                    fieldLabelMap.get(item.xmlPath) ||
                    fieldLabelMap.get(normalizedPath.toLowerCase()) ||
                    humanizeXmlPath(item.xmlPath) ||
                    item.fieldId ||
                    item.xmlPath ||
                    '—';
                  const xmlSegments = normalizedPath.split('/').filter(Boolean);
                  const singleSectionSchema = (manifest?.sections.length ?? 0) === 1;
                  const groupCandidate =
                    singleSectionSchema && xmlSegments.length >= 3
                      ? humanizeGroupSegment(xmlSegments[1])
                      : '';
                  const groupFallback =
                    groupCandidate && groupCandidate.toLowerCase() !== fieldTitle.toLowerCase()
                      ? groupCandidate
                      : '';
                  const sectionTitle =
                    groupFallback ||
                    sectionTitleMap.get(effectiveSection.toLowerCase()) ||
                    effectiveSection ||
                    'Документ';

                  const targetParams = new URLSearchParams();
                  if (effectiveSection) targetParams.set('section', effectiveSection);
                  if (item.fieldId) targetParams.set('field', item.fieldId);
                  if (item.xmlPath) targetParams.set('xmlPath', item.xmlPath);

                  return (
                    <tr
                      key={`${item.section}-${item.fieldId}-${item.xmlPath}-${item.code}-${idx}`}
                      className={styles.tableRow}
                    >
                      <td className={styles.td}>{sectionTitle}</td>
                      <td className={styles.td}>{fieldTitle}</td>
                      <td className={styles.td}>{item.message}</td>
                      <td className={styles.tdAction}>
                        <button
                          type="button"
                          className={styles.goButton}
                          onClick={() => {
                            const qs = targetParams.toString();
                            navigate(
                              qs
                                ? `/documents/${documentId}/edit?${qs}`
                                : `/documents/${documentId}/edit`
                            );
                          }}
                        >
                          Перейти
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      ) : (
        <p className={styles.loadingText}>
          Проверки документа ещё не выполнялись.
        </p>
      )}
    </div>
  );
};

export default DocumentCheckPage;
