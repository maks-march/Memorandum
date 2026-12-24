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
  branchToObjectKind,
  buildSectionGroupTree,
  canonicalFieldPath,
  computeClientFieldErrors,
  countGroupNodeFilled,
  findFieldGroupAncestorKeys,
  groupNodeHasErrors,
  humanizeGroupSegment,
  isFieldRepeatableLeaf,
  isGroupNodeComplete,
  isSectionComplete,
  isValueFilled,
  objectKindToBranch,
  parseSectionJson,
  readContainerItems,
  readFieldValue,
  readRelativeValue,
  relativePathFrom,
  relativeStoragePath,
  writeContainerItems,
  writeFieldValue,
  writeRelativeValue,
  type FieldGroupNode,
  type ObjectBranchName,
  type SectionValues,
} from './editorData';
import { FieldRenderer } from './FieldRenderer';
import { ObjectFieldsBlock } from './ObjectFieldsBlock';
import { ParticipantsBlock } from './ParticipantsBlock';
import styles from './DocumentEditorPage.module.css';

type SaveStatus = 'idle' | 'dirty' | 'saving' | 'saved' | 'error';

const AUTOSAVE_DEBOUNCE_MS = 2000;

function draftBackupKey(documentId: number): string {
  return `memorandum_draft_backup_${documentId}`;
}

function groupAnchorId(sectionCodeLower: string, pathKey: string): string {
  return `group-${sectionCodeLower}-${pathKey.replace(/[^A-Za-z0-9_-]+/g, '-')}`;
}

interface GroupTreeCardProps {
  node: FieldGroupNode;
  depth: number;
  index: number;
  sectionCode: string;
  secKey: string;
  schemaCode?: string;
  values: SectionValues;
  baseStoragePath: string;
  repeatablePaths?: readonly string[] | null;
  activeObjectBranch: ObjectBranchName;
  onSelectObjectBranch?: (branch: ObjectBranchName) => void;
  fieldErrors: Record<string, string>;
  readOnly: boolean;
  attachments: DocumentAttachmentItem[];
  normalizedQuery: string;
  expandedGroups: Record<string, boolean>;
  onToggleGroup: (groupKey: string, nextOpen: boolean) => void;
  onContainerValuesChange: (nextValues: SectionValues) => void;
  onUploadAttachment: (sectionCode: string, fieldId: string, file: File) => Promise<void>;
  onDeleteAttachment: (attachmentId: number) => Promise<void>;
}

const OBJECT_BRANCH_OPTIONS: Array<{ branch: ObjectBranchName; label: string }> = [
  { branch: 'NonIndustrialObject', label: 'Непроизводственный' },
  { branch: 'IndustrialObject', label: 'Производственный' },
  { branch: 'LinearObject', label: 'Линейный' },
];

