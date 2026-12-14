// frontend/src/pages/DocumentPage/EditorTab.tsx
//
// Рабочая область документа: поля схемы, сгруппированные по разделам.
//
// Экран не знает ни одного названия поля: каталог приходит манифестом версии
// схемы. Поэтому схемы бывают любые — от пояснительной записки Минстроя до
// собственной XSD администратора, — а представление подстраивается под объём:
//   • карточки — форма раздела (маленькие каталоги, как в макете 13);
//   • список   — компактные строки «подпись — значение», правка по раскрытию;
//   • таблица  — поле в строке, правка на месте (один раздел, много полей).
// Поиск идёт по подписи, пути в XML и идентификатору поля: при 2000 полей
// это единственный способ что-то найти.
//
// Правка возвращает документ в draft на сервере (домен Reopen), поэтому после
// сохранения отметка проверки снимается: XML снова недоступен.

import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import clsx from 'clsx';
import {
  getFormManifest,
  saveDocumentSection,
  validateDocumentSection,
  type DocumentDetails,
  type FormField,
  type FormManifest,
  type ValidationResult,
} from '@/api';
import { Button, EmptyState, ErrorAlert, InfoAlert, LoadingSkeleton } from '@/components/ui/Ui';
import { toFailure, type Failure } from '@/lib/errors';
import { FieldControl } from './FieldControl';
import { FieldList } from './FieldList';
import { FieldTable } from './FieldTable';
import { DocumentToolbar, type SaveState } from './DocumentToolbar';
import { isFilledValue, parseSection, shortKey, type SectionData } from './formData';
import {
  defaultViewMode,
  groupFields,
  sectionLabel,
  viewCapabilities,
  type DocumentViewMode,
} from './documentView';
import styles from './DocumentPage.module.css';

const AUTOSAVE_DELAY_MS = 2000;

type ViewFilter = 'all' | 'required' | 'empty';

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

