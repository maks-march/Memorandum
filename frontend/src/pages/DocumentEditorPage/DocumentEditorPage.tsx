import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  deleteDocumentAttachment,
  getDocumentAttachments,
  getDocumentChecks,
  getDocumentDetails,
  getFormManifest,
  getSchemaVersions,
  saveDocumentSection,
  updateDocument,
  updateDocumentObject,
  uploadDocumentAttachment,
  validateDocumentSection,
  type DocumentAttachmentItem,
  type DocumentDetails,
  type DocumentObjectInfo,
  type DocumentParticipant,
  type FormChoiceGroupSpec,
  type FormManifest,
  type FormSection,
  type SchemaVersionItem,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import {
  buildSectionGroupTree,
  canonicalFieldPath,
  clearChoiceBranchElements,
  collectSubtreeFields,
  computeClientFieldErrors,
  countGroupNodeFilled,
  countGroupNodeTotal,
  findChoiceSpecForNode,
  findFieldGroupAncestorKeys,
  findGroupAncestorKeysByXmlPath,
  formatChoiceBranchLabel,
  formatChoiceBranchTooltip,
  groupNodeHasErrors,
  humanizeGroupSegment,
  isFieldRepeatableLeaf,
  isGroupNodeComplete,
  isObjectKindChoiceSpec,
  isSectionComplete,
  isValueFilled,
  normalizeXmlPath,
  objectKindToBranch,
  parseSectionJson,
  readContainerItems,
  readFieldValue,
  readRelativeValue,
  relativePathFrom,
  relativeStoragePath,
  resolveActiveChoiceBranchId,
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

/**
 * Программно прокручивает к элементу и дожидается завершения анимации скролла
 * (нативный Promise в поддерживаемых браузерах, иначе scrollend + idle-таймер).
 */
function scrollIntoViewAsync(element: Element, options: ScrollIntoViewOptions): Promise<void> {
  if (typeof element.scrollIntoView !== 'function') {
    return Promise.resolve();
  }
  const maybePromise = element.scrollIntoView(options) as unknown;
  if (maybePromise instanceof Promise) {
    return maybePromise as Promise<void>;
  }

  return new Promise((resolve) => {
    let timerId = 0;
    const finish = () => {
      window.clearTimeout(timerId);
      window.removeEventListener('scrollend', finish);
      window.removeEventListener('scroll', onScroll);
      resolve();
    };
    const onScroll = () => {
      window.clearTimeout(timerId);
      timerId = window.setTimeout(finish, 120);
    };
    window.addEventListener('scrollend', finish, { once: true });
    window.addEventListener('scroll', onScroll, { passive: true });
    timerId = window.setTimeout(finish, 120);
  });
}

function schemaOptionKey(kind: string | undefined, code: string): string {
  return `${(kind ?? '').trim()}::${code.trim()}`;
}

interface PendingJumpTarget {
  secKey: string;
  fieldId: string | null;
  groupPathKey: string | null;
  xmlPath: string | null;
  itemIndex: number;
  token: number;
}

function extractRepeatableItemIndex(rawXmlPath: string): number {
  const matches = Array.from(rawXmlPath.matchAll(/\[(\d+)\]/g));
  for (let i = matches.length - 1; i >= 0; i--) {
    const num = Number(matches[i][1]);
    if (Number.isInteger(num) && num > 1) return num - 1;
  }
  return 0;
}

function currentLocalIsoDateTime(): string {
  const now = new Date();
  const pad = (n: number) => String(n).padStart(2, '0');
  const y = now.getFullYear();
  const mo = pad(now.getMonth() + 1);
  const d = pad(now.getDate());
  const h = pad(now.getHours());
  const mi = pad(now.getMinutes());
  const s = pad(now.getSeconds());
  return `${y}-${mo}-${d}T${h}:${mi}:${s}`;
}

function minSubtreeSortOrder(node: FieldGroupNode): number {
  const all = collectSubtreeFields(node);
  if (all.length === 0) return Number.MAX_SAFE_INTEGER;
  return Math.min(...all.map((f) => f.sortOrder));
}

const EMPTY_ATTACHMENTS: DocumentAttachmentItem[] = [];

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
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null;
  hasObjectKindHeader: boolean;
  fieldErrors: Record<string, string>;
  containerErrors: Record<string, string>;
  jumpTargetPath?: string | null;
  jumpTargetItemIndex?: number | null;
  readOnly: boolean;
  attachments: DocumentAttachmentItem[];
  normalizedQuery: string;
  expandedGroups: Record<string, boolean>;
  onToggleGroup: (groupKey: string, nextOpen: boolean) => void;
  onContainerValuesChange: (nextValues: SectionValues) => void;
  onUploadAttachment: (sectionCode: string, fieldId: string, file: File) => Promise<boolean>;
  onDeleteAttachment: (attachmentId: number) => Promise<void>;
}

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
  choiceSpecs,
  hasObjectKindHeader,
  fieldErrors,
  containerErrors,
  jumpTargetPath,
  jumpTargetItemIndex,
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
  const containerErrorKey = node.virtualGroup
    ? ''
    : `${secKey}::${node.storagePath.toLowerCase()}`;
  const containerErrorText = containerErrorKey ? containerErrors[containerErrorKey] : undefined;
  const hasErrors = Boolean(containerErrorText) || groupNodeHasErrors(node, secKey, fieldErrors);
  const filledCount = countGroupNodeFilled(
    node,
    sectionCode,
    values,
    baseStoragePath,
    choiceSpecs
  );
  const totalCount = countGroupNodeTotal(
    node,
    sectionCode,
    values,
    baseStoragePath,
    choiceSpecs
  );
  const completed = isGroupNodeComplete(
    node,
    sectionCode,
    values,
    baseStoragePath,
    hasErrors,
    choiceSpecs
  );

  const isOpen =
    normalizedQuery.length > 0 ||
    (expandedGroups[groupKey] ?? (hasErrors || (depth === 0 && index === 0)));

  const cardClass = depth === 0 ? styles.subCard : styles.nestedCard;
  const headerClass = depth === 0 ? styles.subCardHeader : styles.nestedCardHeader;
  const bodyClass = depth === 0 ? styles.subCardBody : styles.nestedCardBody;

  // Универсальный xs:choice по спецификации схемы (без хардкода имён веток).
  // Если choice совпадает с доменным типом объекта (ObjectKind) и верхний блок выбора типа объекта показан,
  // дублирующий переключатель внутри карточки не рендерится — ветка управляется полем «Тип объекта *».
  // Виртуальные контейнеры (например обёртка «Технико-экономические показатели (ТЭП)»)
  // наследуют storagePath родителя для доступа к данным, но не должны дублировать его xs:choice.
  const nodeChoiceSpec = useMemo(
    () => (node.virtualGroup ? null : findChoiceSpecForNode(sectionCode, node.storagePath, choiceSpecs)),
    [node.virtualGroup, sectionCode, node.storagePath, choiceSpecs]
  );
  const showGenericChoiceBar = Boolean(
    nodeChoiceSpec &&
      !nodeChoiceSpec.repeatable &&
      nodeChoiceSpec.branches.length > 1 &&
      !(hasObjectKindHeader && isObjectKindChoiceSpec(nodeChoiceSpec))
  );

  const resolveJumpBranchId = useCallback(
    (spec: FormChoiceGroupSpec): string | null => {
      if (!jumpTargetPath) return null;
      const normalizedJump = jumpTargetPath.toLowerCase();
      const storagePrefix = node.storagePath ? `${node.storagePath.toLowerCase()}.` : '';
      const rel =
        storagePrefix && normalizedJump.startsWith(storagePrefix)
          ? normalizedJump.slice(storagePrefix.length)
          : normalizedJump;
      const firstSeg = rel.split('.')[0];
      if (!firstSeg) return null;
      const matchingBranch = spec.branches.find((b) =>
        b.elements.some((el) => el.toLowerCase() === firstSeg)
      );
      return matchingBranch?.id ?? null;
    },
    [jumpTargetPath, node.storagePath]
  );

  const [selectedChoiceId, setSelectedChoiceId] = useState<string>(() => {
    if (!showGenericChoiceBar || !nodeChoiceSpec) return '';
    return (
      resolveJumpBranchId(nodeChoiceSpec) ??
      resolveActiveChoiceBranchId(nodeChoiceSpec, values, node.storagePath, baseStoragePath)
    );
  });

  // Выбор ветки xs:choice для каждого элемента повторяющегося контейнера (например FinanceSource[])
  const [repeatableChoiceIds, setRepeatableChoiceIds] = useState<Record<number, string>>({});

  // Синхронизируем выбранную ветку при загрузке данных (например после импорта XML),
  // если в данных заполнена ветка, отличная от текущей.
  useEffect(() => {
    if (!showGenericChoiceBar || !nodeChoiceSpec) return;
    const detected = resolveActiveChoiceBranchId(
      nodeChoiceSpec,
      values,
      node.storagePath,
      baseStoragePath
    );
    const hasCurrentBranch = nodeChoiceSpec.branches.some((b) => b.id === selectedChoiceId);
    if (!hasCurrentBranch) {
      setSelectedChoiceId(detected);
      return;
    }
    const currentBranch = nodeChoiceSpec.branches.find((b) => b.id === selectedChoiceId);
    const relParent = relativeStoragePath(node.storagePath, baseStoragePath);
    const currentHasData = currentBranch?.elements.some((el) =>
      isValueFilled(readRelativeValue(values, relParent ? `${relParent}.${el}` : el))
    );
    if (!currentHasData && detected !== selectedChoiceId) {
      const detectedBranch = nodeChoiceSpec.branches.find((b) => b.id === detected);
      const detectedHasData = detectedBranch?.elements.some((el) =>
        isValueFilled(readRelativeValue(values, relParent ? `${relParent}.${el}` : el))
      );
      if (detectedHasData) {
        setSelectedChoiceId(detected);
      }
    }
  }, [showGenericChoiceBar, nodeChoiceSpec, values, node.storagePath, baseStoragePath, selectedChoiceId]);

  // Автопереключение ветки xs:choice при переходе к полю с ошибкой из «Проверки документа».
  useEffect(() => {
    if (!showGenericChoiceBar || !nodeChoiceSpec || !jumpTargetPath) return;
    const matchId = resolveJumpBranchId(nodeChoiceSpec);
    if (!matchId) return;
    if (node.repeatable) {
      const targetIdx = jumpTargetItemIndex ?? 0;
      setRepeatableChoiceIds((prev) =>
        prev[targetIdx] === matchId ? prev : { ...prev, [targetIdx]: matchId }
      );
    } else if (matchId !== selectedChoiceId) {
      setSelectedChoiceId(matchId);
    }
  }, [showGenericChoiceBar, nodeChoiceSpec, jumpTargetPath, jumpTargetItemIndex, node.repeatable, resolveJumpBranchId, selectedChoiceId]);

  const activeChoiceBranch = useMemo(() => {
    if (!showGenericChoiceBar || !nodeChoiceSpec) return null;
    return (
      nodeChoiceSpec.branches.find((b) => b.id === selectedChoiceId) ??
      nodeChoiceSpec.branches[0] ??
      null
    );
  }, [showGenericChoiceBar, nodeChoiceSpec, selectedChoiceId]);

  const choiceLayout = useMemo(() => {
    if (!showGenericChoiceBar || !nodeChoiceSpec || !activeChoiceBranch) {
      return {
        nonChoiceFields: node.fields,
        beforeChoiceChildren: node.children,
        activeChoiceFields: [] as typeof node.fields,
        activeChoiceChildren: [] as FieldGroupNode[],
        afterChoiceChildren: [] as FieldGroupNode[],
      };
    }

    const allChoiceElements = new Set(
      nodeChoiceSpec.branches.flatMap((b) => b.elements.map((el) => el.toLowerCase()))
    );
    const activeElements = new Set(activeChoiceBranch.elements.map((el) => el.toLowerCase()));

    const fieldElementName = (field: (typeof node.fields)[number]): string => {
      const rel = relativePathFrom(sectionCode, canonicalFieldPath(field), node.storagePath);
      return rel.split('.')[0]?.toLowerCase() ?? '';
    };

    const nonChoiceFields: typeof node.fields = [];
    const activeChoiceFields: typeof node.fields = [];
    let minChoiceOrder = Number.MAX_SAFE_INTEGER;

    for (const field of node.fields) {
      const elName = fieldElementName(field);
      if (allChoiceElements.has(elName)) {
        minChoiceOrder = Math.min(minChoiceOrder, field.sortOrder);
        if (activeElements.has(elName)) {
          activeChoiceFields.push(field);
        }
      } else {
        nonChoiceFields.push(field);
      }
    }

    const nonChoiceChildren: FieldGroupNode[] = [];
    const activeChoiceChildren: FieldGroupNode[] = [];

    for (const child of node.children) {
      const rawLower = child.rawName.toLowerCase();
      if (allChoiceElements.has(rawLower)) {
        minChoiceOrder = Math.min(minChoiceOrder, minSubtreeSortOrder(child));
        if (activeElements.has(rawLower)) {
          activeChoiceChildren.push(child);
        }
      } else {
        nonChoiceChildren.push(child);
      }
    }

    const beforeChoiceChildren: FieldGroupNode[] = [];
    const afterChoiceChildren: FieldGroupNode[] = [];
    for (const child of nonChoiceChildren) {
      if (minSubtreeSortOrder(child) > minChoiceOrder) {
        afterChoiceChildren.push(child);
      } else {
        beforeChoiceChildren.push(child);
      }
    }

    return {
      nonChoiceFields,
      beforeChoiceChildren,
      activeChoiceFields,
      activeChoiceChildren,
      afterChoiceChildren,
    };
  }, [showGenericChoiceBar, nodeChoiceSpec, activeChoiceBranch, node.fields, node.children, node.storagePath, sectionCode]);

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
    // Переиндексируем выбранные ветки xs:choice оставшихся элементов, чтобы удалённый элемент не подменял ветку соседа
    setRepeatableChoiceIds((prev) => {
      const shifted: Record<number, string> = {};
      for (const [keyStr, branchId] of Object.entries(prev)) {
        const idx = Number(keyStr);
        if (idx < itemIdx) shifted[idx] = branchId;
        else if (idx > itemIdx) shifted[idx - 1] = branchId;
      }
      return shifted;
    });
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

  const handleSelectChoiceBranch = (branchId: string) => {
    if (!nodeChoiceSpec || branchId === activeChoiceBranch?.id) return;
    const otherElements = nodeChoiceSpec.branches
      .filter((b) => b.id !== branchId)
      .flatMap((b) => b.elements);
    const cleaned = clearChoiceBranchElements(
      values,
      node.storagePath,
      baseStoragePath,
      otherElements
    );
    onContainerValuesChange(cleaned);
    setSelectedChoiceId(branchId);
  };

  const renderChildCard = (
    child: FieldGroupNode,
    childIdx: number,
    containerVals: SectionValues,
    childBasePath: string,
    onChildValsChange: (next: SectionValues) => void,
    keySuffix = ''
  ) => (
    <GroupTreeCard
      key={`${child.pathKey}${keySuffix}`}
      node={child}
      depth={depth + 1}
      index={childIdx}
      sectionCode={sectionCode}
      secKey={secKey}
      schemaCode={schemaCode}
      values={containerVals}
      baseStoragePath={childBasePath}
      repeatablePaths={repeatablePaths}
      choiceSpecs={choiceSpecs}
      hasObjectKindHeader={hasObjectKindHeader}
      fieldErrors={fieldErrors}
      containerErrors={containerErrors}
      jumpTargetPath={jumpTargetPath}
      jumpTargetItemIndex={jumpTargetItemIndex}
      readOnly={readOnly}
      attachments={attachments}
      normalizedQuery={normalizedQuery}
      expandedGroups={expandedGroups}
      onToggleGroup={onToggleGroup}
      onContainerValuesChange={onChildValsChange}
      onUploadAttachment={onUploadAttachment}
      onDeleteAttachment={onDeleteAttachment}
    />
  );

  const renderChoiceBar = () =>
    showGenericChoiceBar && nodeChoiceSpec ? (
      <div className={styles.choiceBar} role="radiogroup" aria-label={`Выбор варианта: ${node.title}`}>
        <span className={styles.choiceBarLabel}>Вариант заполнения:</span>
        <div className={styles.choicePills}>
          {nodeChoiceSpec.branches.map((branch) => {
            const active = activeChoiceBranch?.id === branch.id;
            return (
              <button
                key={branch.id}
                type="button"
                role="radio"
                aria-checked={active}
                disabled={readOnly}
                title={formatChoiceBranchTooltip(branch)}
                className={`${styles.choicePill} ${active ? styles.choicePillActive : ''}`}
                onClick={() => handleSelectChoiceBranch(branch.id)}
              >
                {formatChoiceBranchLabel(branch)}
              </button>
            );
          })}
        </div>
      </div>
    ) : null;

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
            {filledCount}/{totalCount}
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
          {containerErrorText && (
            <p className={styles.groupErrorBanner} role="alert">
              {containerErrorText}
            </p>
          )}
          {node.repeatable ? (
            <div className={styles.repeatableList}>
              {displayedItems.length === 0 ? (
                <div className={styles.inlineTableEmpty}>Элементы не добавлены</div>
              ) : (
                displayedItems.map((itemObj, itemIdx) => {
                  // Поддержка xs:choice внутри повторяемых контейнеров (например FinanceSource)
                  const itemChoiceId =
                    showGenericChoiceBar && nodeChoiceSpec
                      ? repeatableChoiceIds[itemIdx] ??
                        resolveActiveChoiceBranchId(nodeChoiceSpec, itemObj, '', '')
                      : '';
                  const itemActiveBranch =
                    showGenericChoiceBar && nodeChoiceSpec
                      ? nodeChoiceSpec.branches.find((b) => b.id === itemChoiceId) ??
                        nodeChoiceSpec.branches[0] ??
                        null
                      : null;
                  const allItemChoiceEls =
                    showGenericChoiceBar && nodeChoiceSpec
                      ? new Set(
                          nodeChoiceSpec.branches.flatMap((b) =>
                            b.elements.map((el) => el.toLowerCase())
                          )
                        )
                      : null;
                  const activeItemChoiceEls = itemActiveBranch
                    ? new Set(itemActiveBranch.elements.map((el) => el.toLowerCase()))
                    : null;
                  const visibleItemFields =
                    allItemChoiceEls && activeItemChoiceEls
                      ? node.fields.filter((f) => {
                          const fRel = relativePathFrom(
                            sectionCode,
                            canonicalFieldPath(f),
                            node.storagePath
                          );
                          const firstSeg = fRel.split('.')[0]?.toLowerCase() ?? '';
                          return !allItemChoiceEls.has(firstSeg) || activeItemChoiceEls.has(firstSeg);
                        })
                      : node.fields;
                  const visibleItemChildren =
                    allItemChoiceEls && activeItemChoiceEls
                      ? node.children.filter((c) => {
                          const raw = c.rawName.toLowerCase();
                          return !allItemChoiceEls.has(raw) || activeItemChoiceEls.has(raw);
                        })
                      : node.children;

                  return (
                    <div
                      key={itemIdx}
                      className={styles.repeatableItemCard}
                      data-item-index={itemIdx}
                    >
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
                        {showGenericChoiceBar && nodeChoiceSpec && (
                          <div
                            className={styles.choiceBar}
                            role="radiogroup"
                            aria-label={`Выбор варианта: ${node.title} #${itemIdx + 1}`}
                          >
                            <span className={styles.choiceBarLabel}>Вариант заполнения:</span>
                            <div className={styles.choicePills}>
                              {nodeChoiceSpec.branches.map((branch) => {
                                const active = itemActiveBranch?.id === branch.id;
                                return (
                                  <button
                                    key={branch.id}
                                    type="button"
                                    role="radio"
                                    aria-checked={active}
                                    disabled={readOnly}
                                    title={formatChoiceBranchTooltip(branch)}
                                    className={`${styles.choicePill} ${active ? styles.choicePillActive : ''}`}
                                    onClick={() => {
                                      if (active) return;
                                      const otherEls = nodeChoiceSpec.branches
                                        .filter((b) => b.id !== branch.id)
                                        .flatMap((b) => b.elements);
                                      const cleanedItem = clearChoiceBranchElements(
                                        itemObj,
                                        '',
                                        '',
                                        otherEls
                                      );
                                      handleRepeatableItemUpdate(itemIdx, cleanedItem);
                                      setRepeatableChoiceIds((prev) => ({
                                        ...prev,
                                        [itemIdx]: branch.id,
                                      }));
                                    }}
                                  >
                                    {formatChoiceBranchLabel(branch)}
                                  </button>
                                );
                              })}
                            </div>
                          </div>
                        )}

                        {visibleItemFields.map((field) => {
                          const rel = relativePathFrom(
                            sectionCode,
                            canonicalFieldPath(field),
                            node.storagePath
                          );
                          return (
                            <FieldRenderer
                              key={`${field.fieldId}-${itemIdx}`}
                              field={field}
                              schemaCode={schemaCode}
                              value={readRelativeValue(itemObj, rel)}
                              errorText={fieldErrors[`${secKey}::${field.fieldId.toLowerCase()}`]}
                              readOnly={readOnly}
                              repeatableLeaf={isFieldRepeatableLeaf(field, repeatablePaths)}
                              attachments={attachments}
                              onChange={(next) =>
                                handleRepeatableItemUpdate(
                                  itemIdx,
                                  writeRelativeValue(itemObj, rel, next)
                                )
                              }
                              onUploadAttachment={(fId, file) =>
                                onUploadAttachment(sectionCode, fId, file)
                              }
                              onDeleteAttachment={onDeleteAttachment}
                            />
                          );
                        })}

                        {visibleItemChildren.map((child, childIdx) =>
                          renderChildCard(
                            child,
                            childIdx,
                            itemObj,
                            node.storagePath,
                            (nextItemObj) => handleRepeatableItemUpdate(itemIdx, nextItemObj),
                            `-${itemIdx}`
                          )
                        )}
                      </div>
                    </div>
                  );
                })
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
              {choiceLayout.nonChoiceFields.map((field) => {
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

              {choiceLayout.beforeChoiceChildren.map((child, childIdx) =>
                renderChildCard(child, childIdx, values, baseStoragePath, onContainerValuesChange)
              )}

              {renderChoiceBar()}

              {choiceLayout.activeChoiceFields.map((field) => {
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

              {choiceLayout.activeChoiceChildren.map((child, childIdx) =>
                renderChildCard(child, childIdx, values, baseStoragePath, onContainerValuesChange)
              )}

              {choiceLayout.afterChoiceChildren.map((child, childIdx) =>
                renderChildCard(child, childIdx, values, baseStoragePath, onContainerValuesChange)
              )}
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
  const [schemaVersions, setSchemaVersions] = useState<SchemaVersionItem[]>([]);
  const [attachments, setAttachments] = useState<DocumentAttachmentItem[]>([]);

  const isViewer = Boolean(
    currentUser && currentUser.role !== 'OrgAdmin' && currentUser.role !== 'Editor'
  );
  const isProjectArchived = Boolean(details?.projectIsArchived);
  const readOnly = isViewer || details?.document.status === 'archived' || isProjectArchived;
  const [switchingSchema, setSwitchingSchema] = useState(false);
  const effectiveReadOnly = readOnly || switchingSchema;

  const [sectionData, setSectionData] = useState<Record<string, SectionValues>>({});
  const [objectInfo, setObjectInfo] = useState<DocumentObjectInfo | null>(null);
  const [participants, setParticipants] = useState<DocumentParticipant[]>([]);
  const [docTitle, setDocTitle] = useState('');
  const [titleError, setTitleError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [containerErrors, setContainerErrors] = useState<Record<string, string>>({});
  const [expandedSections, setExpandedSections] = useState<Record<string, boolean>>({});
  const [expandedGroups, setExpandedGroups] = useState<Record<string, boolean>>({});
  const [activeSectionCode, setActiveSectionCode] = useState<string>('');
  const [activeGroupKey, setActiveGroupKey] = useState<string>('');
  const [searchQuery, setSearchQuery] = useState('');
  const [pendingJump, setPendingJump] = useState<PendingJumpTarget | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saveStatus, setSaveStatus] = useState<SaveStatus>('idle');

  const dirtySectionsRef = useRef<Set<string>>(new Set());
  const autoDefaultSectionsRef = useRef<Set<string>>(new Set());
  const sectionRevRef = useRef<Map<string, number>>(new Map());
  const objectDirtyRef = useRef(false);
  const objectRevRef = useRef(0);
  const titleDirtyRef = useRef(false);
  const titleRevRef = useRef(0);
  const docTitleRef = useRef('');
  const detailsRef = useRef<DocumentDetails | null>(null);
  const objectInfoRef = useRef<DocumentObjectInfo | null>(null);
  const sectionDataRef = useRef<Record<string, SectionValues>>({});
  const sectionsRef = useRef<FormSection[]>([]);
  const autosaveTimerRef = useRef<number | null>(null);
  const inFlightFlushRef = useRef<Promise<boolean> | null>(null);
  const scrollOpRef = useRef(0);
  const jumpTokenRef = useRef(0);
  const mountedRef = useRef(true);

  const titleInputId = useId();
  const titleErrorId = useId();
  const schemaSelectId = useId();

  useEffect(() => {
    sectionDataRef.current = sectionData;
  }, [sectionData]);

  useEffect(() => {
    objectInfoRef.current = objectInfo;
  }, [objectInfo]);

  useEffect(() => {
    docTitleRef.current = docTitle;
  }, [docTitle]);

  useEffect(() => {
    detailsRef.current = details;
  }, [details]);

  useEffect(() => {
    const activeTitle = docTitle.trim() || details?.document.title;
    document.title = activeTitle
      ? `${activeTitle} — Редактор | Memorandum`
      : 'Редактор пояснительной записки | Memorandum';
  }, [docTitle, details?.document.title]);

  // Загрузка карточки документа, манифеста формы, вложений и последних ошибок проверки
  useEffect(() => {
    let active = true;
    // Полный сброс состояния и рефов при переключении между документами (/documents/1/edit -> /documents/2/edit)
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
      autosaveTimerRef.current = null;
    }
    dirtySectionsRef.current.clear();
    autoDefaultSectionsRef.current.clear();
    sectionRevRef.current.clear();
    objectDirtyRef.current = false;
    objectRevRef.current = 0;
    titleDirtyRef.current = false;
    titleRevRef.current = 0;
    setFieldErrors({});
    setContainerErrors({});
    setNotice(null);
    setSearchQuery('');
    setExpandedGroups({});
    setActiveGroupKey('');
    setPendingJump(null);
    setSaveStatus('idle');
    setSwitchingSchema(false);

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
      setDocTitle(docDetails.document.title);
      titleDirtyRef.current = false;
      setTitleError(null);
      setObjectInfo(docDetails.object);
      setParticipants(docDetails.participants ?? []);

      const [manifestRes, attachmentsRes, checksRes, schemasRes] = await Promise.all([
        getFormManifest(docDetails.document.schemaCode, docDetails.document.kind),
        getDocumentAttachments(documentId),
        getDocumentChecks(documentId),
        getSchemaVersions(),
      ]);
      if (!active) return;

      if (manifestRes.ok) {
        setManifest(manifestRes.data);
      } else {
        setError(manifestRes.error);
      }

      if (attachmentsRes.ok) {
        setAttachments(attachmentsRes.data);
      } else {
        setAttachments([]);
      }

      if (schemasRes.ok) {
        setSchemaVersions(schemasRes.data);
      }

      // Подгружаем ошибки последней проверки для подсветки полей и составных блоков
      if (checksRes.ok && checksRes.data.length > 0) {
        const latest = checksRes.data[0];
        const nextErrors: Record<string, string> = {};
        const nextContainerErrors: Record<string, string> = {};
        for (const err of latest.errors) {
          const errSec = err.section.toLowerCase();
          if (err.fieldId) {
            nextErrors[`${errSec}::${err.fieldId.toLowerCase()}`] = err.message;
          } else if (err.xmlPath) {
            const norm = normalizeXmlPath(err.xmlPath);
            const segs = norm.split('/').filter(Boolean);
            const stripped = errSec && segs[0]?.toLowerCase() === errSec ? segs.slice(1) : segs;
            const storageKey = stripped.join('.').toLowerCase();
            if (storageKey) {
              const targetSec =
                errSec ||
                (manifestRes.ok
                  ? manifestRes.data.sections
                      .find((s) =>
                        s.fields.some((f) =>
                          normalizeXmlPath(f.xmlPath)
                            .toLowerCase()
                            .startsWith(`${norm.toLowerCase()}/`)
                        )
                      )
                      ?.code.toLowerCase() ?? ''
                  : '');
              if (targetSec) {
                nextContainerErrors[`${targetSec}::${storageKey}`] = err.message;
              }
            }
          }
        }
        setFieldErrors(nextErrors);
        setContainerErrors(nextContainerErrors);
      } else {
        setFieldErrors({});
        setContainerErrors({});
      }

      // Инициализация значений разделов (с восстановлением резервной копии после 401/навигации)
      const initialData: Record<string, SectionValues> = {};
      for (const sec of docDetails.sections) {
        initialData[sec.code.toLowerCase()] = parseSectionJson(sec.dataJson, sec.code);
      }

      try {
        const backupRaw = sessionStorage.getItem(draftBackupKey(documentId));
        if (backupRaw) {
          const parsed: unknown = JSON.parse(backupRaw);
          if (
            parsed &&
            typeof parsed === 'object' &&
            '__v2' in parsed &&
            (parsed as { __v2?: unknown }).__v2 === true
          ) {
            const v2 = parsed as {
              __v2: true;
              sections?: Record<string, SectionValues>;
              objectInfo?: DocumentObjectInfo;
              docTitle?: string;
            };
            // Заменяем целиком только грязные разделы (без shallow-merge поверх серверных ключей,
            // чтобы не воскрешать удалённые ветки xs:choice).
            if (v2.sections && typeof v2.sections === 'object') {
              Object.entries(v2.sections).forEach(([code, vals]) => {
                initialData[code] = vals;
                dirtySectionsRef.current.add(code);
              });
            }
            if (v2.objectInfo && typeof v2.objectInfo === 'object') {
              setObjectInfo(v2.objectInfo);
              objectDirtyRef.current = true;
            }
            if (typeof v2.docTitle === 'string' && v2.docTitle.trim()) {
              setDocTitle(v2.docTitle);
              titleDirtyRef.current = true;
            }
          } else if (parsed && typeof parsed === 'object') {
            Object.entries(parsed as Record<string, SectionValues>).forEach(([code, vals]) => {
              initialData[code] = vals;
              dirtySectionsRef.current.add(code);
            });
          }
          sessionStorage.removeItem(draftBackupKey(documentId));
        }
      } catch {
        // Игнорируем поврежденный бэкап
      }

      // Универсальная автоподстановка XSD defaultValues, версии схемы и даты формирования XML (ExportDateTime).
      // Отслеживаем отдельно в autoDefaultSectionsRef, чтобы не вызывать ложный beforeunload до реальных правок.
      if (
        manifestRes.ok &&
        !isViewer &&
        docDetails.document.status !== 'archived' &&
        !docDetails.projectIsArchived &&
        docDetails.document.status !== 'verified'
      ) {
        const schemaCodeVal = docDetails.document.schemaCode?.trim() || '';
        const isDecimalCode = /^\d+(\.\d{1,2})?$/.test(schemaCodeVal);
        const manifestDefaults = manifestRes.data.defaultValues ?? {};

        for (const sec of manifestRes.data.sections) {
          const secKey = sec.code.toLowerCase();
          let secVals = initialData[secKey] ?? {};
          let changed = false;

          for (const field of sec.fields) {
            const fPath = canonicalFieldPath(field);
            const cur = readFieldValue(secVals, sec.code, fPath);
            if (isValueFilled(cur)) continue;

            const xmlLower = (field.xmlPath ?? '').toLowerCase();
            const xsdDefault =
              manifestDefaults[field.xmlPath] ??
              Object.entries(manifestDefaults).find(
                ([k]) => k.toLowerCase() === xmlLower
              )?.[1];

            if (xmlLower.endsWith('/meta/file/version')) {
              const nextVer = isDecimalCode ? schemaCodeVal : xsdDefault || schemaCodeVal;
              if (nextVer) {
                secVals = writeFieldValue(secVals, sec.code, fPath, nextVer);
                changed = true;
              }
            } else if (xsdDefault) {
              secVals = writeFieldValue(secVals, sec.code, fPath, xsdDefault);
              changed = true;
            } else if (xmlLower.endsWith('/meta/file/type')) {
              secVals = writeFieldValue(secVals, sec.code, fPath, 'ПЗ');
              changed = true;
            } else if (field.required && field.kind === 'Date' && field.format?.toLowerCase() === 'datetime') {
              secVals = writeFieldValue(secVals, sec.code, fPath, currentLocalIsoDateTime());
              changed = true;
            }
          }

          if (changed) {
            initialData[secKey] = secVals;
            autoDefaultSectionsRef.current.add(secKey);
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

    const saveDraftBackup = () => {
      const hasDirty =
        dirtySectionsRef.current.size > 0 || objectDirtyRef.current || titleDirtyRef.current;
      if (!hasDirty) return;
      try {
        const dirtySecs: Record<string, SectionValues> = {};
        for (const code of dirtySectionsRef.current) {
          dirtySecs[code] = sectionDataRef.current[code] ?? {};
        }
        sessionStorage.setItem(
          draftBackupKey(documentId),
          JSON.stringify({
            __v2: true,
            sections: Object.keys(dirtySecs).length > 0 ? dirtySecs : undefined,
            objectInfo: objectDirtyRef.current ? objectInfoRef.current ?? undefined : undefined,
            docTitle: titleDirtyRef.current ? docTitleRef.current : undefined,
          })
        );
      } catch {
        // ignore
      }
    };

    mountedRef.current = true;
    const handleBeforeUnload = (event: BeforeUnloadEvent) => {
      if (dirtySectionsRef.current.size > 0 || objectDirtyRef.current || titleDirtyRef.current) {
        saveDraftBackup();
        event.preventDefault();
        event.returnValue = '';
      }
    };
    window.addEventListener('beforeunload', handleBeforeUnload);

    return () => {
      active = false;
      mountedRef.current = false;
      window.removeEventListener('beforeunload', handleBeforeUnload);
      if (autosaveTimerRef.current !== null) {
        window.clearTimeout(autosaveTimerRef.current);
      }
      saveDraftBackup();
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

  useEffect(() => {
    sectionsRef.current = sections;
  }, [sections]);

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
          choiceSpecs: manifest?.choiceSpecs,
        })
      );
    }
    return map;
  }, [sections, manifest?.repeatablePaths, manifest?.choiceSpecs, activeObjectBranch]);

  const singleSectionTree = useMemo(() => {
    if (sections.length !== 1) return null;
    return sectionTrees.get(sections[0].code.toLowerCase()) ?? null;
  }, [sections, sectionTrees]);

  // Фаза 1 перехода из «Проверки документа» (?section=...&field=...&xmlPath=...):
  // определяем целевой раздел, поле или составной контейнер, раскрываем все родительские блоки.
  useEffect(() => {
    if (loading || sections.length === 0) return;
    const rawSection = searchParams.get('section')?.trim() || '';
    const rawField = searchParams.get('field')?.trim() || '';
    const rawXmlPath = searchParams.get('xmlPath')?.trim() || '';
    if (!rawSection && !rawField && !rawXmlPath) return;

    const normalizedXml = normalizeXmlPath(rawXmlPath);
    const normalizedXmlLower = normalizedXml.toLowerCase();
    const itemIndex = extractRepeatableItemIndex(rawXmlPath);
    setSearchQuery('');

    let ownerSection: FormSection | undefined;
    let resolvedFieldId: string | null = null;

    if (rawField) {
      const lowerRaw = rawField.toLowerCase();
      // Поддержка переходов к полям ObjectFieldsBlock (object.address, object.name и др.),
      // которых нет в manifest.sections[0].fields
      const objectFieldAliases: Record<string, string> = {
        'object.objectname': 'object.name',
        'object.name': 'object.name',
        'object.worktype': 'object.workType',
        'object.objectkind': 'object.objectKind',
        'object.addresstext': 'object.address',
        'object.address': 'object.address',
        'object.regioncode': 'object.region',
        'object.region': 'object.region',
        'object.oktmocode': 'object.oktmo',
        'object.oktmo': 'object.oktmo',
      };
      if (objectFieldAliases[lowerRaw]) {
        ownerSection =
          sections.find((s) => s.code.toLowerCase() === 'object') ?? sections[0];
        resolvedFieldId = objectFieldAliases[lowerRaw];
      } else {
        for (const sec of sections) {
          const matched = sec.fields.find(
            (f) =>
              f.fieldId.toLowerCase() === lowerRaw ||
              canonicalFieldPath(f).toLowerCase() === lowerRaw
          );
          if (matched) {
            ownerSection = sec;
            resolvedFieldId = matched.fieldId;
            break;
          }
        }
      }
    }

    if (!ownerSection && normalizedXmlLower) {
      // Сначала точное совпадение листового поля (или mixed #text)
      for (const sec of sections) {
        const exactField = sec.fields.find((f) => {
          const xp = normalizeXmlPath(f.xmlPath).toLowerCase();
          return xp === normalizedXmlLower || xp === `${normalizedXmlLower}/#text`;
        });
        if (exactField) {
          ownerSection = sec;
          resolvedFieldId = exactField.fieldId;
          break;
        }
      }

      // Если XPath указывает на составной контейнер (например /Construction[1]/DesignerNote[1])
      if (!ownerSection) {
        ownerSection = sections.find((sec) =>
          sec.fields.some((f) =>
            normalizeXmlPath(f.xmlPath).toLowerCase().startsWith(`${normalizedXmlLower}/`)
          )
        );
      }
    }

    if (!ownerSection && rawSection) {
      ownerSection = sections.find(
        (s) => s.code.toLowerCase() === rawSection.toLowerCase()
      );
    }

    const secKey = (ownerSection?.code || rawSection || sections[0]?.code || '').toLowerCase();
    let deepestGroupPathKey: string | null = null;

    if (secKey) {
      setExpandedSections((prev) => ({ ...prev, [secKey]: true }));
      setActiveSectionCode(secKey);

      const tree = sectionTrees.get(secKey);
      if (tree) {
        let ancestorKeys: string[] = [];
        if (resolvedFieldId) {
          ancestorKeys = findFieldGroupAncestorKeys(tree.groups, resolvedFieldId);
        }
        if (ancestorKeys.length === 0 && normalizedXml) {
          ancestorKeys = findGroupAncestorKeysByXmlPath(
            tree.groups,
            ownerSection?.code || secKey,
            normalizedXml
          );
        }

        if (ancestorKeys.length > 0) {
          setExpandedGroups((prev) => {
            const next = { ...prev };
            for (const pathKey of ancestorKeys) {
              next[`${secKey}::${pathKey}`] = true;
            }
            return next;
          });
          setActiveGroupKey(`${secKey}::${ancestorKeys[0]}`);
          deepestGroupPathKey = ancestorKeys[ancestorKeys.length - 1];
        }
      }
    }

    setPendingJump({
      secKey,
      fieldId: resolvedFieldId,
      groupPathKey: deepestGroupPathKey,
      xmlPath: normalizedXml || null,
      itemIndex,
      token: ++jumpTokenRef.current,
    });
    setSearchParams({}, { replace: true });
  }, [loading, sections, sectionTrees, searchParams, setSearchParams]);

  // Фаза 2 перехода: после коммита раскрытых блоков выполняем скролл (с ожиданием завершения)
  // и устанавливаем фокус с { preventScroll: true } и подсветкой.
  useEffect(() => {
    if (!pendingJump) return;
    let cancelled = false;
    let raf1 = 0;
    let raf2 = 0;
    let highlightTimer = 0;

    raf1 = window.requestAnimationFrame(() => {
      raf2 = window.requestAnimationFrame(() => {
        if (cancelled) return;
        const { secKey, fieldId, groupPathKey, itemIndex } = pendingJump;
        const candidates: Array<Element | null> = [];
        if (fieldId) {
          const allMatches = Array.from(
            document.querySelectorAll(`[data-field-id="${CSS.escape(fieldId)}"]`)
          );
          if (itemIndex > 0 && allMatches[itemIndex]) {
            candidates.push(allMatches[itemIndex]);
          } else if (allMatches.length > 0) {
            candidates.push(allMatches[0]);
          }
        }
        if (groupPathKey && secKey) {
          const groupEl = document.getElementById(groupAnchorId(secKey, groupPathKey));
          if (groupEl && itemIndex > 0) {
            const itemCard = groupEl.querySelector(`[data-item-index="${itemIndex}"]`);
            if (itemCard) candidates.push(itemCard);
          }
          candidates.push(groupEl);
        }
        if (secKey) {
          candidates.push(document.getElementById(`section-${secKey}`));
        }

        const targetEl = candidates.find((el): el is Element => el !== null) ?? null;
        setPendingJump(null);
        if (!targetEl) return;

        const opId = ++scrollOpRef.current;
        void (async () => {
          await scrollIntoViewAsync(targetEl, { behavior: 'smooth', block: 'center' });
          if (cancelled || opId !== scrollOpRef.current) return;

          targetEl.classList.add(styles.jumpHighlight);
          highlightTimer = window.setTimeout(() => {
            targetEl.classList.remove(styles.jumpHighlight);
          }, 2200);

          const focusable = targetEl.querySelector<HTMLElement>(
            'input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled])'
          );
          if (focusable) {
            focusable.focus({ preventScroll: true });
          } else if (targetEl instanceof HTMLElement) {
            targetEl.tabIndex = -1;
            targetEl.focus({ preventScroll: true });
          }
        })();
      });
    });

    return () => {
      cancelled = true;
      window.cancelAnimationFrame(raf1);
      window.cancelAnimationFrame(raf2);
      window.clearTimeout(highlightTimer);
    };
  }, [pendingJump]);

  // Сохранение изменённых сведений об объекте и разделов (с защитой от параллельных вызовов)
  const flushDirtySections = useCallback(async (includeAutoDefaults = false): Promise<boolean> => {
    if (readOnly) return true;
    while (inFlightFlushRef.current) {
      await inFlightFlushRef.current;
    }

    if (includeAutoDefaults && autoDefaultSectionsRef.current.size > 0) {
      for (const secCode of autoDefaultSectionsRef.current) {
        dirtySectionsRef.current.add(secCode);
      }
      autoDefaultSectionsRef.current.clear();
    }

    const dirtyCodes = Array.from(dirtySectionsRef.current);
    const hasObjectChanges = objectDirtyRef.current && objectInfoRef.current !== null;
    const hasTitleChanges = titleDirtyRef.current;
    if (dirtyCodes.length === 0 && !hasObjectChanges && !hasTitleChanges) return true;

    const runFlush = async (): Promise<boolean> => {
      setSaveStatus('saving');
      setError(null);

      if (hasTitleChanges) {
        const sentTitleRev = titleRevRef.current;
        const trimmedTitle = docTitleRef.current.trim();
        if (!trimmedTitle) {
          setTitleError('Введите название документа');
          setSaveStatus('error');
          return false;
        }
        if (trimmedTitle === detailsRef.current?.document.title) {
          if (titleRevRef.current === sentTitleRev) {
            titleDirtyRef.current = false;
          }
          setTitleError(null);
        } else {
          const titleRes = await updateDocument(documentId, { title: trimmedTitle });
          if (!mountedRef.current) return false;
          if (!titleRes.ok) {
            if (titleRes.status === 401) {
              // Редирект с сохранением returnUrl и уведомлением делает глобальный unauthorizedHandler в DashboardLayout
              return false;
            }
            setTitleError(titleRes.error);
            setSaveStatus('error');
            return false;
          }
          setTitleError(null);
          setDetails(titleRes.data);
          // Не перезаписываем заголовок, если пользователь успел ввести новые символы во время PATCH
          if (titleRevRef.current === sentTitleRev) {
            titleDirtyRef.current = false;
            setDocTitle(titleRes.data.document.title);
          }
        }
      }

      if (hasObjectChanges && objectInfoRef.current) {
        const sentObjectRev = objectRevRef.current;
        const objRes = await updateDocumentObject(documentId, objectInfoRef.current);
        if (!mountedRef.current) return false;
        if (!objRes.ok) {
          if (objRes.status === 401) {
            return false;
          }
          setError(objRes.error);
          setSaveStatus('error');
          return false;
        }
        if (objectRevRef.current === sentObjectRev) {
          objectDirtyRef.current = false;
        }
        setDetails(objRes.data);

        // После смены типа объекта перепроверяем первый раздел (через актуальный sectionsRef), чтобы убрать устаревшие ошибки прошлой ветки.
        const firstSec = sectionsRef.current[0]?.code.toLowerCase();
        if (firstSec && !dirtyCodes.includes(firstSec)) {
          const checkRes = await validateDocumentSection(documentId, firstSec);
          const checkErrors = checkRes.ok && Array.isArray(checkRes.data?.errors) ? checkRes.data.errors : null;
          if (mountedRef.current && checkErrors) {
            setFieldErrors((prev) => {
              const next: Record<string, string> = {};
              for (const [key, msg] of Object.entries(prev)) {
                if (!key.startsWith(`${firstSec}::`)) next[key] = msg;
              }
              for (const err of checkErrors) {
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
        const sentRev = sectionRevRef.current.get(code) ?? 0;
        const values = sectionDataRef.current[code] ?? {};
        const payload = Object.keys(values).length > 0 ? JSON.stringify(values) : null;
        const res = await saveDocumentSection(documentId, code, payload);
        if (!mountedRef.current) return false;

        if (!res.ok) {
          allOk = false;
          if (res.status === 401) {
            try {
              const dirtySecs: Record<string, SectionValues> = {};
              for (const dc of dirtySectionsRef.current) {
                dirtySecs[dc] = sectionDataRef.current[dc] ?? {};
              }
              sessionStorage.setItem(
                draftBackupKey(documentId),
                JSON.stringify({
                  __v2: true,
                  sections: dirtySecs,
                  objectInfo: objectDirtyRef.current ? objectInfoRef.current ?? undefined : undefined,
                  docTitle: titleDirtyRef.current ? docTitleRef.current : undefined,
                })
              );
            } catch {
              // ignore
            }
            return false;
          }
          setError(res.error);
          setSaveStatus('error');
          return false;
        }

        // Сбрасываем dirty только если за время сетевого запроса в раздел не вносились новые правки.
        if ((sectionRevRef.current.get(code) ?? 0) === sentRev) {
          dirtySectionsRef.current.delete(code);
        }

        // Быстрая проверка раздела для мгновенной подсветки ошибок полей и контейнеров
        const checkRes = await validateDocumentSection(documentId, code);
        if (!mountedRef.current) return true;
        const secCheckErrors =
          checkRes.ok && Array.isArray(checkRes.data?.errors) ? checkRes.data.errors : null;
        if (secCheckErrors && (sectionRevRef.current.get(code) ?? 0) === sentRev) {
          setFieldErrors((prev) => {
            const next: Record<string, string> = {};
            for (const [key, msg] of Object.entries(prev)) {
              if (!key.startsWith(`${code}::`)) next[key] = msg;
            }
            for (const err of secCheckErrors) {
              if (err.fieldId) {
                next[`${code}::${err.fieldId.toLowerCase()}`] = err.message;
              }
            }
            return next;
          });
          setContainerErrors((prev) => {
            const next: Record<string, string> = {};
            for (const [key, msg] of Object.entries(prev)) {
              if (!key.startsWith(`${code}::`)) next[key] = msg;
            }
            for (const err of secCheckErrors) {
              if (!err.fieldId && err.xmlPath) {
                const segs = normalizeXmlPath(err.xmlPath).split('/').filter(Boolean);
                const stripped = segs[0]?.toLowerCase() === code ? segs.slice(1) : segs;
                const storageKey = stripped.join('.').toLowerCase();
                if (storageKey) {
                  next[`${code}::${storageKey}`] = err.message;
                }
              }
            }
            return next;
          });
        }
      }

      if (allOk && mountedRef.current) {
        const stillDirty =
          dirtySectionsRef.current.size > 0 || objectDirtyRef.current || titleDirtyRef.current;
        if (!stillDirty) {
          try {
            sessionStorage.removeItem(draftBackupKey(documentId));
          } catch {
            // ignore
          }
        }
        setSaveStatus(stillDirty ? 'dirty' : 'saved');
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
  }, [documentId, readOnly]);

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
      if (effectiveReadOnly) return;
      const key = sectionCode.toLowerCase();
      const prevValues = sectionDataRef.current[key] ?? {};
      sectionRevRef.current.set(key, (sectionRevRef.current.get(key) ?? 0) + 1);
      setSectionData((prev) => ({
        ...prev,
        [key]: nextValues,
      }));
      // Снимаем серверную ошибку ТОЛЬКО для тех полей, чьё значение реально изменилось при этой правке,
      // чтобы редактирование поля Б не скрывало ошибку формата на нетронутом поле А.
      setFieldErrors((prev) => {
        const sec = sectionsRef.current.find((s) => s.code.toLowerCase() === key);
        if (!sec) return prev;
        let changed = false;
        const next: Record<string, string> = {};
        for (const [errKey, msg] of Object.entries(prev)) {
          if (errKey.startsWith(`${key}::`)) {
            const fid = errKey.slice(key.length + 2);
            const matched = sec.fields.find((f) => f.fieldId.toLowerCase() === fid);
            if (matched) {
              const fPath = canonicalFieldPath(matched);
              const oldVal = readFieldValue(prevValues, sec.code, fPath);
              const newVal = readFieldValue(nextValues, sec.code, fPath);
              if (JSON.stringify(oldVal) !== JSON.stringify(newVal)) {
                changed = true;
                continue;
              }
            }
          }
          next[errKey] = msg;
        }
        return changed ? next : prev;
      });
      // Сбрасываем containerErrors, если изменилось содержимое соответствующего контейнера
      setContainerErrors((prev) => {
        let changed = false;
        const next: Record<string, string> = {};
        for (const [errKey, msg] of Object.entries(prev)) {
          if (errKey.startsWith(`${key}::`)) {
            const storagePath = errKey.slice(key.length + 2);
            const oldNode = readRelativeValue(prevValues, storagePath);
            const newNode = readRelativeValue(nextValues, storagePath);
            if (JSON.stringify(oldNode) !== JSON.stringify(newNode)) {
              changed = true;
              continue;
            }
          }
          next[errKey] = msg;
        }
        return changed ? next : prev;
      });
      dirtySectionsRef.current.add(key);
      autoDefaultSectionsRef.current.delete(key);
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [effectiveReadOnly, scheduleAutosave]
  );

  const handleFieldChange = useCallback(
    (sectionCode: string, fieldPath: string, nextValue: unknown, rawFieldId?: string) => {
      if (effectiveReadOnly) return;
      const key = sectionCode.toLowerCase();
      sectionRevRef.current.set(key, (sectionRevRef.current.get(key) ?? 0) + 1);
      setSectionData((prev) => ({
        ...prev,
        [key]: writeFieldValue(prev[key] ?? {}, sectionCode, fieldPath, nextValue),
      }));
      // Сбрасываем устаревшую серверную ошибку редактируемого поля (учитывая и усечённый ~N fieldId)
      const pathKey = `${key}::${fieldPath.toLowerCase()}`;
      const rawKey = rawFieldId ? `${key}::${rawFieldId.toLowerCase()}` : null;
      setFieldErrors((prev) => {
        if (!(pathKey in prev) && !(rawKey && rawKey in prev)) return prev;
        const next = { ...prev };
        delete next[pathKey];
        if (rawKey) delete next[rawKey];
        return next;
      });
      dirtySectionsRef.current.add(key);
      autoDefaultSectionsRef.current.delete(key);
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [effectiveReadOnly, scheduleAutosave]
  );

  const handleObjectChange = useCallback(
    (patch: Partial<DocumentObjectInfo>) => {
      if (effectiveReadOnly) return;
      objectRevRef.current += 1;
      setObjectInfo((prev) => (prev ? { ...prev, ...patch } : prev));
      objectDirtyRef.current = true;
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [effectiveReadOnly, scheduleAutosave]
  );

  const handleDocTitleChange = useCallback(
    (nextTitle: string) => {
      if (effectiveReadOnly) return;
      titleRevRef.current += 1;
      setDocTitle(nextTitle);
      titleDirtyRef.current = true;
      if (titleError) setTitleError(null);
      setSaveStatus('dirty');
      scheduleAutosave();
    },
    [effectiveReadOnly, titleError, scheduleAutosave]
  );

  const handleDocTitleBlur = useCallback(async () => {
    if (effectiveReadOnly || !titleDirtyRef.current) return;
    if (!docTitleRef.current.trim()) {
      setTitleError('Введите название документа');
      return;
    }
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
    }
    await flushDirtySections();
  }, [effectiveReadOnly, flushDirtySections]);

  const handleUploadAttachment = useCallback(
    async (sectionCode: string, fieldId: string, file: File): Promise<boolean> => {
      setError(null);
      const res = await uploadDocumentAttachment(documentId, {
        file,
        section: sectionCode,
        fieldId,
      });
      if (!res.ok) {
        setError(res.error);
        return false;
      }
      setAttachments((prev) => [...prev.filter((a) => a.id !== res.data.id), res.data]);
      return true;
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
    if (switchingSchema) return;
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
      autosaveTimerRef.current = null;
    }
    const ok = await flushDirtySections(true);
    if (ok) {
      setSaveStatus('saved');
    }
  };

  const handleSaveAndExit = async () => {
    if (switchingSchema) return;
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
      autosaveTimerRef.current = null;
    }
    const ok = await flushDirtySections(true);
    if (!ok) return;
    const projectUrl = details
      ? `/projects/${details.document.projectId}/documents`
      : '/documents';
    navigate(projectUrl, {
      state: details ? { projectName: details.document.projectName } : undefined,
    });
  };

  const handleRunFullCheck = async () => {
    if (switchingSchema) return;
    if (readOnly) {
      navigate(`/documents/${documentId}/check`);
      return;
    }
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
      autosaveTimerRef.current = null;
    }
    const ok = await flushDirtySections(true);
    if (!ok) return;
    navigate(`/documents/${documentId}/check?run=1`);
  };

  const handleOpenPreview = async (e: React.MouseEvent<HTMLAnchorElement>) => {
    if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || e.button !== 0) {
      return;
    }
    e.preventDefault();
    if (!readOnly && !switchingSchema) {
      if (autosaveTimerRef.current !== null) {
        window.clearTimeout(autosaveTimerRef.current);
        autosaveTimerRef.current = null;
      }
      const ok = await flushDirtySections(true);
      if (!ok) return;
    }
    navigate(`/documents/${documentId}/preview`);
  };

  const handleOpenVersions = async (e: React.MouseEvent<HTMLAnchorElement>) => {
    if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || e.button !== 0) {
      return;
    }
    e.preventDefault();
    if (!readOnly) {
      if (autosaveTimerRef.current !== null) {
        window.clearTimeout(autosaveTimerRef.current);
        autosaveTimerRef.current = null;
      }
      const ok = await flushDirtySections(true);
      if (!ok) return;
    }
    navigate(`/documents/${documentId}/versions`);
  };

  const handleSchemaChange = async (e: React.ChangeEvent<HTMLSelectElement>) => {
    const selectedValue = e.target.value;
    if (readOnly || switchingSchema || !details) return;
    const sepIdx = selectedValue.indexOf('::');
    const nextKind = sepIdx >= 0 ? selectedValue.slice(0, sepIdx) : (details.document.kind ?? '');
    const nextCode = sepIdx >= 0 ? selectedValue.slice(sepIdx + 2) : selectedValue;
    if (
      !nextCode ||
      (nextCode === details.document.schemaCode &&
        (!nextKind || nextKind === (details.document.kind ?? '')))
    ) {
      return;
    }

    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
    }
    const flushed = await flushDirtySections();
    if (!flushed) return;

    setSwitchingSchema(true);
    setError(null);
    setNotice(null);

    const patchRes = await updateDocument(documentId, {
      schemaCode: nextCode,
      kind: nextKind || undefined,
    });
    if (!mountedRef.current) return;

    if (!patchRes.ok) {
      setSwitchingSchema(false);
      if (patchRes.status === 401) {
        return;
      }
      setError(patchRes.error);
      return;
    }

    const updatedDetails = patchRes.data;
    const manifestRes = await getFormManifest(
      updatedDetails.document.schemaCode,
      updatedDetails.document.kind
    );
    if (!mountedRef.current) return;

    setDetails(updatedDetails);
    setDocTitle(updatedDetails.document.title);
    setObjectInfo(updatedDetails.object);
    setParticipants(updatedDetails.participants ?? []);
    if (manifestRes.ok) {
      setManifest(manifestRes.data);
    } else {
      setManifest(null);
      setError(manifestRes.error);
    }

    // Полностью очищаем грязные флаги, отложенные таймеры и состояние старой схемы
    if (autosaveTimerRef.current !== null) {
      window.clearTimeout(autosaveTimerRef.current);
      autosaveTimerRef.current = null;
    }
    dirtySectionsRef.current.clear();
    objectDirtyRef.current = false;
    titleDirtyRef.current = false;
    setTitleError(null);
    setSearchQuery('');
    setActiveGroupKey('');
    setPendingJump(null);

    const nextData: Record<string, SectionValues> = {};
    for (const sec of updatedDetails.sections) {
      nextData[sec.code.toLowerCase()] = parseSectionJson(sec.dataJson, sec.code);
    }
    setSectionData(nextData);
    setFieldErrors({});
    setContainerErrors({});

    const nextSections =
      manifestRes.ok && manifestRes.data.sections.length > 0
        ? manifestRes.data.sections
        : updatedDetails.sections.map((s, idx) => ({
            code: s.code,
            title: s.title,
            order: idx + 1,
            fields: [],
          }));
    const firstCode = nextSections[0]?.code.toLowerCase() ?? '';
    setActiveSectionCode(firstCode);
    const firstRichIdx = nextSections.findIndex((s) => s.fields.length > 2);
    const nextExpanded: Record<string, boolean> = {};
    nextSections.forEach((s, idx) => {
      nextExpanded[s.code.toLowerCase()] = idx === 0 || idx === firstRichIdx;
    });
    setExpandedSections(nextExpanded);
    setExpandedGroups({});
    setSaveStatus('saved');
    setNotice(`Версия XML-схемы документа изменена на ${updatedDetails.document.schemaCode}.`);
    setSwitchingSchema(false);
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

  // Мемоизируем отфильтрованные деревья разделов, вложения и коллбеки,
  // чтобы ввод одного символа не перестраивал всё дерево из 150+ полей и не ломал React.memo.
  const filteredSectionTrees = useMemo(() => {
    if (!normalizedQuery) return sectionTrees;
    const map = new Map<string, ReturnType<typeof buildSectionGroupTree>>();
    for (const sec of sections) {
      const matchingFields = sec.fields.filter(
        (f) =>
          f.label.toLowerCase().includes(normalizedQuery) ||
          f.fieldId.toLowerCase().includes(normalizedQuery) ||
          (f.group?.toLowerCase().includes(normalizedQuery) ?? false) ||
          (f.group
            ?.split('.')
            .some((seg) => humanizeGroupSegment(seg).toLowerCase().includes(normalizedQuery)) ??
            false)
      );
      map.set(
        sec.code.toLowerCase(),
        buildSectionGroupTree(sec.code, matchingFields, {
          repeatablePaths: manifest?.repeatablePaths,
          activeObjectBranch,
          choiceSpecs: manifest?.choiceSpecs,
        })
      );
    }
    return map;
  }, [normalizedQuery, sectionTrees, sections, manifest?.repeatablePaths, manifest?.choiceSpecs, activeObjectBranch]);

  const attachmentsBySection = useMemo(() => {
    const map = new Map<string, DocumentAttachmentItem[]>();
    for (const att of attachments) {
      const key = att.section.toLowerCase();
      const bucket = map.get(key);
      if (bucket) bucket.push(att);
      else map.set(key, [att]);
    }
    return map;
  }, [attachments]);

  const sectionChangeHandlers = useMemo(() => {
    const map = new Map<string, (nextVals: SectionValues) => void>();
    for (const sec of sections) {
      const code = sec.code;
      map.set(code.toLowerCase(), (nextVals: SectionValues) =>
        handleSectionValuesChange(code, nextVals)
      );
    }
    return map;
  }, [sections, handleSectionValuesChange]);

  const sectionCompletionMap = useMemo(() => {
    const map = new Map<string, boolean>();
    const hasExplicitObjectSection = sections.some((s) => s.code.toLowerCase() === 'object');
    sections.forEach((section, idx) => {
      const secKey = section.code.toLowerCase();
      const values = sectionData[secKey] ?? {};
      const isObj = secKey === 'object' || (idx === 0 && !hasExplicitObjectSection);
      const isPart = secKey === 'participants';
      const done = isObj
        ? Boolean(objectInfo?.objectName?.trim() && objectInfo?.addressText?.trim()) &&
          (section.fields.length === 0 ||
            isSectionComplete(section, values, activeObjectBranch, manifest?.choiceSpecs))
        : isPart
          ? participants.length > 0 ||
            isSectionComplete(section, values, activeObjectBranch, manifest?.choiceSpecs)
          : isSectionComplete(section, values, activeObjectBranch, manifest?.choiceSpecs);
      map.set(secKey, done);
    });
    return map;
  }, [sections, sectionData, objectInfo, participants.length, activeObjectBranch, manifest?.choiceSpecs]);

  const schemaOptions = useMemo(() => {
    const list: SchemaVersionItem[] = [...schemaVersions];
    if (
      doc?.schemaCode &&
      !list.some(
        (item) =>
          item.code === doc.schemaCode &&
          (!doc.kind || !item.kind || item.kind === doc.kind)
      )
    ) {
      list.unshift({
        code: doc.schemaCode,
        title: doc.schemaCode,
        effectiveFrom: '',
        isDefault: false,
        kind: doc.kind,
        kindTitle: doc.kindTitle,
      });
    }
    return list;
  }, [schemaVersions, doc?.schemaCode, doc?.kind, doc?.kindTitle]);

  const distinctSchemaKindsCount = useMemo(
    () => new Set(schemaOptions.map((s) => s.kind ?? '')).size,
    [schemaOptions]
  );

  const selectedSchemaKey = doc
    ? schemaOptionKey(
        schemaOptions.find(
          (s) =>
            s.code === doc.schemaCode &&
            (!doc.kind || !s.kind || s.kind === doc.kind)
        )?.kind ?? doc.kind,
        doc.schemaCode
      )
    : '';

  const jumpTargetStoragePath = useMemo(() => {
    if (!pendingJump) return null;
    if (pendingJump.xmlPath) {
      const segs = pendingJump.xmlPath.split('/').filter(Boolean);
      const stripped =
        pendingJump.secKey && segs[0]?.toLowerCase() === pendingJump.secKey
          ? segs.slice(1)
          : segs;
      return stripped.join('.');
    }
    if (pendingJump.fieldId) {
      const prefix = `${pendingJump.secKey}.`;
      return pendingJump.fieldId.toLowerCase().startsWith(prefix)
        ? pendingJump.fieldId.slice(prefix.length)
        : pendingJump.fieldId;
    }
    return null;
  }, [pendingJump]);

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
          {docTitle.trim() || doc?.title || `Документ #${documentId}`}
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
              <a
                href={`/documents/${documentId}/preview`}
                className={styles.secondaryPillButton}
                onClick={(e) => void handleOpenPreview(e)}
              >
                Предпросмотр
              </a>
              <button
                type="button"
                className={styles.secondaryPillButton}
                onClick={() => void handleSaveManual()}
                disabled={saveStatus === 'saving' || switchingSchema}
              >
                Сохранить
              </button>
              <button
                type="button"
                className={styles.primaryPillButton}
                onClick={() => void handleRunFullCheck()}
                disabled={loading || saveStatus === 'saving' || switchingSchema}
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
            : isProjectArchived
              ? 'Проект документа находится в архиве и открыт только для чтения. Чтобы вносить изменения, восстановите проект.'
              : 'У вашей роли «Наблюдатель» доступ только для чтения.'}
        </div>
      )}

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

      {!loading && doc && (
        <div className={styles.docMetaCard}>
          <div className={styles.docTitleField}>
            <label htmlFor={titleInputId} className={styles.docTitleLabel}>
              Название документа<span aria-hidden="true">*</span>
            </label>
            <input
              id={titleInputId}
              name="documentTitle"
              type="text"
              maxLength={200}
              required
              disabled={effectiveReadOnly}
              aria-invalid={Boolean(titleError)}
              aria-describedby={titleError ? titleErrorId : undefined}
              className={`${styles.docTitleInput} ${titleError ? styles.docTitleInputError : ''}`}
              placeholder="Введите название документа"
              value={docTitle}
              onChange={(e) => handleDocTitleChange(e.target.value)}
              onBlur={() => void handleDocTitleBlur()}
            />
            {titleError && (
              <span id={titleErrorId} className={styles.docTitleError} role="alert">
                {titleError}
              </span>
            )}
          </div>

          <div className={styles.docMetaControls}>
            <div className={styles.docMetaSchema}>
              <label htmlFor={schemaSelectId} className={styles.docMetaSchemaLabel}>
                Версия схемы
              </label>
              <select
                id={schemaSelectId}
                name="schemaCode"
                className={styles.docMetaSchemaSelect}
                value={selectedSchemaKey}
                disabled={readOnly || switchingSchema || schemaOptions.length === 0}
                onChange={(e) => void handleSchemaChange(e)}
              >
                {schemaOptions.map((item) => {
                  const key = schemaOptionKey(item.kind, item.code);
                  const suffix =
                    distinctSchemaKindsCount > 1 && item.kindTitle
                      ? ` — ${item.kindTitle}`
                      : item.title && item.title !== item.code
                        ? ` — ${item.title}`
                        : '';
                  return (
                    <option key={key} value={key}>
                      {item.code}
                      {suffix}
                    </option>
                  );
                })}
              </select>
            </div>

            <a
              href={`/documents/${documentId}/versions`}
              className={styles.docMetaHistoryLink}
              onClick={(e) => void handleOpenVersions(e)}
            >
              История версий
            </a>
          </div>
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

              const completed = Boolean(sectionCompletionMap.get(secKey));
              const tree = (normalizedQuery ? filteredSectionTrees.get(secKey) : sectionTrees.get(secKey)) ?? {
                rootFields: [],
                groups: [],
              };

              if (
                normalizedQuery &&
                tree.rootFields.length === 0 &&
                tree.groups.length === 0 &&
                !section.title.toLowerCase().includes(normalizedQuery)
              ) {
                return null;
              }

              const isOpen = normalizedQuery ? true : Boolean(expandedSections[secKey]);
              const sectionAttachments = attachmentsBySection.get(secKey) ?? EMPTY_ATTACHMENTS;
              const onSectionChange =
                sectionChangeHandlers.get(secKey) ??
                ((nextVals: SectionValues) => handleSectionValuesChange(section.code, nextVals));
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
                          readOnly={effectiveReadOnly}
                          fieldErrors={mergedFieldErrors}
                          onChange={handleObjectChange}
                        />
                      )}

                      {isParticipantsSection && (
                        <ParticipantsBlock
                          documentId={documentId}
                          participants={participants}
                          schemaCode={details?.document.schemaCode}
                          readOnly={effectiveReadOnly}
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
                              readOnly={effectiveReadOnly}
                              repeatableLeaf={isFieldRepeatableLeaf(field, manifest?.repeatablePaths)}
                              attachments={sectionAttachments}
                              onChange={(next) =>
                                handleFieldChange(section.code, canonicalFieldPath(field), next, field.fieldId)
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
                          key={`${doc?.schemaCode ?? ''}::${groupNode.pathKey}`}
                          node={groupNode}
                          depth={0}
                          index={groupIdx}
                          sectionCode={section.code}
                          secKey={secKey}
                          schemaCode={doc?.schemaCode}
                          values={values}
                          baseStoragePath=""
                          repeatablePaths={manifest?.repeatablePaths}
                          choiceSpecs={manifest?.choiceSpecs}
                          hasObjectKindHeader={Boolean(objectInfo)}
                          fieldErrors={mergedFieldErrors}
                          containerErrors={containerErrors}
                          jumpTargetPath={jumpTargetStoragePath}
                          jumpTargetItemIndex={pendingJump?.itemIndex ?? null}
                          readOnly={effectiveReadOnly}
                          attachments={sectionAttachments}
                          normalizedQuery={normalizedQuery}
                          expandedGroups={expandedGroups}
                          onToggleGroup={handleToggleGroup}
                          onContainerValuesChange={onSectionChange}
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
                    disabled={saveStatus === 'saving' || switchingSchema}
                  >
                    Сохранить и выйти
                  </button>
                  <button
                    type="button"
                    className={styles.primaryPillButton}
                    onClick={() => void handleRunFullCheck()}
                    disabled={saveStatus === 'saving' || switchingSchema}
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
                    const gHasErrors =
                      Boolean(containerErrors[`${secKey}::${groupNode.storagePath.toLowerCase()}`]) ||
                      groupNodeHasErrors(groupNode, secKey, mergedFieldErrors);
                    const completed = isGroupNodeComplete(
                      groupNode,
                      onlySection.code,
                      values,
                      '',
                      gHasErrors,
                      manifest?.choiceSpecs
                    );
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
                    const completed = Boolean(sectionCompletionMap.get(secKey));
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
                              const gHasErrors =
                                Boolean(containerErrors[`${secKey}::${groupNode.storagePath.toLowerCase()}`]) ||
                                groupNodeHasErrors(groupNode, secKey, mergedFieldErrors);
                              const gDone = isGroupNodeComplete(
                                groupNode,
                                section.code,
                                values,
                                '',
                                gHasErrors,
                                manifest?.choiceSpecs
                              );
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