const GroupTreeCard: React.FC<GroupTreeCardProps> = React.memo(({
  node,
  depth,
  index,
  sectionCode,
  secKey,
  schemaCode,
  values,
  baseStoragePath,
  repeatablePaths,
  activeObjectBranch,
  onSelectObjectBranch,
  fieldErrors,
  readOnly,
  attachments,
  normalizedQuery,
  expandedGroups,
  onToggleGroup,
  onContainerValuesChange,
  onUploadAttachment,
  onDeleteAttachment,
}) => {
  const groupKey = `${secKey}::${node.pathKey}`;
  const hasErrors = groupNodeHasErrors(node, secKey, fieldErrors);
  const filledCount = countGroupNodeFilled(node, sectionCode, values, baseStoragePath);
  const completed = isGroupNodeComplete(node, sectionCode, values, baseStoragePath, hasErrors);

  const isOpen =
    normalizedQuery.length > 0 ||
    (expandedGroups[groupKey] ?? (hasErrors || (depth === 0 && index === 0)));

  const cardClass = depth === 0 ? styles.subCard : styles.nestedCard;
  const headerClass = depth === 0 ? styles.subCardHeader : styles.nestedCardHeader;
  const bodyClass = depth === 0 ? styles.subCardBody : styles.nestedCardBody;

  const isObjectDescriptionNode = node.rawName.toLowerCase() === 'objectdescription';
  const isOwnerChoiceNode =
    node.rawName.toLowerCase() === 'owner' &&
    node.children.length === 2 &&
    node.children.some((c) => c.rawName.toLowerCase() === 'organization') &&
    node.children.some((c) => c.rawName.toLowerCase() === 'foreignorganization');

  // Для xs:choice Owner (Российская / Иностранная организация) определяем активную ветку по данным.
  const [ownerChoice, setOwnerChoice] = useState<'Organization' | 'ForeignOrganization'>(() => {
    if (!isOwnerChoiceNode) return 'Organization';
    const foreignChild = node.children.find((c) => c.rawName.toLowerCase() === 'foreignorganization');
    if (foreignChild) {
      const fRel = relativeStoragePath(foreignChild.storagePath, baseStoragePath);
      if (isValueFilled(readRelativeValue(values, fRel))) return 'ForeignOrganization';
    }
    return 'Organization';
  });

  const relContainerPath = relativeStoragePath(node.storagePath, baseStoragePath);
  const repeatableItems = node.repeatable ? readContainerItems(values, relContainerPath) : [];
  const displayedItems = node.repeatable
    ? repeatableItems.length > 0
      ? repeatableItems
      : node.minItems > 0
        ? [{}]
        : []
    : [];

  const handleRepeatableItemUpdate = (itemIdx: number, nextItem: SectionValues) => {
    const base = displayedItems.length > 0 ? [...displayedItems] : [{}];
    base[itemIdx] = nextItem;
    onContainerValuesChange(writeContainerItems(values, relContainerPath, base));
  };

  const handleAddRepeatableItem = () => {
    const next = [...displayedItems, {}];
    onContainerValuesChange(writeContainerItems(values, relContainerPath, next));
  };

  const handleRemoveRepeatableItem = (itemIdx: number) => {
    const next = displayedItems.filter((_, i) => i !== itemIdx);
    onContainerValuesChange(writeContainerItems(values, relContainerPath, next));
  };

  const handleDirectFieldChange = (fieldId: string, nextValue: unknown) => {
    if (baseStoragePath) {
      const rel = relativePathFrom(sectionCode, fieldId, baseStoragePath);
      onContainerValuesChange(writeRelativeValue(values, rel, nextValue));
    } else {
      onContainerValuesChange(writeFieldValue(values, sectionCode, fieldId, nextValue));
    }
  };

  const visibleChildren = isOwnerChoiceNode
    ? node.children.filter((c) => c.rawName.toLowerCase() === ownerChoice.toLowerCase())
    : node.children;

  return (
    <div id={groupAnchorId(secKey, node.pathKey)} className={cardClass}>
      <button
        type="button"
        className={headerClass}
        aria-expanded={isOpen}
        onClick={() => onToggleGroup(groupKey, !isOpen)}
      >
        <span className={styles.subCardTitle}>
          {node.title}
          {node.repeatable && displayedItems.length > 0 && (
            <span className={styles.repeatableCountTag}> ({displayedItems.length})</span>
          )}
        </span>
        <span className={styles.groupHeaderRight}>
          {hasErrors ? (
            <span className={styles.groupErrorBadge}>Ошибки</span>
          ) : completed ? (
            <span className={styles.checkIcon} aria-label="Блок заполнен">
              ✓
            </span>
          ) : null}
          <span className={styles.groupCounter}>
            {filledCount}/{node.totalFieldsCount}
          </span>
          <svg
            className={`${styles.chevronIcon} ${isOpen ? styles.chevronOpen : ''}`}
            width={depth === 0 ? '15' : '14'}
            height={depth === 0 ? '15' : '14'}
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
        </span>
      </button>

      {isOpen && (
        <div className={bodyClass}>
          {isObjectDescriptionNode && onSelectObjectBranch && (
            <div className={styles.choiceBar} role="radiogroup" aria-label="Тип объекта (выбор ветки схемы)">
              <span className={styles.choiceBarLabel}>Ветка описания объекта:</span>
              <div className={styles.choicePills}>
                {OBJECT_BRANCH_OPTIONS.map((opt) => {
                  const active = opt.branch === activeObjectBranch;
                  return (
                    <button
                      key={opt.branch}
                      type="button"
                      role="radio"
                      aria-checked={active}
                      disabled={readOnly}
                      className={`${styles.choicePill} ${active ? styles.choicePillActive : ''}`}
                      onClick={() => onSelectObjectBranch(opt.branch)}
                    >
                      {opt.label}
                    </button>
                  );
                })}
              </div>
            </div>
          )}

          {isOwnerChoiceNode && (
            <div className={styles.choiceBar} role="radiogroup" aria-label="Тип правообладателя">
              <span className={styles.choiceBarLabel}>Правообладатель:</span>
              <div className={styles.choicePills}>
                {(['Organization', 'ForeignOrganization'] as const).map((choice) => {
                  const active = ownerChoice === choice;
                  return (
                    <button
                      key={choice}
                      type="button"
                      role="radio"
                      aria-checked={active}
                      disabled={readOnly}
                      className={`${styles.choicePill} ${active ? styles.choicePillActive : ''}`}
                      onClick={() => {
                        if (choice === ownerChoice) return;
                        // Очищаем невыбранную ветку xs:choice Owner
                        const other = choice === 'Organization' ? 'ForeignOrganization' : 'Organization';
                        const otherChild = node.children.find(
                          (c) => c.rawName.toLowerCase() === other.toLowerCase()
                        );
                        if (otherChild) {
                          const oRel = relativeStoragePath(otherChild.storagePath, baseStoragePath);
                          onContainerValuesChange(writeRelativeValue(values, oRel, undefined));
                        }
                        setOwnerChoice(choice);
                      }}
                    >
                      {choice === 'Organization' ? 'Российская организация' : 'Иностранная организация'}
                    </button>
                  );
                })}
              </div>
            </div>
          )}

          {node.repeatable ? (
            <div className={styles.repeatableList}>
              {displayedItems.length === 0 ? (
                <div className={styles.inlineTableEmpty}>Элементы не добавлены</div>
              ) : (
                displayedItems.map((itemObj, itemIdx) => (
                  <div key={itemIdx} className={styles.repeatableItemCard}>
                    <div className={styles.repeatableItemHeader}>
                      <span className={styles.repeatableItemTitle}>
                        {node.title} #{itemIdx + 1}
                      </span>
                      {!readOnly && (displayedItems.length > node.minItems || node.minItems === 0) && (
                        <button
                          type="button"
                          className={styles.removeItemButton}
                          onClick={() => handleRemoveRepeatableItem(itemIdx)}
                        >
                          − Удалить
                        </button>
                      )}
                    </div>

                    <div className={styles.repeatableItemBody}>
                      {node.fields.map((field) => {
                        const rel = relativePathFrom(sectionCode, canonicalFieldPath(field), node.storagePath);
                        return (
                          <FieldRenderer
                            key={`${field.fieldId}-${itemIdx}`}
                            field={field}
                            schemaCode={schemaCode}
                            value={readRelativeValue(itemObj, rel)}
                            errorText={
                              itemIdx === 0
                                ? fieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]
                                : undefined
                            }
                            readOnly={readOnly}
                            repeatableLeaf={isFieldRepeatableLeaf(field, repeatablePaths)}
                            attachments={attachments}
                            onChange={(next) =>
                              handleRepeatableItemUpdate(
                                itemIdx,
                                writeRelativeValue(itemObj, rel, next)
                              )
                            }
                            onUploadAttachment={(fId, file) => onUploadAttachment(sectionCode, fId, file)}
                            onDeleteAttachment={onDeleteAttachment}
                          />
                        );
                      })}

                      {visibleChildren.map((child, childIdx) => (
                        <GroupTreeCard
                          key={`${child.pathKey}-${itemIdx}`}
                          node={child}
                          depth={depth + 1}
                          index={childIdx}
                          sectionCode={sectionCode}
                          secKey={secKey}
                          schemaCode={schemaCode}
                          values={itemObj}
                          baseStoragePath={node.storagePath}
                          repeatablePaths={repeatablePaths}
                          activeObjectBranch={activeObjectBranch}
                          fieldErrors={fieldErrors}
                          readOnly={readOnly}
                          attachments={attachments}
                          normalizedQuery={normalizedQuery}
                          expandedGroups={expandedGroups}
                          onToggleGroup={onToggleGroup}
                          onContainerValuesChange={(nextItemObj) =>
                            handleRepeatableItemUpdate(itemIdx, nextItemObj)
                          }
                          onUploadAttachment={onUploadAttachment}
                          onDeleteAttachment={onDeleteAttachment}
                        />
                      ))}
                    </div>
                  </div>
                ))
              )}

              {!readOnly && (
                <button
                  type="button"
                  className={styles.addSmallPill}
                  onClick={handleAddRepeatableItem}
                >
                  + Добавить
                </button>
              )}
            </div>
          ) : (
            <>
              {node.fields.map((field) => {
                const fPath = canonicalFieldPath(field);
                const fieldVal = baseStoragePath
                  ? readRelativeValue(
                      values,
                      relativePathFrom(sectionCode, fPath, baseStoragePath)
                    )
                  : readFieldValue(values, sectionCode, fPath);
                return (
                  <FieldRenderer
                    key={field.fieldId}
                    field={field}
                    schemaCode={schemaCode}
                    value={fieldVal}
                    errorText={fieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]}
                    readOnly={readOnly}
                    repeatableLeaf={isFieldRepeatableLeaf(field, repeatablePaths)}
                    attachments={attachments}
                    onChange={(next) => handleDirectFieldChange(fPath, next)}
                    onUploadAttachment={(fId, file) => onUploadAttachment(sectionCode, fId, file)}
                    onDeleteAttachment={onDeleteAttachment}
                  />
                );
              })}

              {visibleChildren.map((child, childIdx) => (
                <GroupTreeCard
                  key={child.pathKey}
                  node={child}
                  depth={depth + 1}
                  index={childIdx}
                  sectionCode={sectionCode}
                  secKey={secKey}
                  schemaCode={schemaCode}
                  values={values}
                  baseStoragePath={baseStoragePath}
                  repeatablePaths={repeatablePaths}
                  activeObjectBranch={activeObjectBranch}
                  onSelectObjectBranch={onSelectObjectBranch}
                  fieldErrors={fieldErrors}
                  readOnly={readOnly}
                  attachments={attachments}
                  normalizedQuery={normalizedQuery}
                  expandedGroups={expandedGroups}
                  onToggleGroup={onToggleGroup}
                  onContainerValuesChange={onContainerValuesChange}
                  onUploadAttachment={onUploadAttachment}
                  onDeleteAttachment={onDeleteAttachment}
                />
              ))}
            </>
          )}
        </div>
      )}
    </div>
  );
});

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
  const [activeGroupKey, setActiveGroupKey] = useState<string>('');
  const [searchQuery, setSearchQuery] = useState('');

  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saveStatus, setSaveStatus] = useState<SaveStatus>('idle');

  const dirtySectionsRef = useRef<Set<string>>(new Set());
  const objectDirtyRef = useRef(false);
  const objectInfoRef = useRef<DocumentObjectInfo | null>(null);
  const sectionDataRef = useRef<Record<string, SectionValues>>({});
  const autosaveTimerRef = useRef<number | null>(null);
  const inFlightFlushRef = useRef<Promise<boolean> | null>(null);
  const mountedRef = useRef(true);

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
        initialData[sec.code.toLowerCase()] = parseSectionJson(sec.dataJson, sec.code);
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

      // Автоподстановка номера версии схемы и типа файла («ПЗ»), если документ редактируемый и поля ещё пусты.
      if (manifestRes.ok && !isViewer && docDetails.document.status !== 'archived') {
        const schemaCodeVal = docDetails.document.schemaCode?.trim() || '';
        const isDecimalCode = /^\d+(\.\d{1,2})?$/.test(schemaCodeVal);
        const manifestDefaults = manifestRes.data.defaultValues ?? {};

        for (const sec of manifestRes.data.sections) {
          const secKey = sec.code.toLowerCase();
          let secVals = initialData[secKey] ?? {};
          let changed = false;

          for (const field of sec.fields) {
            const cur = readFieldValue(secVals, sec.code, field.fieldId);
            if (isValueFilled(cur)) continue;

            const xmlLower = (field.xmlPath ?? '').toLowerCase();
            if (xmlLower.endsWith('/meta/file/version')) {
              const xsdDefault =
                manifestDefaults[field.xmlPath] ??
                Object.entries(manifestDefaults).find(
                  ([k]) => k.toLowerCase() === xmlLower
                )?.[1];
              const nextVer = isDecimalCode ? schemaCodeVal : xsdDefault || schemaCodeVal;
              if (nextVer) {
                secVals = writeFieldValue(secVals, sec.code, field.fieldId, nextVer);
                changed = true;
              }
            } else if (xmlLower.endsWith('/meta/file/type')) {
              secVals = writeFieldValue(secVals, sec.code, field.fieldId, 'ПЗ');
              changed = true;
            }
          }

          if (changed) {
            initialData[secKey] = secVals;
            dirtySectionsRef.current.add(secKey);
          }
        }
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

      // По умолчанию раскрываем первый раздел и первый содержательный раздел (если у первого <= 2 полей)
      const targetSection = searchParams.get('section')?.toLowerCase();
      const firstRichIdx = sectionsList.findIndex((s) => s.fields.length > 2);
      const initialExpanded: Record<string, boolean> = {};
      sectionsList.forEach((s, idx) => {
        const code = s.code.toLowerCase();
        initialExpanded[code] = idx === 0 || idx === firstRichIdx || code === targetSection;
      });
      setExpandedSections(initialExpanded);
      setLoading(false);
    })();

    mountedRef.current = true;
    return () => {
      active = false;
      mountedRef.current = false;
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

    return baseSections;
  }, [manifest, details]);

  const totalFieldsCount = manifest?.fields.length ?? 0;

  const activeObjectBranch = useMemo<ObjectBranchName>(
    () => objectKindToBranch(objectInfo?.objectKind),
    [objectInfo?.objectKind]
  );

  const clientFieldErrors = useMemo(
    () => computeClientFieldErrors(sections, sectionData, activeObjectBranch, manifest),
    [sections, sectionData, activeObjectBranch, manifest]
  );

  const mergedFieldErrors = useMemo(
    () => ({ ...fieldErrors, ...clientFieldErrors }),
    [fieldErrors, clientFieldErrors]
  );

  const sectionTrees = useMemo(() => {
    const map = new Map<string, ReturnType<typeof buildSectionGroupTree>>();
    for (const sec of sections) {
      map.set(
        sec.code.toLowerCase(),
        buildSectionGroupTree(sec.code, sec.fields, {
          repeatablePaths: manifest?.repeatablePaths,
          activeObjectBranch,
        })
      );
    }
    return map;
  }, [sections, manifest?.repeatablePaths, activeObjectBranch]);

  const singleSectionTree = useMemo(() => {
    if (sections.length !== 1) return null;
    return sectionTrees.get(sections[0].code.toLowerCase()) ?? null;
  }, [sections, sectionTrees]);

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
        s.fields.some((f) => f.fieldId.toLowerCase() === targetField.toLowerCase())
      );
      if (ownerSection) {
        const secCode = ownerSection.code.toLowerCase();
        setExpandedSections((prev) => ({ ...prev, [secCode]: true }));
        setActiveSectionCode(secCode);
        const tree = buildSectionGroupTree(ownerSection.code, ownerSection.fields, {
          repeatablePaths: manifest?.repeatablePaths,
          activeObjectBranch,
        });
        const ancestorKeys = findFieldGroupAncestorKeys(tree.groups, targetField);
        if (ancestorKeys.length > 0) {
          setExpandedGroups((prev) => {
            const next = { ...prev };
            for (const pathKey of ancestorKeys) {
              next[`${secCode}::${pathKey}`] = true;
            }
            return next;
          });
          setActiveGroupKey(`${secCode}::${ancestorKeys[0]}`);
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

  // Сохранение изменённых сведений об объекте и разделов (с защитой от параллельных вызовов)
  const flushDirtySections = useCallback(async (): Promise<boolean> => {
    if (readOnly) return true;
    if (inFlightFlushRef.current) {
      await inFlightFlushRef.current;
    }

    const dirtyCodes = Array.from(dirtySectionsRef.current);
    const hasObjectChanges = objectDirtyRef.current && objectInfoRef.current !== null;
    if (dirtyCodes.length === 0 && !hasObjectChanges) return true;

    const runFlush = async (): Promise<boolean> => {
      setSaveStatus('saving');
      setError(null);

      if (hasObjectChanges && objectInfoRef.current) {
        const objRes = await updateDocumentObject(documentId, objectInfoRef.current);
        if (!mountedRef.current) return false;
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

        // После смены типа объекта перепроверяем первый раздел, чтобы убрать устаревшие ошибки прошлой ветки.
        const firstSec = sections[0]?.code.toLowerCase();
        if (firstSec && !dirtyCodes.includes(firstSec)) {
          const checkRes = await validateDocumentSection(documentId, firstSec);
          if (mountedRef.current && checkRes.ok) {
            setFieldErrors((prev) => {
              const next: Record<string, string> = {};
              for (const [key, msg] of Object.entries(prev)) {
                if (!key.startsWith(`${firstSec}::`)) next[key] = msg;
              }
              for (const err of checkRes.data.errors) {
                if (err.fieldId) {
                  next[`${firstSec}::${err.fieldId.toLowerCase()}`] = err.message;
                }
              }
              return next;
            });
          }
        }
      }

      let allOk = true;
      for (const code of dirtyCodes) {
        const values = sectionDataRef.current[code] ?? {};
        const payload = Object.keys(values).length > 0 ? JSON.stringify(values) : null;
        const res = await saveDocumentSection(documentId, code, payload);
        if (!mountedRef.current) return false;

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
        if (!mountedRef.current) return true;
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

      if (allOk && mountedRef.current) {
        setSaveStatus('saved');
      }
      return allOk;
    };

    const promise = runFlush();
    inFlightFlushRef.current = promise;
    try {
      return await promise;
    } finally {
      if (inFlightFlushRef.current === promise) {
        inFlightFlushRef.current = null;
      }
    }
  }, [documentId, navigate, readOnly]);

  const scheduleAutosave = useCallback(() => {
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
    }
    autosaveTimerRef.current = window.setTimeout(() => {
      void flushDirtySections();
    }, AUTOSAVE_DEBOUNCE_MS);
  }, [flushDirtySections]);

  const handleSectionValuesChange = useCallback(
    (sectionCode: string, nextValues: SectionValues) => {
      if (readOnly) return;
      const key = sectionCode.toLowerCase();
      setSectionData((prev) => ({
        ...prev,
        [key]: nextValues,
      }));
      dirtySectionsRef.current.add(key);
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [readOnly, scheduleAutosave]
  );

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

  const handleSelectObjectBranch = useCallback(
    (branch: ObjectBranchName) => {
      handleObjectChange({ objectKind: branchToObjectKind(branch) });
    },
    [handleObjectChange]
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

  const handleToggleGroup = useCallback((groupKey: string, nextOpen: boolean) => {
    setExpandedGroups((prev) => ({ ...prev, [groupKey]: nextOpen }));
    if (nextOpen) {
      setActiveGroupKey(groupKey);
    }
  }, []);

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

  const jumpToGroup = (sectionCode: string, pathKey: string) => {
    const secKey = sectionCode.toLowerCase();
    const groupKey = `${secKey}::${pathKey}`;
    setActiveSectionCode(secKey);
    setActiveGroupKey(groupKey);
    setExpandedSections((prev) => ({ ...prev, [secKey]: true }));
    setExpandedGroups((prev) => ({ ...prev, [groupKey]: true }));
    window.setTimeout(() => {
      document
        .getElementById(groupAnchorId(secKey, pathKey))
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
                  (section.fields.length === 0 ||
                    isSectionComplete(section, values, activeObjectBranch))
                : isParticipantsSection
                  ? participants.length > 0 ||
                    isSectionComplete(section, values, activeObjectBranch)
                  : isSectionComplete(section, values, activeObjectBranch);

              const matchingFields = normalizedQuery
                ? section.fields.filter(
                    (f) =>
                      f.label.toLowerCase().includes(normalizedQuery) ||
                      f.fieldId.toLowerCase().includes(normalizedQuery) ||
                      (f.group?.toLowerCase().includes(normalizedQuery) ?? false) ||
                      (f.group
                        ?.split('.')
                        .some((seg) =>
                          humanizeGroupSegment(seg).toLowerCase().includes(normalizedQuery)
                        ) ?? false)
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
              const tree = buildSectionGroupTree(section.code, matchingFields, {
                repeatablePaths: manifest?.repeatablePaths,
                activeObjectBranch,
              });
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

                      {tree.rootFields.length > 0 && (
                        <div className={styles.fieldsList}>
                          {tree.rootFields.map((field) => (
                            <FieldRenderer
                              key={field.fieldId}
                              field={field}
                              schemaCode={doc?.schemaCode}
                              value={readFieldValue(values, section.code, canonicalFieldPath(field))}
                              errorText={mergedFieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]}
                              readOnly={readOnly}
                              repeatableLeaf={isFieldRepeatableLeaf(field, manifest?.repeatablePaths)}
                              attachments={sectionAttachments}
                              onChange={(next) =>
                                handleFieldChange(section.code, canonicalFieldPath(field), next)
                              }
                              onUploadAttachment={(fId, file) =>
                                handleUploadAttachment(section.code, fId, file)
                              }
                              onDeleteAttachment={handleDeleteAttachment}
                            />
                          ))}
                        </div>
                      )}

                      {tree.groups.map((groupNode, groupIdx) => (
                        <GroupTreeCard
                          key={groupNode.pathKey}
                          node={groupNode}
                          depth={0}
                          index={groupIdx}
                          sectionCode={section.code}
                          secKey={secKey}
                          schemaCode={doc?.schemaCode}
                          values={values}
                          baseStoragePath=""
                          repeatablePaths={manifest?.repeatablePaths}
                          activeObjectBranch={activeObjectBranch}
                          onSelectObjectBranch={handleSelectObjectBranch}
                          fieldErrors={mergedFieldErrors}
                          readOnly={readOnly}
                          attachments={sectionAttachments}
                          normalizedQuery={normalizedQuery}
                          expandedGroups={expandedGroups}
                          onToggleGroup={handleToggleGroup}
                          onContainerValuesChange={(nextVals) =>
                            handleSectionValuesChange(section.code, nextVals)
                          }
                          onUploadAttachment={handleUploadAttachment}
                          onDeleteAttachment={handleDeleteAttachment}
                        />
                      ))}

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

          {/* Правая липкая колонка: нумерованный трекер разделов (или ветвей верхнего уровня для однораздельных XSD) */}
          <aside className={styles.stepperAside} aria-label="Навигация по разделам">
            <ol className={styles.stepperList}>
              {sections.length === 1 && singleSectionTree && singleSectionTree.groups.length > 1
                ? singleSectionTree.groups.map((groupNode, idx) => {
                    const onlySection = sections[0];
                    const secKey = onlySection.code.toLowerCase();
                    const values = sectionData[secKey] ?? {};
                    const groupKey = `${secKey}::${groupNode.pathKey}`;
                    const completed = isGroupNodeComplete(groupNode, onlySection.code, values);
                    const isActive =
                      activeGroupKey === groupKey || (!activeGroupKey && idx === 0);

                    return (
                      <li key={groupNode.pathKey} className={styles.stepperItem}>
                        <button
                          type="button"
                          className={`${styles.stepperButton} ${isActive ? styles.stepperButtonActive : ''}`}
                          onClick={() => jumpToGroup(onlySection.code, groupNode.pathKey)}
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
                          <span className={styles.stepperLabel}>{groupNode.title}</span>
                        </button>
                      </li>
                    );
                  })
                : sections.map((section, idx) => {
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
                    const secTree = sectionTrees.get(secKey);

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

                        {secTree && secTree.groups.length > 1 && (
                          <ul className={styles.stepperSubList}>
                            {secTree.groups.map((groupNode) => {
                              const gKey = `${secKey}::${groupNode.pathKey}`;
                              const gDone = isGroupNodeComplete(groupNode, section.code, values);
                              const gActive = activeGroupKey === gKey;
                              return (
                                <li key={groupNode.pathKey} className={styles.stepperSubItem}>
                                  <button
                                    type="button"
                                    className={`${styles.stepperSubButton} ${
                                      gActive ? styles.stepperSubButtonActive : ''
                                    }`}
                                    onClick={() => jumpToGroup(section.code, groupNode.pathKey)}
                                  >
                                    <span className={styles.stepperSubLabel}>{groupNode.title}</span>
                                    {gDone && (
                                      <span className={styles.checkIcon} aria-label="Блок заполнен">
                                        ✓
                                      </span>
                                    )}
                                  </button>
                                </li>
                              );
                            })}
                          </ul>
                        )}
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
