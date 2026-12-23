import React, { useEffect, useId, useRef, useState } from 'react';
import {
  getDictionary,
  type DictionaryItem,
  type DocumentAttachmentItem,
  type FormField,
} from '@/api';
import { formatFileSizeRu } from '@/utils/format';
import { computeFileCrc32 } from './crc32';
import { isAttachmentField } from './editorData';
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
  attachments: DocumentAttachmentItem[];
  onChange: (nextValue: unknown) => void;
  onUploadAttachment: (fieldId: string, file: File) => Promise<void>;
  onDeleteAttachment: (attachmentId: number) => Promise<void>;
}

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
      const crc = await computeFileCrc32(file);
      setCrcMap((prev) => ({ ...prev, [file.name]: crc }));
      await onUploadAttachment(field.fieldId, file);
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

  const stringValue =
    value === null || value === undefined ? '' : typeof value === 'string' ? value : String(value);

  return (
    <div className={styles.fieldRow} data-field-id={field.fieldId}>
      {labelEl}
      <div className={styles.fieldControlCol}>
        {field.kind === 'Reference' && (dictLoading || dictOptions.length > 0) ? (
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
        ) : field.kind === 'Reference' && dictLoaded ? (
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
        ) : field.kind === 'Text' ? (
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
        ) : (
          <input
            id={inputId}
            type={
              field.kind === 'Date'
                ? 'date'
                : field.kind === 'Number'
                  ? 'number'
                  : 'text'
            }
            step={field.kind === 'Number' ? 'any' : undefined}
            min={field.kind === 'Number' && field.min != null ? field.min : undefined}
            max={field.kind === 'Number' && field.max != null ? field.max : undefined}
            maxLength={field.kind === 'String' && field.maxLength != null ? field.maxLength : undefined}
            className={`${styles.textInput} ${errorText ? styles.inputError : ''}`}
            placeholder={
              field.format === 'inn'
                ? 'ИНН (10 или 12 цифр)'
                : field.format === 'snils'
                  ? '000-000-000 00'
                  : field.kind === 'Number'
                    ? 'Введите число'
                    : 'Введите текст'
            }
            value={stringValue}
            disabled={readOnly}
            aria-invalid={Boolean(errorText)}
            onChange={(e) => {
              const raw = e.target.value;
              if (field.kind === 'Number') {
                if (raw === '') {
                  onChange('');
                  return;
                }
                const parsed = Number(raw);
                onChange(Number.isFinite(parsed) ? parsed : raw);
                return;
              }
              onChange(raw);
            }}
          />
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
                        aria-label={`Удалить файл ${att.fileName}`}
                        onClick={() => void onDeleteAttachment(att.id)}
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
