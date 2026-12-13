// frontend/src/pages/DocumentPage/FieldControl.tsx
//
// Поле формы по манифесту схемы: виджет выбирается по kind
// (String/Text/Number/Date/Boolean/Reference/Table). Подписи, обязательность
// и подсказки берутся из каталога полей, а не из кода экрана.

import React, { useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import {
  getDictionary,
  type DictionaryItem,
  type FormField,
  type FormFieldColumn,
} from '@/api';
import { AttachmentField } from './AttachmentField';
import { isFileField } from './fieldFormat';
import { Button, Field } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import {
  asBoolean,
  asRows,
  asStringArray,
  asText,
  getFieldValue,
  ruleHint,
  setFieldValue,
  type SectionData,
} from './formData';
import styles from './DocumentPage.module.css';

type FieldControlProps = {
  /** Документ нужен полям-файлам: вложение живёт отдельно от JSON. */
  documentId: number;
  field: FormField;
  section: string;
  data: SectionData;
  schemaCode: string;
  readOnly: boolean;
  /** Ошибка проверки по этому полю: подсвечивает ввод и даёт текст под ним. */
  error?: string;
  onChange: (next: SectionData) => void;
};

export const FieldControl: React.FC<FieldControlProps> = ({
  documentId,
  field,
  section,
  data,
  schemaCode,
  readOnly,
  error,
  onChange,
}) => {
  // Поле-файл: значения в JSON нет, есть вложения документа. Проверяется
  // сервером через `format = "file"` и код замечания `attached_file_missing`.
  if (isFileField(field)) {
    return (
      <AttachmentField
        documentId={documentId}
        section={section}
        fieldId={field.fieldId}
        label={field.label}
        required={field.required}
        readOnly={readOnly}
        error={error}
      />
    );
  }

  const raw = getFieldValue(data, section, field.fieldId);
  const hint = [field.hint, ruleHint(field.rules)].filter(Boolean).join(' ') || undefined;
  const update = (value: unknown) => onChange(setFieldValue(data, section, field.fieldId, value));

  switch (field.kind) {
    case 'Boolean':
      return (
        <div className={styles.fieldCheckbox}>
          <label className={ui.checkboxRow}>
            <input
              type="checkbox"
              checked={asBoolean(raw)}
              disabled={readOnly}
              onChange={(event) => update(event.target.checked)}
            />
            <span>
              {field.label}
              {field.required && <span className={ui.required}>*</span>}
            </span>
          </label>
          {hint && <span className={ui.fieldHint}>{hint}</span>}
          {error && <span className={ui.fieldError}>{error}</span>}
        </div>
      );

    case 'Table':
      return (
        <TableControl
          field={field}
          rows={asRows(raw)}
          readOnly={readOnly}
          error={error}
          onChange={update}
        />
      );

    case 'Reference':
      return (
        <ReferenceControl
          field={field}
          schemaCode={schemaCode}
          value={raw}
          readOnly={readOnly}
          error={error}
          hint={hint}
          onChange={update}
        />
      );

    case 'Text':
      return (
        <Field label={field.label} required={field.required} hint={hint} error={error}>
          {(id) => (
            <textarea
              id={id}
              className={clsx(ui.textarea, error && ui.textareaInvalid)}
              rows={3}
              readOnly={readOnly}
              value={asText(raw)}
              onChange={(event) => update(event.target.value)}
            />
          )}
        </Field>
      );

    case 'Number':
      return (
        <Field label={field.label} required={field.required} hint={hint} error={error}>
          {(id) => (
            <input
              id={id}
              className={clsx(ui.input, error && ui.inputInvalid)}
              inputMode="decimal"
              readOnly={readOnly}
              value={asText(raw)}
              onChange={(event) => update(event.target.value.replace(',', '.'))}
            />
          )}
        </Field>
      );

    case 'Date':
      return (
        <Field label={field.label} required={field.required} hint={hint} error={error}>
          {(id) => (
            <input
              id={id}
              type="date"
              className={clsx(ui.input, error && ui.inputInvalid)}
              readOnly={readOnly}
              value={asText(raw).slice(0, 10)}
              onChange={(event) => update(event.target.value)}
            />
          )}
        </Field>
      );

    default:
      return (
        <Field label={field.label} required={field.required} hint={hint} error={error}>
          {(id) => (
            <input
              id={id}
              className={clsx(ui.input, error && ui.inputInvalid)}
              readOnly={readOnly}
              value={asText(raw)}
              onChange={(event) => update(event.target.value)}
            />
          )}
        </Field>
      );
  }
};

/** Поле-ссылка: значения справочника; пока справочника нет — обычный ввод. */
const ReferenceControl: React.FC<{
  field: FormField;
  schemaCode: string;
  value: unknown;
  readOnly: boolean;
  error?: string;
  hint?: string;
  onChange: (value: unknown) => void;
}> = ({ field, schemaCode, value, readOnly, error, hint, onChange }) => {
  const [items, setItems] = useState<DictionaryItem[] | null>(null);
  const [loading, setLoading] = useState(Boolean(field.dictionary));

  useEffect(() => {
    if (!field.dictionary) return;

    let active = true;
    setLoading(true);

    void getDictionary(field.dictionary, schemaCode).then((list) => {
      if (!active) return;
      setItems(list.length > 0 ? list : null);
      setLoading(false);
    });

    return () => {
      active = false;
    };
  }, [field.dictionary, schemaCode]);

  const selected = asStringArray(value);

  // Справочник недоступен: поле работает как обычный ввод, форма не блокируется.
  if (!items) {
    return (
      <Field
        label={field.label}
        required={field.required}
        hint={loading ? 'Загружаем справочник…' : hint}
        error={error}
      >
        {(id) => (
          <input
            id={id}
            className={clsx(ui.input, error && ui.inputInvalid)}
            readOnly={readOnly}
            value={asText(value)}
            onChange={(event) => onChange(event.target.value)}
          />
        )}
      </Field>
    );
  }

  // Мультивыбор: несколько значений из справочника (макет 13 — галочки в столбик).
  const multiple = field.multiple === true || (field.kind === 'Reference' && isMultiPath(field));

  if (multiple) {
    return (
      <Field label={field.label} required={field.required} hint={hint} error={error}>
        {() => (
          <div className={styles.optionList}>
            {items.map((item) => {
              const checked = selected.includes(item.code);
              return (
                <label key={item.code} className={styles.optionRow}>
                  <input
                    type="checkbox"
                    checked={checked}
                    disabled={readOnly}
                    onChange={() =>
                      onChange(
                        checked
                          ? selected.filter((code) => code !== item.code)
                          : [...selected, item.code]
                      )
                    }
                  />
                  <span>{item.name}</span>
                </label>
              );
            })}
          </div>
        )}
      </Field>
    );
  }

  const current = asText(value);
  const options = items.some((item) => item.code === current)
    ? items
    : current
      ? [...items, { code: current, name: current }]
      : items;

  // Короткий справочник — радиокнопки в столбик, как в макете для «Тип объекта».
  if (options.length > 0 && options.length <= 5) {
    return (
      <Field label={field.label} required={field.required} hint={hint} error={error}>
        {() => (
          <div className={styles.optionList}>
            {options.map((item) => (
              <label
                key={item.code}
                className={clsx(styles.optionRow, current === item.code && styles.optionRowChecked)}
              >
                <input
                  type="radio"
                  name={`${field.section}-${field.fieldId}`}
                  checked={current === item.code}
                  disabled={readOnly}
                  onChange={() => onChange(item.code)}
                />
                <span>{item.name}</span>
              </label>
            ))}
          </div>
        )}
      </Field>
    );
  }

  return (
    <Field label={field.label} required={field.required} hint={hint} error={error}>
      {(id) => (
        <select
          id={id}
          className={clsx(ui.select, error && ui.selectInvalid)}
          disabled={readOnly}
          value={current}
          onChange={(event) => onChange(event.target.value || undefined)}
        >
          <option value="">Ничего не выбрано</option>
          {options.map((item) => (
            <option key={item.code} value={item.code}>
              {item.name}
            </option>
          ))}
        </select>
      )}
    </Field>
  );
};

/** Множественное значение в схеме: путь во множественном числе или явный признак. */
function isMultiPath(field: FormField): boolean {
  return field.xmlPath ? /s$/.test(field.xmlPath) || field.xmlPath.includes('List') : false;
}

/**
 * Повторяемые блоки: каждая строка — карточка, как в макете 13
 * («Документ», «Специалист»). Колонки и их подписи задаёт манифест;
 * без columns берём ключи из данных (или три стандартных).
 */
const TableControl: React.FC<{
  field: FormField;
  rows: SectionData[];
  readOnly: boolean;
  error?: string;
  onChange: (value: unknown) => void;
}> = ({ field, rows, readOnly, error, onChange }) => {
  const [open, setOpen] = useState(true);

  const columns = useMemo<FormFieldColumn[]>(() => {
    if (field.columns && field.columns.length > 0) return field.columns;

    const keys = Array.from(new Set(rows.flatMap((row) => Object.keys(row))));
    return (keys.length > 0 ? keys : ['name', 'unit', 'value']).map((key) => ({
      key,
      label: humanColumn(key),
    }));
  }, [field.columns, rows]);

  const updateCell = (rowIndex: number, key: string, value: string) => {
    onChange(rows.map((row, index) => (index === rowIndex ? { ...row, [key]: value } : row)));
  };

  const blankRow = () => Object.fromEntries(columns.map((column) => [column.key, '']));

  return (
    <div className={styles.tableField}>
      <div className={styles.tableFieldHead}>
        <div>
          <span className={styles.tableFieldLabel}>
            {field.label}
            {field.required && <span className={ui.required}>*</span>}
          </span>
          {(field.hint || ruleHint(field.rules)) && (
            <span className={ui.fieldHint}>
              {[field.hint, ruleHint(field.rules)].filter(Boolean).join(' ')}
            </span>
          )}
        </div>
        <button
          type="button"
          className={styles.collapseButton}
          aria-expanded={open}
          aria-label={open ? 'Свернуть блок' : 'Развернуть блок'}
          onClick={() => setOpen((value) => !value)}
        >
          <svg width="16" height="16" viewBox="0 0 16 16" fill="none" aria-hidden="true">
            <path
              d={open ? 'M3 10l5-5 5 5' : 'M3 6l5 5 5-5'}
              stroke="currentColor"
              strokeWidth="1.8"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
        </button>
      </div>

      {open && (
        <>
          {rows.length > 0 ? (
            <div className={styles.repeatList}>
              {rows.map((row, rowIndex) => (
                <div key={rowIndex} className={styles.repeatCard}>
                  <div className={styles.repeatHead}>
                    <span className={styles.repeatTitle}>
                      {field.itemLabel ?? 'Запись'} {rowIndex + 1}
                    </span>
                    {!readOnly && (
                      <button
                        type="button"
                        className={styles.removeIconButton}
                        aria-label={`Удалить ${field.itemLabel ?? 'запись'} ${rowIndex + 1}`}
                        onClick={() => onChange(rows.filter((_, index) => index !== rowIndex))}
                      >
                        <svg width="16" height="16" viewBox="0 0 16 16" fill="none" aria-hidden="true">
                          <path
                            d="M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8h5.8l.6-8"
                            stroke="currentColor"
                            strokeWidth="1.4"
                            strokeLinecap="round"
                            strokeLinejoin="round"
                          />
                        </svg>
                      </button>
                    )}
                  </div>

                  <div className={styles.repeatGrid}>
                    {columns.map((column) => {
                      const value = asText(row[column.key]);
                      const isLong = column.kind === 'Text' || column.key === 'description';

                      return (
                        <div key={column.key} className={styles.repeatRow}>
                          <label className={styles.repeatLabel} htmlFor={`${field.fieldId}-${rowIndex}-${column.key}`}>
                            {column.label}
                            {column.required && <span className={ui.required}>*</span>}
                          </label>

                          {isLong ? (
                            <textarea
                              id={`${field.fieldId}-${rowIndex}-${column.key}`}
                              className={ui.textarea}
                              rows={2}
                              readOnly={readOnly}
                              value={value}
                              onChange={(event) =>
                                updateCell(rowIndex, column.key, event.target.value)
                              }
                            />
                          ) : column.kind === 'Date' ? (
                            <input
                              id={`${field.fieldId}-${rowIndex}-${column.key}`}
                              type="date"
                              className={ui.input}
                              readOnly={readOnly}
                              value={value.slice(0, 10)}
                              onChange={(event) =>
                                updateCell(rowIndex, column.key, event.target.value)
                              }
                            />
                          ) : (
                            <input
                              id={`${field.fieldId}-${rowIndex}-${column.key}`}
                              className={ui.input}
                              readOnly={readOnly}
                              value={value}
                              onChange={(event) =>
                                updateCell(rowIndex, column.key, event.target.value)
                              }
                            />
                          )}
                        </div>
                      );
                    })}
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <p className={ui.fieldHint}>Записей пока нет</p>
          )}

          {!readOnly && (
            <div className={ui.buttonRow}>
              <Button variant="primary" onClick={() => onChange([...rows, blankRow()])}>
                Добавить
              </Button>
            </div>
          )}

          {error && <span className={ui.fieldError}>{error}</span>}
        </>
      )}
    </div>
  );
};

/** Заголовок колонки, если манифест не дал подписи: name → «Наименование». */
function humanColumn(column: string): string {
  const labels: Record<string, string> = {
    name: 'Наименование',
    title: 'Наименование',
    unit: 'Ед. изм.',
    value: 'Значение',
    code: 'Код',
    number: 'Номер',
    date: 'Дата',
    description: 'Описание',
  };
  return labels[column] ?? column;
}
