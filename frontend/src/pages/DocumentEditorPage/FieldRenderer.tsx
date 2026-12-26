import React, { useEffect, useId, useRef, useState } from 'react';
import {
  getDictionary,
  type DictionaryItem,
  type DocumentAttachmentItem,
  type FormField,
} from '@/api';
import { formatFileSizeRu } from '@/utils/format';
import { computeFileCrc32 } from './crc32';
import { isAttachmentField, isGuidField, isSchemaVersionField } from './editorData';
import styles from './DocumentEditorPage.module.css';

export interface TableRowItem {
  name: string;
  unit: string;
  value: string;
}

interface FieldRendererProps {
  field: FormField;
  schemaCode?: string;
  value: unknown;
  errorText?: string;
  readOnly: boolean;
  repeatableLeaf?: boolean;
  attachments: DocumentAttachmentItem[];
  onChange: (nextValue: unknown) => void;
  onUploadAttachment: (fieldId: string, file: File) => Promise<boolean | void>;
  onDeleteAttachment: (attachmentId: number) => Promise<void>;
}

function generateUuid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    const v = c === 'x' ? r : (r & 0x3) | 0x8;
    return v.toString(16);
  });
}

function toDateTimeLocalValue(raw: string): string {
  const trimmed = raw.trim();
  if (!trimmed) return '';
  // "2026-12-24T12:30:00" or "2026-12-24T12:30:00Z" -> "2026-12-24T12:30"
  const match = trimmed.match(/^(\d{4}-\d{2}-\d{2})T(\d{2}:\d{2})/);
  if (match) return `${match[1]}T${match[2]}`;
  if (/^\d{4}-\d{2}-\d{2}$/.test(trimmed)) return `${trimmed}T00:00`;
  return trimmed;
}

interface NumericTextInputProps {
  id?: string;
  value: unknown;
  className: string;
  placeholder: string;
  disabled: boolean;
  invalid: boolean;
  onChange: (nextVal: unknown) => void;
}

/**
 * Управляемое числовое поле (`type="text" inputMode="decimal"`):
 * хранит промежуточный ввод ("56.", "56.0", "0.00", "-0.0") без мгновенной обрезки `.0`,
 * поддерживает запятую как десятичный разделитель и нормализует число на `blur`.
 */
const NumericTextInput: React.FC<NumericTextInputProps> = ({
  id,
  value,
  className,
  placeholder,
  disabled,
  invalid,
  onChange,
}) => {
  const external = value === null || value === undefined ? '' : String(value);
  const [rawText, setRawText] = useState(external);
  const [isFocused, setIsFocused] = useState(false);

  useEffect(() => {
    if (!isFocused) {
      setRawText(external);
    }
  }, [external, isFocused]);

  return (
    <input
      id={id}
      type="text"
      inputMode="decimal"
      autoComplete="off"
      className={className}
      placeholder={placeholder}
      value={isFocused ? rawText : external}
      disabled={disabled}
      aria-invalid={invalid}
      onFocus={() => {
        setIsFocused(true);
        setRawText(external);
      }}
      onChange={(e) => {
        const raw = e.target.value;
        setRawText(raw);
        const trimmed = raw.trim();
        if (trimmed === '') {
          onChange('');
          return;
        }
        const normalized = trimmed.replace(/\s+/g, '').replace(',', '.');
        const parsed = Number(normalized);
        // Эмитим число только когда его строковое представление не теряет хвостовые нули/точку
        // (например "56.0" или "56." остаются строкой до завершения ввода).
        if (Number.isFinite(parsed) && String(parsed) === normalized) {
          onChange(parsed);
        } else {
          onChange(normalized);
        }
      }}
      onBlur={() => {
        setIsFocused(false);
        const trimmed = rawText.trim();
        if (trimmed === '') {
          setRawText('');
          if (external !== '') onChange('');
          return;
        }
        const normalized = trimmed.replace(/\s+/g, '').replace(',', '.');
        const parsed = Number(normalized);
        if (Number.isFinite(parsed)) {
          setRawText(String(parsed));
          onChange(parsed);
        } else {
          setRawText(normalized);
          onChange(normalized);
        }
      }}
    />
  );
};

