// frontend/src/pages/DocumentPage/EditorTab.tsx
//
// Редактор пояснительной записки — экран из макета 13. Форма строится
// по манифесту версии схемы: разделы, группы колонок и виджеты полей
// приходят с сервера, экран не знает названий полей.
//
// Три вещи, которые задаёт макет:
// 1. Карточки разделов сворачиваются, в шапке — жирный заголовок и галочка;
// 2. Справа — оглавление с номерами и отметками «раздел заполнен»;
// 3. Вверху — состояние автосохранения, «Сохранить» и «Проверить».
//
// Правка возвращает документ в draft на сервере (домен Reopen), поэтому
// после сохранения отметка проверки снимается: XML снова недоступен.

import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import clsx from 'clsx';
import {
  getFormManifest,
  saveDocumentSection,
  validateDocumentSection,
  ROOT_SECTION,
  type DocumentDetails,
  type FormField,
  type FormManifest,
  type FormSection,
  type ValidationResult,
} from '@/api';
import { Button, EmptyState, ErrorAlert, InfoAlert, LoadingSkeleton } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatSavedAt, toFailure, type Failure } from '@/lib/errors';
import { FieldControl } from './FieldControl';
import {
  isFilledValue,
  parseSection,
  shortKey,
  type SectionData,
} from './formData';
import styles from './DocumentPage.module.css';

type SaveState = 'idle' | 'pending' | 'saving' | 'saved' | 'error';

const AUTOSAVE_DELAY_MS = 2000;

/**
 * Заголовки разделов, если манифест не отдал своих. Это подсказка для схемы
 * пояснительной записки: у другого вида документа разделы приходят только
 * из манифеста, и гадать по коду нельзя.
 */
const SECTION_TITLE_HINTS: Record<string, string> = {
  [ROOT_SECTION]: 'Корневой элемент — пояснительная записка',
  object: 'Общие сведения об объекте',
  participants: 'Сведения об участниках подготовки проектной документации',
  specialists: 'Сведения о лицах, подписавших документацию',
  basis: 'Исходные данные и документы',
  tep: 'Основные технико-экономические показатели',
  composition: 'Состав проектной документации',
  normatives: 'Применяемые нормативные документы',
  surveys: 'Отчёты по инженерным изысканиям',
  climate: 'Климатическая и инженерно-геологическая характеристика',
  extra: 'Дополнительные сведения и разделы',
};

/** Порядок по умолчанию — только для схемы ПЗ, когда манифест не задал `order`. */
const SECTION_ORDER_HINTS = Object.keys(SECTION_TITLE_HINTS);

type EditorTabProps = {
  details: DocumentDetails;
  readOnly: boolean;
  /** Ошибки проверки по полям: ключ «section::fieldId». */
  fieldErrors: Record<string, string>;
  /** Раздел и поле, к которым нужно перейти (из таблицы замечаний). */
  focusSection?: string | null;
  focusField?: string | null;
  onDirtyChange?: (dirty: boolean) => void;
  /** «Проверить» в шапке редактора — тот же запуск, что на вкладке проверки. */
  onRunCheck?: () => void;
  checking?: boolean;
  /** Результат проверки раздела после автосохранения: подсветка без полной проверки. */
  onSectionChecked?: (section: string, result: ValidationResult) => void;
};

