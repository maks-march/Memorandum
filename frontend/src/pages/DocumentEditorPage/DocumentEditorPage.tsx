import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  deleteDocumentAttachment,
  getDocumentAttachments,
  getDocumentChecks,
  getDocumentDetails,
  getFormManifest,
  saveDocumentSection,
  updateDocumentObject,
  uploadDocumentAttachment,
  validateDocumentSection,
  type DocumentAttachmentItem,
  type DocumentDetails,
  type DocumentObjectInfo,
  type DocumentParticipant,
  type FormManifest,
  type FormSection,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import {
  groupSectionFields,
  isSectionComplete,
  parseSectionJson,
  readFieldValue,
  writeFieldValue,
  type SectionValues,
} from './editorData';
import { FieldRenderer } from './FieldRenderer';
import { ObjectFieldsBlock } from './ObjectFieldsBlock';
import { ParticipantsBlock } from './ParticipantsBlock';
import { getStandardSectionFields } from './standardSections';
import styles from './DocumentEditorPage.module.css';

type SaveStatus = 'idle' | 'dirty' | 'saving' | 'saved' | 'error';

const AUTOSAVE_DEBOUNCE_MS = 2000;

function draftBackupKey(documentId: number): string {
  return `memorandum_draft_backup_${documentId}`;
}

