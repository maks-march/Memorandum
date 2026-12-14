// frontend/src/pages/DocumentPage/FieldList.tsx
//
// Список полей: компактные строки «подпись — значение», правка раскрывается
// по кнопке. Основное представление для больших каталогов из XSD: подпись и
// путь в XML видны сразу, а форма с контролом открывается только для выбранного
// поля — 2000 карточек одновременно браузер не тянет.

import React, { useState } from 'react';
import clsx from 'clsx';
import type { FormField } from '@/api';
import { displayValue, FIELD_KIND_LABELS } from './documentView';
import { FieldControl } from './FieldControl';
import { getFieldValue, isFilledValue, type SectionData } from './formData';
import styles from './DocumentPage.module.css';

type FieldListProps = {
  fields: FormField[];
  section: string;
  data: SectionData;
  schemaCode: string;
  documentId: number;
  readOnly: boolean;
  fieldErrors: Record<string, string>;
  onChange: (next: SectionData) => void;
  /** Поле, открытое по ссылке из проверки: показывается раскрытым. */
  focusField?: string | null;
};

export const FieldList: React.FC<FieldListProps> = ({
  fields,
  section,
  data,
  schemaCode,
  documentId,
  readOnly,
  fieldErrors,
  onChange,
  focusField,
}) => {
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});

  return (
    <ul className={styles.fieldList}>
      {fields.map((field) => {
        const value = getFieldValue(data, section, field.fieldId);
        const error = fieldErrors[`${section}::${field.fieldId}`];
        const isOpen = expanded[field.fieldId] === true || focusField === field.fieldId;
        const filled = isFilledValue(value);

        return (
          <li
            key={field.fieldId}
            id={`field-${section}-${field.fieldId}`}
            className={clsx(styles.fieldListItem, error && styles.fieldListItemError)}
          >
            <button
              type="button"
              className={styles.fieldListHeader}
              aria-expanded={isOpen}
              onClick={() =>
                setExpanded((prev) => ({ ...prev, [field.fieldId]: !isOpen }))
              }
            >
              <span className={styles.fieldListTitleBlock}>
                <span className={styles.fieldListLabel}>
                  {field.label}
                  {field.required && <span className={styles.fieldTableRequired}>*</span>}
                </span>
                <code className={styles.fieldListPath}>{field.xmlPath ?? field.fieldId}</code>
              </span>

              <span className={styles.fieldListRight}>
                <span
                  className={clsx(
                    styles.fieldListValue,
                    !filled && styles.fieldListValueEmpty,
                    error && styles.fieldListValueError
                  )}
                >
                  {error ?? displayValue(value)}
                </span>
                <span className={styles.fieldListKind}>{FIELD_KIND_LABELS[field.kind] ?? field.kind}</span>
                <svg
                  width="14"
                  height="14"
                  viewBox="0 0 16 16"
                  fill="none"
                  aria-hidden="true"
                  className={clsx(styles.fieldListChevron, isOpen && styles.fieldListChevronOpen)}
                >
                  <path
                    d="M3 6l5 5 5-5"
                    stroke="currentColor"
                    strokeWidth="1.8"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                </svg>
              </span>
            </button>

            {isOpen && (
              <div className={styles.fieldListBody}>
                <FieldControl
                  documentId={documentId}
                  field={field}
                  section={section}
                  data={data}
                  schemaCode={schemaCode}
                  readOnly={readOnly}
                  error={error}
                  onChange={onChange}
                />
              </div>
            )}
          </li>
        );
      })}
    </ul>
  );
};