export const EditorTab: React.FC<EditorTabProps> = ({
  details,
  readOnly,
  fieldErrors,
  focusSection,
  focusField,
  onDirtyChange,
  onRunCheck,
  checking = false,
  onSectionChecked,
}) => {
  const documentId = details.document.id;
  const schemaCode = details.document.schemaCode;
  // Вид документа уточняет комплект: «01.07» есть и у записки, и у заключения.
  const documentKind = details.document.kind;

  const [manifest, setManifest] = useState<FormManifest | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);

  const [draft, setDraft] = useState<Record<string, SectionData>>({});
  const [dirty, setDirty] = useState<Record<string, boolean>>({});
  const [saveState, setSaveState] = useState<SaveState>('idle');
  const [savedAt, setSavedAt] = useState<Date | null>(null);
  const [saveFailure, setSaveFailure] = useState<string | null>(null);
  const [collapsed, setCollapsed] = useState<Record<string, boolean>>({});

  const timers = useRef<Record<string, number>>({});

  // Исходное содержимое разделов приходит в карточке документа.
  // Карточка перечитывается после проверки и сохранений: несохранённые правки
  // (dirty) не затираем, иначе набранный текст пропадёт из-под курсора.
  useEffect(() => {
    setDraft((prev) => {
      const next: Record<string, SectionData> = {};
      for (const section of details.sections) {
        next[section.code] = dirty[section.code]
          ? (prev[section.code] ?? {})
          : parseSection(section.dataJson);
      }
      return next;
    });
    // dirty читается как снимок: перезапись нужна только при новых данных с сервера.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [details.sections]);

  const loadManifest = useCallback(async () => {
    const result = await getFormManifest(schemaCode, documentKind);

    if (!result.ok) {
      setFailure(toFailure(result));
      setManifest(null);
    } else {
      setFailure(null);
      setManifest(result.data);
    }

    setLoading(false);
  }, [schemaCode, documentKind]);

  useEffect(() => {
    setLoading(true);
    void loadManifest();
  }, [loadManifest]);

  useEffect(() => {
    onDirtyChange?.(Object.values(dirty).some(Boolean));
  }, [dirty, onDirtyChange]);

  useEffect(() => {
    const pending = timers.current;
    return () => {
      for (const timer of Object.values(pending)) window.clearTimeout(timer);
    };
  }, []);

  const persist = useCallback(
    async (section: string, data: SectionData) => {
      setSaveState('saving');
      setSaveFailure(null);

      const result = await saveDocumentSection(documentId, section, JSON.stringify(data));

      if (!result.ok) {
        setSaveState('error');
        setSaveFailure(toFailure(result).message);
        return;
      }

      setDirty((prev) => ({ ...prev, [section]: false }));
      setSaveState('saved');
      setSavedAt(new Date());

      // Сохранённый раздел проверяем сразу: полный документ с XSD гонять незачем.
      const check = await validateDocumentSection(documentId, section);

      if (check.ok) onSectionChecked?.(section, check.data);
    },
    [documentId, onSectionChecked]
  );

  const scheduleSave = useCallback(
    (section: string, data: SectionData) => {
      if (readOnly) return;

      window.clearTimeout(timers.current[section]);
      setSaveState('pending');
      timers.current[section] = window.setTimeout(() => {
        void persist(section, data);
      }, AUTOSAVE_DELAY_MS);
    },
    [persist, readOnly]
  );

  const changeSection = (section: string, next: SectionData) => {
    setDraft((prev) => ({ ...prev, [section]: next }));
    setDirty((prev) => ({ ...prev, [section]: true }));
    scheduleSave(section, next);
  };

  const saveNow = async (section?: string) => {
    const targets = section ? [section] : Object.keys(dirty).filter((code) => dirty[code]);

    for (const code of targets) {
      window.clearTimeout(timers.current[code]);
      await persist(code, draft[code] ?? {});
    }
  };

  // Поля по разделам: порядок задаёт sortOrder манифеста.
  const fieldsBySection = useMemo(() => {
    const result: Record<string, FormField[]> = {};

    for (const field of manifest?.fields ?? []) {
      (result[field.section] ??= []).push(field);
    }

    for (const list of Object.values(result)) {
      list.sort((left, right) => left.sortOrder - right.sortOrder);
    }

    return result;
  }, [manifest]);

  /**
   * Порядок разделов: манифест (`sections[].order`) → подсказки ПЗ → порядок
   * прихода. Схема другого вида документа задаёт порядок сама.
   */
  const sectionCodes = useMemo(() => {
    const fromManifest = manifest?.sections ?? [];
    const all = new Set<string>([
      ...Object.keys(fieldsBySection),
      ...fromManifest.map((section) => section.code),
      ...details.sections.map((section) => section.code),
    ]);

    const declaredOrder = new Map(
      fromManifest.map((section, index) => [section.code, section.order ?? index + 1])
    );

    return [...all].sort((left, right) => {
      const leftOrder = declaredOrder.get(left) ?? hintOrder(left);
      const rightOrder = declaredOrder.get(right) ?? hintOrder(right);
      if (leftOrder !== rightOrder) return leftOrder - rightOrder;
      return left.localeCompare(right, 'ru');
    });
  }, [manifest, fieldsBySection, details.sections]);

  const sectionTitle = useCallback(
    (code: string): string => {
      const fromManifest = manifest?.sections?.find((section: FormSection) => section.code === code);
      return (
        fromManifest?.title ??
        SECTION_TITLE_HINTS[code] ??
        details.sections.find((section) => section.code === code)?.title ??
        code
      );
    },
    [manifest, details.sections]
  );

  // Переход из таблицы замечаний: сначала к полю, иначе — к началу раздела.
  useEffect(() => {
    if (!focusSection) return;

    const target =
      (focusField && window.document.getElementById(`field-${focusSection}-${focusField}`)) ||
      window.document.getElementById(`section-${focusSection}`);

    target?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }, [focusSection, focusField, loading]);

  if (loading) return <LoadingSkeleton blocks={3} />;
  if (failure) return <ErrorAlert message={failure.message} />;

  const visibleSections = sectionCodes.filter((code) => (fieldsBySection[code] ?? []).length > 0);
  const manifestEmpty = (manifest?.fields.length ?? 0) === 0;

  return (
    <div className={styles.editorLayout}>
      <div className={styles.editorMain}>
        <div className={styles.editorToolbar}>
          <span
            className={clsx(
              styles.saveState,
              saveState === 'error' && styles.saveStateError,
              saveState === 'saved' && styles.saveStateOk
            )}
            role="status"
          >
            {saveState === 'pending'
              ? 'Есть изменения…'
              : saveState === 'saving'
                ? 'Автосохранение…'
                : saveState === 'error'
                  ? 'Не сохранено'
                  : savedAt
                    ? `Автосохранено ${formatSavedAt(savedAt)}`
                    : 'Изменения сохраняются автоматически'}
          </span>

          <div className={styles.editorToolbarActions}>
            <Button
              variant="secondary"
              onClick={() => void saveNow()}
              disabled={readOnly || !Object.values(dirty).some(Boolean)}
            >
              Сохранить
            </Button>
            {onRunCheck && (
              <Button variant="primary" onClick={onRunCheck} disabled={checking || readOnly}>
                {checking ? 'Проверяем…' : 'Проверить'}
              </Button>
            )}
          </div>
        </div>

        {saveFailure && <ErrorAlert message={saveFailure} />}

        {manifestEmpty && (
          <InfoAlert
            message="Каталог полей не загружен"
            hint={`Для версии схемы ${schemaCode} нет манифеста: форма не строится. Администратор сервиса загружает комплект с manifest.json.`}
          />
        )}

        {visibleSections.map((code) => {
          const fields = fieldsBySection[code] ?? [];
          const data = draft[code] ?? {};
          const isCollapsed = collapsed[code] === true;

          // Группировка: group из манифеста, иначе всё в одну группу.
          const groups = new Map<string, FormField[]>();
          for (const field of fields) {
            const key = field.group ?? '';
            const list = groups.get(key);
            if (list) list.push(field);
            else groups.set(key, [field]);
          }

          return (
            <section
              key={code}
              id={`section-${code}`}
              className={clsx(
                styles.editorSection,
                focusSection === code && styles.editorSectionFocused
              )}
            >
              <div className={styles.editorSectionHeader}>
                <h2 className={styles.editorSectionTitle}>
                  {sectionTitle(code)}
                  {requiredSection(manifest, code) && <span className={ui.required}>*</span>}
                </h2>
                <button
                  type="button"
                  className={styles.collapseButton}
                  aria-expanded={!isCollapsed}
                  aria-label={isCollapsed ? 'Развернуть раздел' : 'Свернуть раздел'}
                  onClick={() => setCollapsed((prev) => ({ ...prev, [code]: !isCollapsed }))}
                >
                  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" aria-hidden="true">
                    <path
                      d={isCollapsed ? 'M3 6l5 5 5-5' : 'M3 10l5-5 5 5'}
                      stroke="currentColor"
                      strokeWidth="1.8"
                      strokeLinecap="round"
                      strokeLinejoin="round"
                    />
                  </svg>
                </button>
              </div>

              {!isCollapsed && (
                <div className={styles.editorSectionBody}>
                  {[...groups.entries()].map(([group, groupFields]) => (
                    <React.Fragment key={group || 'default'}>
                      {group && <div className={styles.editorGroupTitle}>{group}</div>}
                      <div className={styles.editorGrid}>
                        {groupFields.map((field) => {
                          const focused = focusSection === code && focusField === field.fieldId;

                          return (
                            <div
                              key={field.fieldId}
                              id={`field-${code}-${field.fieldId}`}
                              className={clsx(
                                styles.editorField,
                                (field.kind === 'Table' || field.multiple) && styles.editorFieldFull,
                                focused && styles.editorFieldFocused
                              )}
                            >
                              <FieldControl
                                documentId={documentId}
                                field={field}
                                section={code}
                                data={data}
                                schemaCode={schemaCode}
                                readOnly={readOnly}
                                error={fieldErrors[`${code}::${field.fieldId}`]}
                                onChange={(next) => changeSection(code, next)}
                              />
                            </div>
                          );
                        })}
                      </div>
                    </React.Fragment>
                  ))}
                </div>
              )}
            </section>
          );
        })}

        {!manifestEmpty && visibleSections.length === 0 && (
          <EmptyState
            title="Полей в манифесте нет"
            hint="Проверьте значения section у полей каталога схемы."
          />
        )}
      </div>

      <aside className={styles.editorAside} aria-label="Разделы документа">
        <ul className={styles.sectionNav}>
          {visibleSections.map((code) => {
            const fields = fieldsBySection[code] ?? [];
            const data = draft[code] ?? {};
            const required = fields.filter((field) => field.required);
            const filled = required.filter((field) =>
              isFilledValue(data[shortKey(code, field.fieldId)])
            ).length;
            const done = required.length === 0 ? hasAnyValue(fields, code, data) : filled === required.length;
            // У раздела «Исходные данные и документы» в макете видна расшифровка.
            const hint =
              code === 'basis' && required.length > filled
                ? 'Исходно-разрешительная документация'
                : undefined;
            const order = manifest?.sections?.find((section) => section.code === code)?.order ?? 0;

            return (
              <li key={code}>
                <button
                  type="button"
                  className={styles.sectionNavItem}
                  onClick={() => {
                    setCollapsed((prev) => ({ ...prev, [code]: false }));
                    window.document
                      .getElementById(`section-${code}`)
                      ?.scrollIntoView({ behavior: 'smooth', block: 'start' });
                  }}
                >
                  <span
                    className={clsx(
                      styles.sectionNavMark,
                      done && styles.sectionNavMarkDone
                    )}
                    aria-hidden="true"
                  >
                    {done ? '✓' : order > 0 ? order : '·'}
                  </span>
                  <span className={styles.sectionNavText}>
                    <span className={styles.sectionNavTitle}>{sectionTitle(code)}</span>
                    {hint && <span className={styles.sectionNavHint}>{hint}</span>}
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </aside>
    </div>
  );
};

/** Позиция подсказки: разделы ПЗ идут как в макете, остальные — после них. */
function hintOrder(code: string): number {
  const index = SECTION_ORDER_HINTS.indexOf(code);
  return index >= 0 ? index + 1 : SECTION_ORDER_HINTS.length + 100;
}

function requiredSection(manifest: FormManifest | null, code: string): boolean {
  return manifest?.sections?.find((section) => section.code === code)?.required === true;
}

/** Раздел без обязательных полей считается заполненным, если в нём есть хоть что-то. */
function hasAnyValue(fields: FormField[], section: string, data: SectionData): boolean {
  return fields.some((field) => isFilledValue(data[shortKey(section, field.fieldId)]));
}

export default EditorTab;