function normalizeTableRows(raw: unknown): TableRowItem[] {
  if (!Array.isArray(raw)) return [];
  return raw.map((entry) => {
    if (entry && typeof entry === 'object') {
      const obj = entry as Record<string, unknown>;
      return {
        name: String(obj.name ?? obj.indicator ?? obj.title ?? ''),
        unit: String(obj.unit ?? obj.measure ?? ''),
        value: String(obj.value ?? ''),
      };
    }
    return { name: String(entry ?? ''), unit: '', value: '' };
  });
}

function getTableColumns(field: FormField): [string, string, string] {
  const key = `${field.section} ${field.fieldId}`.toLowerCase();
  if (key.includes('composition')) {
    return ['Раздел / документ', 'Шифр документа', 'Примечание'];
  }
  if (key.includes('normative')) {
    return ['Описание нормативного требования', 'Обозначение документа', 'Примечание'];
  }
  return ['Наименование показателей', 'Ед. изм.', 'Значение'];
}

export const FieldRenderer: React.FC<FieldRendererProps> = React.memo(({
  field,
  schemaCode,
  value,
  errorText,
  readOnly,
  repeatableLeaf = false,
  attachments,
  onChange,
  onUploadAttachment,
  onDeleteAttachment,
}) => {
  const inputId = useId();
  const [dictOptions, setDictOptions] = useState<DictionaryItem[]>([]);
  const [dictLoading, setDictLoading] = useState(false);
  const [dictLoaded, setDictLoaded] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [deletingAttachmentId, setDeletingAttachmentId] = useState<number | null>(null);
  const [crcMap, setCrcMap] = useState<Record<string, string>>({});
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const sigInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (field.kind !== 'Reference' || !field.dictionary) {
      setDictOptions([]);
      setDictLoaded(true);
      return;
    }
    let active = true;
    setDictLoading(true);
    setDictLoaded(false);
    getDictionary(field.dictionary, schemaCode).then((res) => {
      if (!active) return;
      setDictOptions(res.ok ? res.data : []);
      setDictLoading(false);
      setDictLoaded(true);
    });
    return () => {
      active = false;
    };
  }, [field.kind, field.dictionary, schemaCode]);

  const fieldAttachments = attachments.filter((a) => a.fieldId === field.fieldId);
  const showAttachments = isAttachmentField(field);

  const handleFilePick = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;

    setUploading(true);
    try {
      const uploaded = await onUploadAttachment(field.fieldId, file);
      if (uploaded === false) return;
      const crc = await computeFileCrc32(file);
      setCrcMap((prev) => ({ ...prev, [file.name]: crc }));
      if (!value) {
        onChange(file.name);
      }
    } finally {
      setUploading(false);
    }
  };

  const labelEl = (
    <label htmlFor={inputId} className={styles.fieldLabel}>
      {field.label}
      {field.required && <span className={styles.requiredMark}> *</span>}
    </label>
  );

  // Таблица повторяющихся строк (ТЭП, нормативы, состав ПД — строго по Figma)
  if (field.kind === 'Table') {
    const rows = normalizeTableRows(value);
    const [col1, col2, col3] = getTableColumns(field);

    const updateRow = (index: number, patch: Partial<TableRowItem>) => {
      const next = rows.map((r, i) => (i === index ? { ...r, ...patch } : r));
      onChange(next);
    };

    const addRow = () => {
      onChange([...rows, { name: '', unit: '', value: '' }]);
    };

    const removeRow = (index: number) => {
      onChange(rows.filter((_, i) => i !== index));
    };

    const moveRow = (index: number, direction: -1 | 1) => {
      const target = index + direction;
      if (target < 0 || target >= rows.length) return;
      const next = [...rows];
      [next[index], next[target]] = [next[target], next[index]];
      onChange(next);
    };

    return (
      <div className={styles.tableFieldBlock} data-field-id={field.fieldId}>
        <div className={styles.tableFieldHeader}>
          <span className={styles.fieldLabel}>
            {field.label}
            {field.required && <span className={styles.requiredMark}> *</span>}
          </span>
        </div>

        <div className={styles.inlineTable}>
          <div className={styles.inlineTableHead}>
            <span className={styles.inlineTableColGrip} />
            <span className={styles.inlineTableColName}>{col1}</span>
            <span className={styles.inlineTableColUnit}>{col2}</span>
            <span className={styles.inlineTableColVal}>{col3}</span>
            <span className={styles.inlineTableColDel} />
          </div>

          {rows.length === 0 ? (
            <div className={styles.inlineTableEmpty}>Строки не добавлены</div>
          ) : (
            rows.map((row, idx) => (
              <div key={idx} className={styles.inlineTableRow}>
                <div className={styles.rowMoveButtons}>
                  <button
                    type="button"
                    className={styles.iconTinyButton}
                    disabled={readOnly || idx === 0}
                    aria-label="Переместить вверх"
                    onClick={() => moveRow(idx, -1)}
                  >
                    ↑
                  </button>
                  <button
                    type="button"
                    className={styles.iconTinyButton}
                    disabled={readOnly || idx === rows.length - 1}
                    aria-label="Переместить вниз"
                    onClick={() => moveRow(idx, 1)}
                  >
                    ↓
                  </button>
                </div>

                <input
                  type="text"
                  className={styles.tableCellInput}
                  placeholder={col1}
                  value={row.name}
                  disabled={readOnly}
                  onChange={(e) => updateRow(idx, { name: e.target.value })}
                />
                <input
                  type="text"
                  className={styles.tableCellInput}
                  placeholder={col2}
                  value={row.unit}
                  disabled={readOnly}
                  onChange={(e) => updateRow(idx, { unit: e.target.value })}
                />
                <input
                  type="text"
                  className={styles.tableCellInput}
                  placeholder={col3}
                  value={row.value}
                  disabled={readOnly}
                  onChange={(e) => updateRow(idx, { value: e.target.value })}
                />
                <button
                  type="button"
                  className={styles.trashButton}
                  disabled={readOnly}
                  aria-label="Удалить строку"
                  onClick={() => removeRow(idx)}
                >
                  <svg
                    width="15"
                    height="15"
                    viewBox="0 0 24 24"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth="2"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    aria-hidden="true"
                  >
                    <polyline points="3 6 5 6 21 6" />
                    <path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6" />
                    <path d="M10 11v6" />
                    <path d="M14 11v6" />
                  </svg>
                </button>
              </div>
            ))
          )}
        </div>

        {!readOnly && (
          <button type="button" className={styles.addSmallPill} onClick={addRow}>
            Добавить
          </button>
        )}

        {errorText && <p className={styles.fieldError}>{errorText}</p>}
      </div>
    );
  }

  // Булево поле — радио-карточки по Figma
  if (field.kind === 'Boolean') {
    const boolVal = value === true || value === 'true';
    const isUnset = value === undefined || value === null || value === '';

    return (
      <div className={styles.fieldRow} data-field-id={field.fieldId}>
        {labelEl}
        <div className={styles.fieldControlCol}>
          <div className={styles.radioStack} role="radiogroup" aria-label={field.label}>
            <label
              className={`${styles.radioCard} ${!isUnset && boolVal ? styles.radioCardActive : ''}`}
            >
              <input
                id={inputId}
                type="radio"
                name={inputId}
                checked={!isUnset && boolVal}
                disabled={readOnly}
                onChange={() => onChange(true)}
              />
              <span>Да</span>
            </label>
            <label
              className={`${styles.radioCard} ${!isUnset && !boolVal ? styles.radioCardActive : ''}`}
            >
              <input
                type="radio"
                name={inputId}
                checked={!isUnset && !boolVal}
                disabled={readOnly}
                onChange={() => onChange(false)}
              />
              <span>Нет</span>
            </label>
          </div>
          {field.hint && <p className={styles.fieldHint}>{field.hint}</p>}
          {errorText && <p className={styles.fieldError}>{errorText}</p>}
        </div>
      </div>
    );
  }

  const isVersionText = isSchemaVersionField(field);
  const isDateTimeField =
    field.kind === 'Date' &&
    (field.format?.toLowerCase() === 'datetime' ||
      (field.xmlPath ?? '').toLowerCase().endsWith('/exportdatetime'));
  const isGuid = isGuidField(field);
  const effectiveKind = isVersionText ? 'String' : field.kind;

  // Повторяемое листовое поле (поддерживает String, Text, Number, Date и Reference)
  if (repeatableLeaf) {
    const listValues: Array<string | number> = Array.isArray(value)
      ? value.map((v) =>
          v === null || v === undefined ? '' : typeof v === 'number' ? v : String(v)
        )
      : value !== undefined && value !== null && String(value).trim() !== ''
        ? [typeof value === 'number' ? value : String(value)]
        : [];

    const updateItem = (idx: number, nextVal: string | number) => {
      const next = listValues.map((item, i) => (i === idx ? nextVal : item));
      onChange(next);
    };

    const addItem = () => {
      onChange([...listValues, isGuid ? generateUuid() : '']);
    };

    const removeItem = (idx: number) => {
      onChange(listValues.filter((_, i) => i !== idx));
    };

    return (
      <div className={styles.fieldRow} data-field-id={field.fieldId}>
        {labelEl}
        <div className={styles.fieldControlCol}>
          <div className={styles.repeatableLeafList}>
            {listValues.length === 0 ? (
              <div className={styles.inlineTableEmpty}>Значения не добавлены</div>
            ) : (
              listValues.map((itemVal, idx) => {
                const itemStr = String(itemVal);
                return (
                  <div key={idx} className={styles.repeatableLeafRow}>
                    {effectiveKind === 'Reference' && dictOptions.length > 0 ? (
                      <select
                        id={idx === 0 ? inputId : undefined}
                        className={`${styles.selectInput} ${errorText ? styles.inputError : ''}`}
                        value={itemStr}
                        disabled={readOnly || dictLoading}
                        aria-invalid={Boolean(errorText)}
                        onChange={(e) => updateItem(idx, e.target.value)}
                      >
                        <option value="">Ничего не выбрано</option>
                        {itemStr &&
                          !dictLoading &&
                          !dictOptions.some((opt) => opt.code === itemStr) && (
                            <option value={itemStr}>{itemStr}</option>
                          )}
                        {dictOptions.map((opt) => (
                          <option key={opt.code} value={opt.code}>
                            {opt.name}
                          </option>
                        ))}
                      </select>
                    ) : effectiveKind === 'Text' ? (
                      <textarea
                        id={idx === 0 ? inputId : undefined}
                        className={`${styles.textareaInput} ${errorText ? styles.inputError : ''}`}
                        rows={2}
                        placeholder="Введите текст"
                        value={itemStr}
                        disabled={readOnly}
                        aria-invalid={Boolean(errorText)}
                        onChange={(e) => updateItem(idx, e.target.value)}
                      />
                    ) : effectiveKind === 'Number' ? (
                      <NumericTextInput
                        id={idx === 0 ? inputId : undefined}
                        value={itemVal}
                        className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
                        placeholder="Введите число"
                        disabled={readOnly}
                        invalid={Boolean(errorText)}
                        onChange={(next) =>
                          updateItem(idx, typeof next === 'number' ? next : String(next ?? ''))
                        }
                      />
                    ) : effectiveKind === 'Date' ? (
                      <input
                        id={idx === 0 ? inputId : undefined}
                        type={field.format?.toLowerCase() === 'datetime' ? 'datetime-local' : 'date'}
                        className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
                        value={
                          field.format?.toLowerCase() === 'datetime'
                            ? toDateTimeLocalValue(itemStr)
                            : itemStr
                        }
                        disabled={readOnly}
                        aria-invalid={Boolean(errorText)}
                        onChange={(e) => {
                          const raw = e.target.value;
                          if (field.format?.toLowerCase() === 'datetime') {
                            updateItem(idx, raw ? (raw.length === 16 ? `${raw}:00` : raw) : '');
                          } else {
                            updateItem(idx, raw);
                          }
                        }}
                      />
                    ) : (
                      <input
                        id={idx === 0 ? inputId : undefined}
                        type="text"
                        className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
                        placeholder={isGuid ? 'xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx' : 'Введите значение'}
                        value={itemStr}
                        disabled={readOnly}
                        aria-invalid={Boolean(errorText)}
                        onChange={(e) => updateItem(idx, e.target.value)}
                      />
                    )}
                    {!readOnly && (
                      <button
                        type="button"
                        className={styles.trashButton}
                        aria-label={`Удалить значение #${idx + 1}`}
                        onClick={() => removeItem(idx)}
                      >
                        −
                      </button>
                    )}
                  </div>
                );
              })
            )}
            {!readOnly && (
              <button type="button" className={styles.addSmallPill} onClick={addItem}>
                + Добавить
              </button>
            )}
          </div>
          {field.hint && <p className={styles.fieldHint}>{field.hint}</p>}
          {errorText && <p className={styles.fieldError}>{errorText}</p>}
        </div>
      </div>
    );
  }

  const stringValue =
    value === null || value === undefined ? '' : typeof value === 'string' ? value : String(value);

  return (
    <div className={styles.fieldRow} data-field-id={field.fieldId}>
      {labelEl}
      <div className={styles.fieldControlCol}>
        {effectiveKind === 'Reference' && (dictLoading || dictOptions.length > 0) ? (
          <select
            id={inputId}
            className={`${styles.selectInput} ${errorText ? styles.inputError : ''}`}
            value={stringValue}
            disabled={readOnly || dictLoading}
            aria-invalid={Boolean(errorText)}
            onChange={(e) => onChange(e.target.value)}
          >
            <option value="">
              {dictLoading ? 'Загрузка справочника...' : 'Ничего не выбрано'}
            </option>
            {stringValue &&
              !dictLoading &&
              !dictOptions.some((opt) => opt.code === stringValue) && (
                <option value={stringValue}>{stringValue}</option>
              )}
            {dictOptions.map((opt) => (
              <option key={opt.code} value={opt.code}>
                {opt.name}
              </option>
            ))}
          </select>
        ) : effectiveKind === 'Reference' && dictLoaded ? (
          <input
            id={inputId}
            type="text"
            className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
            placeholder="Введите код значения"
            value={stringValue}
            disabled={readOnly}
            aria-invalid={Boolean(errorText)}
            onChange={(e) => onChange(e.target.value)}
          />
        ) : effectiveKind === 'Text' ? (
          <textarea
            id={inputId}
            className={`${styles.textareaInput} ${errorText ? styles.inputError : ''}`}
            rows={3}
            placeholder="Введите текст"
            maxLength={field.maxLength ?? undefined}
            value={stringValue}
            disabled={readOnly}
            aria-invalid={Boolean(errorText)}
            onChange={(e) => onChange(e.target.value)}
          />
        ) : isDateTimeField ? (
          <input
            id={inputId}
            type="datetime-local"
            className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
            value={toDateTimeLocalValue(stringValue)}
            disabled={readOnly}
            aria-invalid={Boolean(errorText)}
            onChange={(e) => {
              const raw = e.target.value;
              onChange(raw ? (raw.length === 16 ? `${raw}:00` : raw) : '');
            }}
          />
        ) : effectiveKind === 'Number' ? (
          <NumericTextInput
            id={inputId}
            value={value}
            className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
            placeholder="Введите число"
            disabled={readOnly}
            invalid={Boolean(errorText)}
            onChange={onChange}
          />
        ) : (
          <div className={isGuid && !readOnly ? styles.inputWithAction : undefined}>
            <input
              id={inputId}
              type={
                effectiveKind === 'Date'
                  ? 'date'
                  : field.format === 'email'
                    ? 'email'
                    : 'text'
              }
              maxLength={effectiveKind === 'String' && field.maxLength != null ? field.maxLength : undefined}
              className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
              placeholder={
                isVersionText
                  ? 'Например, 4.01'
                  : isGuid
                    ? 'xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx'
                    : field.format === 'email'
                      ? 'info@company.ru'
                      : field.format === 'inn'
                        ? 'ИНН (10 или 12 цифр)'
                        : field.format === 'snils'
                          ? '000-000-000 00'
                          : 'Введите текст'
              }
              value={stringValue}
              disabled={readOnly}
              aria-invalid={Boolean(errorText)}
              onChange={(e) => onChange(e.target.value)}
            />
            {isGuid && !readOnly && (
              <button
                type="button"
                className={styles.inlineActionButton}
                onClick={() => onChange(generateUuid())}
              >
                Сгенерировать
              </button>
            )}
          </div>
        )}

        {showAttachments && (
          <div className={styles.attachmentBox}>
            <div className={styles.attachmentHeader}>Файл</div>
            {fieldAttachments.length === 0 ? (
              <p className={styles.attachmentEmpty}>Файлы не загружены...</p>
            ) : (
              <ul className={styles.attachmentList}>
                {fieldAttachments.map((att) => (
                  <li key={att.id} className={styles.attachmentChip}>
                    <span className={styles.attachmentName}>
                      {att.fileName} ({formatFileSizeRu(att.sizeBytes)}
                      {crcMap[att.fileName] ? `, CRC32: ${crcMap[att.fileName]}` : ''})
                    </span>
                    {!readOnly && (
                      <button
                        type="button"
                        className={styles.trashButton}
                        disabled={deletingAttachmentId === att.id}
                        aria-label={`Удалить файл ${att.fileName}`}
                        onClick={() => {
                          if (deletingAttachmentId === att.id) return;
                          setDeletingAttachmentId(att.id);
                          void onDeleteAttachment(att.id).finally(() => {
                            setDeletingAttachmentId((prev) => (prev === att.id ? null : prev));
                          });
                        }}
                      >
                        ×
                      </button>
                    )}
                  </li>
                ))}
              </ul>
            )}

            {!readOnly && (
              <div className={styles.attachmentButtons}>
                <input
                  ref={fileInputRef}
                  type="file"
                  className={styles.hiddenInput}
                  onChange={(e) => void handleFilePick(e)}
                />
                <input
                  ref={sigInputRef}
                  type="file"
                  accept=".sig,.sgn,.p7s"
                  className={styles.hiddenInput}
                  onChange={(e) => void handleFilePick(e)}
                />
                <button
                  type="button"
                  className={styles.uploadSmallPill}
                  disabled={uploading}
                  onClick={() => fileInputRef.current?.click()}
                >
                  {uploading ? 'Загрузка...' : 'Загрузить файлы'}
                </button>
                <button
                  type="button"
                  className={styles.sigSmallPill}
                  disabled={uploading}
                  onClick={() => sigInputRef.current?.click()}
                >
                  Добавить эл. подпись +
                </button>
              </div>
            )}
          </div>
        )}

        {field.hint && <p className={styles.fieldHint}>{field.hint}</p>}
        {errorText && <p className={styles.fieldError}>{errorText}</p>}
      </div>
    </div>
  );
});