/** Совпадает ли поле с поисковой строкой: подпись, путь в XML, идентификатор. */
function matchesQuery(field: FormField, query: string): boolean {
  const needle = query.trim().toLowerCase();

  if (!needle) return true;

  return [field.label, field.xmlPath, field.fieldId, field.hint]
    .filter(Boolean)
    .some((value) => String(value).toLowerCase().includes(needle));
}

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

  // Представление и поиск: выбор пользователя главнее эвристики по объёму.
  const [viewOverride, setViewOverride] = useState<DocumentViewMode | null>(null);
  const [query, setQuery] = useState('');
  const [filter, setFilter] = useState<ViewFilter>('all');
  /** Раздел, выбранный в табличном представлении. */
  const [tableSectionChoice, setTableSectionChoice] = useState<string | null>(null);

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

  const changeSection = useCallback(
    (section: string, next: SectionData) => {
      setDraft((prev) => ({ ...prev, [section]: next }));
      setDirty((prev) => ({ ...prev, [section]: true }));
      scheduleSave(section, next);
    },
    [scheduleSave]
  );

  const saveNow = async (section?: string) => {
    const targets = section ? [section] : Object.keys(dirty).filter((code) => dirty[code]);

    for (const code of targets) {
      window.clearTimeout(timers.current[code]);
      await persist(code, draft[code] ?? {});
    }
  };

  const capabilities = useMemo(() => viewCapabilities(manifest), [manifest]);
  const viewMode = viewOverride ?? defaultViewMode(manifest);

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

  // Разделы упорядочены манифестом; у схемы без разделов он один.
  const sectionCodes = useMemo(() => {
    const fromManifest = manifest?.sections ?? [];
    const all = new Set<string>([
      ...Object.keys(fieldsBySection),
      ...fromManifest.map((section) => section.code),
      ...details.sections.map((section) => section.code),
    ]);

    const order = new Map(fromManifest.map((section, index) => [section.code, section.order ?? index + 1]));

    return [...all].sort((left, right) => {
      const leftOrder = order.get(left) ?? Number.MAX_SAFE_INTEGER;
      const rightOrder = order.get(right) ?? Number.MAX_SAFE_INTEGER;
      if (leftOrder !== rightOrder) return leftOrder - rightOrder;
      return left.localeCompare(right, 'ru');
    });
  }, [manifest, fieldsBySection, details.sections]);

  // Подписи разделов: манифест → подпись раздела документа → код.
  const sectionTitles = useMemo(
    () => new Map(details.sections.map((section) => [section.code, section.title])),
    [details.sections]
  );

  const visibleFields = useMemo(() => {
    const bySection: Record<string, FormField[]> = {};
    let matched = 0;

    for (const code of sectionCodes) {
      const data = draft[code] ?? {};
      const list = (fieldsBySection[code] ?? []).filter((field) => {
        if (!matchesQuery(field, query)) return false;
        if (filter === 'required' && !field.required) return false;
        if (filter === 'empty' && isFilledValue(data[shortKey(code, field.fieldId)])) return false;

        return true;
      });

      if (list.length > 0) bySection[code] = list;
      matched += list.length;
    }

    return { bySection, matched };
  }, [sectionCodes, fieldsBySection, draft, query, filter]);

  /** Раздел, к которому ведёт ссылка из проверки: его и показываем в таблице. */
  const tableSection =
    (tableSectionChoice && visibleFields.bySection[tableSectionChoice] && tableSectionChoice) ||
    (focusSection && visibleFields.bySection[focusSection] && focusSection) ||
    Object.keys(visibleFields.bySection)[0] ||
    sectionCodes[0] ||
    'object';

  // Переход из таблицы замечаний: к полю, иначе — к началу раздела.
  useEffect(() => {
    if (!focusSection) return;

    const target =
      (focusField && window.document.getElementById(`field-${focusSection}-${focusField}`)) ||
      window.document.getElementById(`section-${focusSection}`);

    target?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }, [focusSection, focusField, loading, viewMode]);

  if (loading) return <LoadingSkeleton blocks={3} />;
  if (failure) return <ErrorAlert message={failure.message} />;

  const sections = Object.entries(visibleFields.bySection);
  const manifestEmpty = (manifest?.fields.length ?? 0) === 0;

  return (
    <div className={styles.editorLayout}>
      <div className={styles.editorMain}>
        <DocumentToolbar
          manifest={manifest}
          capabilities={capabilities}
          viewMode={viewMode}
          onViewMode={setViewOverride}
          query={query}
          onQuery={setQuery}
          filter={filter}
          onFilter={setFilter}
          matched={visibleFields.matched}
          saveState={saveState}
          savedAt={savedAt}
          dirty={Object.values(dirty).some(Boolean)}
          readOnly={readOnly}
          checking={checking}
          onSave={() => void saveNow()}
          onRunCheck={onRunCheck}
        />

        {saveFailure && <ErrorAlert message={saveFailure} />}

        {manifestEmpty && (
          <InfoAlert
            message="Шаблон полей не загружен"
            hint={`Для версии схемы ${schemaCode} нет каталога полей: форма не строится. Схема загружается на странице «XML-схемы» — шаблон собирается из XSD.`}
          />
        )}

        {/* Таблица: одно представление на весь документ, с переключателем раздела. */}
        {viewMode === 'table' && sections.length > 0 && (
          <>
            {sections.length > 1 && (
              <div className={styles.chips} role="group" aria-label="Раздел">
                {sections.map(([code]) => (
                  <button
                    key={code}
                    type="button"
                    className={clsx(styles.chip, tableSection === code && styles.chipActive)}
                    aria-pressed={tableSection === code}
                    onClick={() => setTableSectionChoice(code)}
                  >
                    {sectionLabel(code, manifest, sectionTitles)}
                  </button>
                ))}
              </div>
            )}

            <FieldTable
              fields={visibleFields.bySection[tableSection] ?? []}
              section={tableSection}
              data={draft[tableSection] ?? {}}
              readOnly={readOnly}
              fieldErrors={fieldErrors}
              onChange={(next) => changeSection(tableSection, next)}
              onOpenCard={(fieldId) => {
                setViewOverride('form');
                window.setTimeout(() => {
                  window.document
                    .getElementById(`field-${tableSection}-${fieldId}`)
                    ?.scrollIntoView({ behavior: 'smooth', block: 'center' });
                }, 60);
              }}
            />
          </>
        )}

        {/* Карточки и список: по разделу, с оглавлением справа. */}
        {viewMode !== 'table' &&
          sections.map(([code, fields]) => {
            const data = draft[code] ?? {};
            const isCollapsed = collapsed[code] === true;
            const required = fields.filter((field) => field.required);
            const filledRequired = required.filter((field) =>
              isFilledValue(data[shortKey(code, field.fieldId)])
            ).length;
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
                  <h2 className={styles.editorSectionTitle}>{sectionLabel(code, manifest, sectionTitles)}</h2>

                  <div className={styles.editorSectionMeta}>
                    <span className={styles.sectionCounter}>
                      {filledRequired} / {required.length || fields.length}
                      {required.length === 0 && ' заполнено'}
                    </span>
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
                </div>

                {!isCollapsed && (
                  <div className={styles.editorSectionBody}>
                    {viewMode === 'list' ? (
                      <FieldList
                        fields={fields}
                        section={code}
                        data={data}
                        schemaCode={schemaCode}
                        documentId={documentId}
                        readOnly={readOnly}
                        fieldErrors={fieldErrors}
                        // Таймеры автосохранения читаются внутри setTimeout, а не в рендере:
                        // правило refs здесь срабатывает ложно.
                        // eslint-disable-next-line react-hooks/refs
                        onChange={(next) => changeSection(code, next)}
                        focusField={focusSection === code ? focusField : null}
                      />
                    ) : (
                      groupFields(fields).map(([group, groupFields]) => (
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
                      ))
                    )}
                  </div>
                )}

                {/* Сквозная нумерация при большом каталоге: где мы внутри раздела. */}
                {!isCollapsed && viewMode === 'list' && (
                  <div className={styles.editorSectionFooter}>
                    <span className={styles.sectionProgressNumbers}>
                      В разделе: {fields.length} · обязательных: {required.length}
                    </span>
                    <Button
                      variant="secondary"
                      onClick={() => setFilter('empty')}
                      disabled={filledRequired === required.length && required.length > 0}
                    >
                      Показать незаполненные
                    </Button>
                  </div>
                )}
              </section>
            );
          })}

        {!manifestEmpty && sections.length === 0 && (
          <EmptyState
            title="Под фильтр ничего не подходит"
            hint="Измените запрос или сбросьте фильтр — поля есть, но все заполнены или не соответствуют условию."
          />
        )}
      </div>

      {/* Оглавление: только когда разделов несколько. */}
      {viewMode !== 'table' && capabilities.multiSection && (
        <aside className={styles.editorAside} aria-label="Разделы документа">
          <ul className={styles.sectionNav}>
            {sections.map(([code, fields]) => {
              const data = draft[code] ?? {};
              const required = fields.filter((field) => field.required);
              const filled = required.filter((field) =>
                isFilledValue(data[shortKey(code, field.fieldId)])
              ).length;
              const done =
                required.length === 0
                  ? fields.some((field) => isFilledValue(data[shortKey(code, field.fieldId)]))
                  : filled === required.length;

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
                      className={clsx(styles.sectionNavMark, done && styles.sectionNavMarkDone)}
                      aria-hidden="true"
                    >
                      {done ? '✓' : '·'}
                    </span>
                    <span className={styles.sectionNavText}>
                      <span className={styles.sectionNavTitle}>
                        {sectionLabel(code, manifest, sectionTitles)}
                      </span>
                      <span className={styles.sectionNavHint}>
                        {required.length > 0
                          ? `${filled} из ${required.length} обязательных · всего полей ${fields.length}`
                          : `полей ${fields.length}`}
                      </span>
                    </span>
                  </button>
                </li>
              );
            })}
          </ul>
        </aside>
      )}
    </div>
  );
};

export default EditorTab;