export const DocumentEditorPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const [searchParams, setSearchParams] = useSearchParams();
  const navigate = useNavigate();
  const currentUser = useDashboardUser();
  const documentId = Number(id);

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [manifest, setManifest] = useState<FormManifest | null>(null);
  const [attachments, setAttachments] = useState<DocumentAttachmentItem[]>([]);

  const isViewer = Boolean(
    currentUser && currentUser.role === 'Viewer' && !currentUser.isServiceAdmin
  );
  const readOnly = isViewer || details?.document.status === 'archived';

  const [sectionData, setSectionData] = useState<Record<string, SectionValues>>({});
  const [objectInfo, setObjectInfo] = useState<DocumentObjectInfo | null>(null);
  const [participants, setParticipants] = useState<DocumentParticipant[]>([]);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [expandedSections, setExpandedSections] = useState<Record<string, boolean>>({});
  const [expandedGroups, setExpandedGroups] = useState<Record<string, boolean>>({});
  const [activeSectionCode, setActiveSectionCode] = useState<string>('');
  const [searchQuery, setSearchQuery] = useState('');

  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saveStatus, setSaveStatus] = useState<SaveStatus>('idle');

  const dirtySectionsRef = useRef<Set<string>>(new Set());
  const objectDirtyRef = useRef(false);
  const objectInfoRef = useRef<DocumentObjectInfo | null>(null);
  const sectionDataRef = useRef<Record<string, SectionValues>>({});
  const autosaveTimerRef = useRef<number | null>(null);

  useEffect(() => {
    sectionDataRef.current = sectionData;
  }, [sectionData]);

  useEffect(() => {
    objectInfoRef.current = objectInfo;
  }, [objectInfo]);

  useEffect(() => {
    document.title = 'Редактор пояснительной записки | Memorandum';
  }, []);

  // Загрузка карточки документа, манифеста формы, вложений и последних ошибок проверки
  useEffect(() => {
    let active = true;
    if (!Number.isInteger(documentId) || documentId <= 0) {
      setError('Некорректный идентификатор документа');
      setLoading(false);
      return;
    }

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

      const docDetails = detailsRes.data;
      setDetails(docDetails);
      setObjectInfo(docDetails.object);
      setParticipants(docDetails.participants ?? []);

      const [manifestRes, attachmentsRes, checksRes] = await Promise.all([
        getFormManifest(docDetails.document.schemaCode, docDetails.document.kind),
        getDocumentAttachments(documentId),
        getDocumentChecks(documentId),
      ]);
      if (!active) return;

      if (manifestRes.ok) {
        setManifest(manifestRes.data);
      } else {
        setError(manifestRes.error);
      }

      if (attachmentsRes.ok) {
        setAttachments(attachmentsRes.data);
      }

      // Подгружаем ошибки последней проверки для подсветки полей
      if (checksRes.ok && checksRes.data.length > 0) {
        const latest = checksRes.data[0];
        const nextErrors: Record<string, string> = {};
        for (const err of latest.errors) {
          if (err.fieldId) {
            nextErrors[`${err.section.toLowerCase()}::${err.fieldId.toLowerCase()}`] = err.message;
          }
        }
        setFieldErrors(nextErrors);
      }

      // Инициализация значений разделов (с восстановлением резервной копии после 401 если есть)
      const initialData: Record<string, SectionValues> = {};
      for (const sec of docDetails.sections) {
        initialData[sec.code.toLowerCase()] = parseSectionJson(sec.dataJson);
      }

      try {
        const backupRaw = sessionStorage.getItem(draftBackupKey(documentId));
        if (backupRaw) {
          const backup = JSON.parse(backupRaw) as Record<string, SectionValues>;
          Object.entries(backup).forEach(([code, vals]) => {
            initialData[code] = { ...initialData[code], ...vals };
            dirtySectionsRef.current.add(code);
          });
          sessionStorage.removeItem(draftBackupKey(documentId));
        }
      } catch {
        // Игнорируем поврежденный бэкап
      }

      setSectionData(initialData);

      const sectionsList =
        manifestRes.ok && manifestRes.data.sections.length > 0
          ? manifestRes.data.sections
          : docDetails.sections.map((s, idx) => ({
              code: s.code,
              title: s.title,
              order: idx + 1,
              fields: [],
            }));
      const firstCode = sectionsList[0]?.code.toLowerCase() ?? '';
      setActiveSectionCode(firstCode);

      // По умолчанию раскрываем первый раздел (и целевой раздел, если пришли с экрана проверки)
      const targetSection = searchParams.get('section')?.toLowerCase();
      const initialExpanded: Record<string, boolean> = {};
      sectionsList.forEach((s, idx) => {
        const code = s.code.toLowerCase();
        initialExpanded[code] = idx === 0 || code === targetSection;
      });
      setExpandedSections(initialExpanded);
      setLoading(false);
    })();

    return () => {
      active = false;
      if (autosaveTimerRef.current !== null) {
        window.clearTimeout(autosaveTimerRef.current);
      }
    };
  }, [documentId]);

  const sections: FormSection[] = useMemo(() => {
    const baseSections: FormSection[] =
      manifest && manifest.sections.length > 0
        ? [...manifest.sections].sort((a, b) => a.order - b.order)
        : details?.sections && details.sections.length > 0
          ? details.sections.map((s, idx) => ({
              code: s.code,
              title: s.title,
              order: idx + 1,
              fields: [],
            }))
          : [];

    // Если серверный каталог полей версии схемы пуст (до загрузки XSD),
    // подставляем стандартные поля раздела по макету Figma Page 13 и версии схемы (01.06 / 01.07).
    const activeSchemaCode = details?.document.schemaCode;
    return baseSections.map((sec) => {
      if (sec.fields.length > 0) return sec;
      const fallbackFields = getStandardSectionFields(sec.code, activeSchemaCode);
      return fallbackFields ? { ...sec, fields: fallbackFields } : sec;
    });
  }, [manifest, details]);

  const totalFieldsCount = manifest?.fields.length ?? 0;

  // Переход и фокус на конкретное поле из экрана «Проверка документа» (?section=...&field=...)
  useEffect(() => {
    if (loading || sections.length === 0) return;
    const targetSection = searchParams.get('section')?.toLowerCase();
    const targetField = searchParams.get('field');
    if (!targetSection && !targetField) return;

    if (targetSection) {
      setExpandedSections((prev) => ({ ...prev, [targetSection]: true }));
      setActiveSectionCode(targetSection);
    }

    if (targetField) {
      const ownerSection = sections.find((s) =>
        s.fields.some((f) => f.fieldId === targetField)
      );
      if (ownerSection) {
        const secCode = ownerSection.code.toLowerCase();
        setExpandedSections((prev) => ({ ...prev, [secCode]: true }));
        setActiveSectionCode(secCode);
        const field = ownerSection.fields.find((f) => f.fieldId === targetField);
        if (field?.group) {
          setExpandedGroups((prev) => ({
            ...prev,
            [`${secCode}::${field.group}`]: true,
          }));
        }
      }
    }

    window.setTimeout(() => {
      const selector = targetField
        ? `[data-field-id="${CSS.escape(targetField)}"]`
        : targetSection
          ? `#section-${CSS.escape(targetSection)}`
          : null;
      if (!selector) return;
      const el = document.querySelector(selector);
      if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'center' });
        const focusable = el.querySelector<HTMLElement>('input, select, textarea');
        focusable?.focus();
      }
    }, 120);

    setSearchParams({}, { replace: true });
  }, [loading, sections, searchParams, setSearchParams]);

  // Сохранение изменённых сведений об объекте и разделов
  const flushDirtySections = useCallback(async (): Promise<boolean> => {
    if (readOnly) return true;
    const dirtyCodes = Array.from(dirtySectionsRef.current);
    const hasObjectChanges = objectDirtyRef.current && objectInfoRef.current !== null;
    if (dirtyCodes.length === 0 && !hasObjectChanges) return true;

    setSaveStatus('saving');
    setError(null);

    if (hasObjectChanges && objectInfoRef.current) {
      const objRes = await updateDocumentObject(documentId, objectInfoRef.current);
      if (!objRes.ok) {
        if (objRes.status === 401) {
          navigate('/login');
          return false;
        }
        setError(objRes.error);
        setSaveStatus('error');
        return false;
      }
      objectDirtyRef.current = false;
      setDetails(objRes.data);
    }

    let allOk = true;
    for (const code of dirtyCodes) {
      const values = sectionDataRef.current[code] ?? {};
      const payload = Object.keys(values).length > 0 ? JSON.stringify(values) : null;
      const res = await saveDocumentSection(documentId, code, payload);

      if (!res.ok) {
        allOk = false;
        if (res.status === 401) {
          try {
            sessionStorage.setItem(
              draftBackupKey(documentId),
              JSON.stringify(sectionDataRef.current)
            );
          } catch {
            // ignore
          }
          navigate('/login');
          return false;
        }
        setError(res.error);
        setSaveStatus('error');
        return false;
      }

      dirtySectionsRef.current.delete(code);

      // Быстрая проверка раздела для мгновенной подсветки ошибок полей
      const checkRes = await validateDocumentSection(documentId, code);
      if (checkRes.ok) {
        setFieldErrors((prev) => {
          const next: Record<string, string> = {};
          for (const [key, msg] of Object.entries(prev)) {
            if (!key.startsWith(`${code}::`)) next[key] = msg;
          }
          for (const err of checkRes.data.errors) {
            if (err.fieldId) {
              next[`${code}::${err.fieldId.toLowerCase()}`] = err.message;
            }
          }
          return next;
        });
      }
    }

    if (allOk) {
      setSaveStatus('saved');
    }
    return allOk;
  }, [documentId, navigate, readOnly]);

  const scheduleAutosave = useCallback(() => {
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
    }
    autosaveTimerRef.current = window.setTimeout(() => {
      void flushDirtySections();
    }, AUTOSAVE_DEBOUNCE_MS);
  }, [flushDirtySections]);

  const handleFieldChange = useCallback(
    (sectionCode: string, fieldId: string, nextValue: unknown) => {
      if (readOnly) return;
      const key = sectionCode.toLowerCase();
      setSectionData((prev) => ({
        ...prev,
        [key]: writeFieldValue(prev[key] ?? {}, sectionCode, fieldId, nextValue),
      }));
      dirtySectionsRef.current.add(key);
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [readOnly, scheduleAutosave]
  );

  const handleObjectChange = useCallback(
    (patch: Partial<DocumentObjectInfo>) => {
      if (readOnly) return;
      setObjectInfo((prev) => (prev ? { ...prev, ...patch } : prev));
      objectDirtyRef.current = true;
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [readOnly, scheduleAutosave]
  );

  const handleUploadAttachment = useCallback(
    async (sectionCode: string, fieldId: string, file: File) => {
      setError(null);
      const res = await uploadDocumentAttachment(documentId, {
        file,
        section: sectionCode,
        fieldId,
      });
      if (!res.ok) {
        setError(res.error);
        return;
      }
      setAttachments((prev) => [...prev.filter((a) => a.id !== res.data.id), res.data]);
    },
    [documentId]
  );

  const handleDeleteAttachment = useCallback(
    async (attachmentId: number) => {
      setError(null);
      const res = await deleteDocumentAttachment(documentId, attachmentId);
      if (!res.ok) {
        setError(res.error);
        return;
      }
      setAttachments((prev) => prev.filter((a) => a.id !== attachmentId));
    },
    [documentId]
  );

  const handleSaveManual = async () => {
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
    }
    const ok = await flushDirtySections();
    if (ok) {
      setSaveStatus('saved');
    }
  };

  const handleSaveAndExit = async () => {
    const ok = await flushDirtySections();
    if (!ok) return;
    const projectUrl = details
      ? `/projects/${details.document.projectId}/documents`
      : '/documents';
    navigate(projectUrl, {
      state: details ? { projectName: details.document.projectName } : undefined,
    });
  };

  const handleRunFullCheck = async () => {
    if (readOnly) {
      navigate(`/documents/${documentId}/check`);
      return;
    }
    const ok = await flushDirtySections();
    if (!ok) return;
    navigate(`/documents/${documentId}/check?run=1`);
  };

  const jumpToSection = (sectionCode: string) => {
    const key = sectionCode.toLowerCase();
    setActiveSectionCode(key);
    setExpandedSections((prev) => ({ ...prev, [key]: true }));
    window.setTimeout(() => {
      document
        .getElementById(`section-${key}`)
        ?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }, 30);
  };

  const normalizedQuery = searchQuery.trim().toLowerCase();
  const doc = details?.document;
  const projectDocsUrl = doc ? `/projects/${doc.projectId}/documents` : '/documents';

  const saveStatusText =
    saveStatus === 'saving'
      ? 'Сохранение...'
      : saveStatus === 'saved'
        ? 'Автосохранено только что'
        : saveStatus === 'dirty'
          ? 'Есть несохранённые изменения'
          : saveStatus === 'error'
            ? 'Ошибка сохранения'
            : '';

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
        <span className={styles.breadcrumbCurrent}>
          {doc?.title || `Документ #${documentId}`}
        </span>
      </nav>

      <div className={styles.headerRow}>
        <h1 className={styles.title}>Редактор пояснительной записки</h1>

        <div className={styles.headerActions}>
          {saveStatusText && (
            <span className={styles.saveStatus} role="status" aria-live="polite">
              {saveStatusText}
            </span>
          )}
          {!readOnly ? (
            <>
              <button
                type="button"
                className={styles.secondaryPillButton}
                onClick={() => void handleSaveManual()}
                disabled={saveStatus === 'saving'}
              >
                Сохранить
              </button>
              <button
                type="button"
                className={styles.primaryPillButton}
                onClick={() => void handleRunFullCheck()}
                disabled={loading || saveStatus === 'saving'}
              >
                Проверить
              </button>
            </>
          ) : (
            <Link
              to={`/documents/${documentId}/preview`}
              className={styles.secondaryPillButton}
            >
              Предпросмотр
            </Link>
          )}
        </div>
      </div>

      {readOnly && (
        <div className={styles.readOnlyBanner} role="status">
          {details?.document.status === 'archived'
            ? 'Документ находится в архиве и открыт только для чтения. Чтобы вносить изменения, восстановите его в списке документов.'
            : 'У вашей роли «Наблюдатель» доступ только для чтения.'}
        </div>
      )}

      {error && (
        <div role="alert" className={styles.errorBanner}>
          {error}
        </div>
      )}

      {loading ? (
        <p className={styles.loadingText}>Загрузка формы редактора...</p>
      ) : sections.length === 0 ? (
        <div className={styles.emptyCard}>
          Для схемы {doc?.schemaCode} каталог полей пока не собран на сервере.
        </div>
      ) : (
        <div className={styles.editorGrid}>
          {/* Левая основная колонка: аккордеоны разделов */}
          <div className={styles.sectionsColumn}>
            {totalFieldsCount > 30 && (
              <div className={styles.searchBar}>
                <input
                  type="search"
                  className={styles.searchInput}
                  placeholder="Поиск поля по названию..."
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  aria-label="Поиск поля в редакторе"
                />
              </div>
            )}

            {sections.map((section, sectionIdx) => {
              const secKey = section.code.toLowerCase();
              const values = sectionData[secKey] ?? {};
              const isObjectSection =
                secKey === 'object' ||
                (sectionIdx === 0 && !sections.some((s) => s.code.toLowerCase() === 'object'));
              const isParticipantsSection = secKey === 'participants';

              const completed = isObjectSection
                ? Boolean(objectInfo?.objectName?.trim() && objectInfo?.addressText?.trim()) &&
                  (section.fields.length === 0 || isSectionComplete(section, values))
                : isParticipantsSection
                  ? participants.length > 0 || isSectionComplete(section, values)
                  : isSectionComplete(section, values);

              const matchingFields = normalizedQuery
                ? section.fields.filter(
                    (f) =>
                      f.label.toLowerCase().includes(normalizedQuery) ||
                      f.fieldId.toLowerCase().includes(normalizedQuery)
                  )
                : section.fields;

              if (
                normalizedQuery &&
                matchingFields.length === 0 &&
                !section.title.toLowerCase().includes(normalizedQuery)
              ) {
                return null;
              }

              const isOpen = normalizedQuery ? true : Boolean(expandedSections[secKey]);
              const buckets = groupSectionFields(matchingFields);
              const sectionAttachments = attachments.filter(
                (a) => a.section.toLowerCase() === secKey
              );
              const rawExtraEntries =
                section.fields.length === 0 && !isObjectSection && !isParticipantsSection
                  ? Object.entries(values)
                  : [];

              return (
                <section
                  key={section.code}
                  id={`section-${secKey}`}
                  className={styles.sectionCard}
                >
                  <button
                    type="button"
                    className={styles.sectionHeader}
                    aria-expanded={isOpen}
                    onClick={() => {
                      setActiveSectionCode(secKey);
                      setExpandedSections((prev) => ({
                        ...prev,
                        [secKey]: !prev[secKey],
                      }));
                    }}
                  >
                    <span className={styles.sectionTitleGroup}>
                      <span className={styles.sectionTitle}>{section.title}</span>
                      {completed && (
                        <span className={styles.checkIcon} aria-label="Раздел заполнен">
                          ✓
                        </span>
                      )}
                    </span>

                    <svg
                      className={`${styles.chevronIcon} ${isOpen ? styles.chevronOpen : ''}`}
                      width="16"
                      height="16"
                      viewBox="0 0 16 16"
                      fill="none"
                      aria-hidden="true"
                    >
                      <path
                        d="M10 3.5L5.5 8L10 12.5"
                        stroke="currentColor"
                        strokeWidth="1.75"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                      />
                    </svg>
                  </button>

                  {isOpen && (
                    <div className={styles.sectionBody}>
                      {isObjectSection && objectInfo && (
                        <ObjectFieldsBlock
                          value={objectInfo}
                          readOnly={readOnly}
                          onChange={handleObjectChange}
                        />
                      )}

                      {isParticipantsSection && (
                        <ParticipantsBlock
                          documentId={documentId}
                          participants={participants}
                          schemaCode={details?.document.schemaCode}
                          readOnly={readOnly}
                          onChange={setParticipants}
                          onError={setError}
                        />
                      )}

                      {buckets.map((bucket, bucketIdx) => {
                        if (!bucket.groupName) {
                          return (
                            <div key={`root-${bucketIdx}`} className={styles.fieldsList}>
                              {bucket.fields.map((field) => (
                                <FieldRenderer
                                  key={field.fieldId}
                                  field={field}
                                  schemaCode={doc?.schemaCode}
                                  value={readFieldValue(values, section.code, field.fieldId)}
                                  errorText={fieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]}
                                  readOnly={readOnly}
                                  attachments={sectionAttachments}
                                  onChange={(next) =>
                                    handleFieldChange(section.code, field.fieldId, next)
                                  }
                                  onUploadAttachment={(fId, file) =>
                                    handleUploadAttachment(section.code, fId, file)
                                  }
                                  onDeleteAttachment={handleDeleteAttachment}
                                />
                              ))}
                            </div>
                          );
                        }

                        const groupKey = `${secKey}::${bucket.groupName}`;
                        const groupHasErrors = bucket.fields.some((f) =>
                          Boolean(fieldErrors[`${secKey}::${f.fieldId.toLowerCase()}`])
                        );
                        const isGroupOpen =
                          normalizedQuery.length > 0 ||
                          (expandedGroups[groupKey] ?? (bucketIdx === 0 || groupHasErrors));

                        return (
                          <div key={groupKey} className={styles.subCard}>
                            <button
                              type="button"
                              className={styles.subCardHeader}
                              aria-expanded={isGroupOpen}
                              onClick={() =>
                                setExpandedGroups((prev) => ({
                                  ...prev,
                                  [groupKey]: !isGroupOpen,
                                }))
                              }
                            >
                              <span className={styles.subCardTitle}>{bucket.groupName}</span>
                              <svg
                                className={`${styles.chevronIcon} ${isGroupOpen ? styles.chevronOpen : ''}`}
                                width="15"
                                height="15"
                                viewBox="0 0 16 16"
                                fill="none"
                                aria-hidden="true"
                              >
                                <path
                                  d="M10 3.5L5.5 8L10 12.5"
                                  stroke="currentColor"
                                  strokeWidth="1.75"
                                  strokeLinecap="round"
                                  strokeLinejoin="round"
                                />
                              </svg>
                            </button>

                            {isGroupOpen && (
                              <div className={styles.subCardBody}>
                                {bucket.fields.map((field) => (
                                  <FieldRenderer
                                    key={field.fieldId}
                                    field={field}
                                    schemaCode={doc?.schemaCode}
                                    value={readFieldValue(values, section.code, field.fieldId)}
                                    errorText={fieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]}
                                    readOnly={readOnly}
                                    attachments={sectionAttachments}
                                    onChange={(next) =>
                                      handleFieldChange(section.code, field.fieldId, next)
                                    }
                                    onUploadAttachment={(fId, file) =>
                                      handleUploadAttachment(section.code, fId, file)
                                    }
                                    onDeleteAttachment={handleDeleteAttachment}
                                  />
                                ))}
                              </div>
                            )}
                          </div>
                        );
                      })}

                      {rawExtraEntries.length > 0 && (
                        <div className={styles.fieldsList}>
                          {rawExtraEntries.map(([fieldKey, rawVal]) => (
                            <div key={fieldKey} className={styles.fieldRow}>
                              <span className={styles.fieldLabel}>{fieldKey}</span>
                              <input
                                type="text"
                                className={styles.textInput}
                                value={
                                  rawVal === null || rawVal === undefined ? '' : String(rawVal)
                                }
                                disabled={readOnly}
                                onChange={(e) =>
                                  handleFieldChange(section.code, fieldKey, e.target.value)
                                }
                              />
                            </div>
                          ))}
                        </div>
                      )}

                      {!isObjectSection &&
                        !isParticipantsSection &&
                        section.fields.length === 0 &&
                        rawExtraEntries.length === 0 && (
                          <p className={styles.fieldHint}>
                            Для этого раздела каталог полей схемы ещё не загружен.
                          </p>
                        )}
                    </div>
                  )}
                </section>
              );
            })}

            {/* Нижние кнопки действий (Figma Page 13) */}
            <div className={styles.footerActions}>
              {!readOnly ? (
                <>
                  <button
                    type="button"
                    className={styles.secondaryPillButton}
                    onClick={() => void handleSaveAndExit()}
                    disabled={saveStatus === 'saving'}
                  >
                    Сохранить и выйти
                  </button>
                  <button
                    type="button"
                    className={styles.primaryPillButton}
                    onClick={() => void handleRunFullCheck()}
                    disabled={saveStatus === 'saving'}
                  >
                    Проверить
                  </button>
                </>
              ) : (
                <Link
                  to={projectDocsUrl}
                  state={doc ? { projectName: doc.projectName } : undefined}
                  className={styles.secondaryPillButton}
                >
                  К списку документов
                </Link>
              )}
            </div>
          </div>

          {/* Правая липкая колонка: нумерованный трекер разделов (Figma Page 13) */}
          <aside className={styles.stepperAside} aria-label="Навигация по разделам">
            <ol className={styles.stepperList}>
              {sections.map((section, idx) => {
                const secKey = section.code.toLowerCase();
                const values = sectionData[secKey] ?? {};
                const isObj =
                  secKey === 'object' ||
                  (idx === 0 && !sections.some((s) => s.code.toLowerCase() === 'object'));
                const isPart = secKey === 'participants';
                const completed = isObj
                  ? Boolean(objectInfo?.objectName?.trim() && objectInfo?.addressText?.trim()) &&
                    (section.fields.length === 0 || isSectionComplete(section, values))
                  : isPart
                    ? participants.length > 0 || isSectionComplete(section, values)
                    : isSectionComplete(section, values);
                const isActive = activeSectionCode === secKey;

                return (
                  <li key={section.code} className={styles.stepperItem}>
                    <button
                      type="button"
                      className={`${styles.stepperButton} ${isActive ? styles.stepperButtonActive : ''}`}
                      onClick={() => jumpToSection(section.code)}
                    >
                      <span
                        className={`${styles.stepperBadge} ${
                          completed
                            ? styles.stepperBadgeDone
                            : isActive
                              ? styles.stepperBadgeActive
                              : ''
                        }`}
                      >
                        {completed ? '✓' : idx + 1}
                      </span>
                      <span className={styles.stepperLabel}>{section.title}</span>
                    </button>
                  </li>
                );
              })}
            </ol>
          </aside>
        </div>
      )}
    </div>
  );
};

export default DocumentEditorPage;
