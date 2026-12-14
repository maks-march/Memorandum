// frontend/src/pages/DocumentPage/FieldTable.tsx
//
// Табличное представление полей: строка — поле, значение правится на месте.
// Нужно там, где каталог большой и одинаковый по структуре (схемы, собранные
// из XSD): так видно десятки полей сразу, а не по одному в карточке.
//
// Типы полей подсказывают контрол: дата — input[type=date], число — number,
// «да/нет» — флажок, справочник и таблица правятся в карточке (тут показ).

import React from 'react';
import clsx from 'clsx';
import type { FormField } from '@/api';
import { displayValue, FIELD_KIND_LABELS } from './documentView';
import { getFieldValue, setFieldValue, type SectionData } from './formData';
import styles from './DocumentPage.module.css';

type FieldTableProps = {
  fields: FormField[];
  section: string;
  data: SectionData;
  readOnly: boolean;
  fieldErrors: Record<string, string>;
  onChange: (next: SectionData) => void;
  onOpenCard: (fieldId: string) => void;
};

export const FieldTable: React.FC<FieldTableProps> = ({
  fields,
  section,
  data,
  readOnly,
  fieldErrors,
  onChange,
  onOpenCard,
}) => {
  const commit = (field: FormField, value: unknown) => {
    onChange(setFieldValue(data, section, field.fieldId, value));
  };

  return (
    <div className={styles.fieldTableWrapper} role="region" aria-label="Поля документа">
      <table className={styles.fieldTable}>
        <thead>
          <tr>
            <th scope="col">Поле</th>
            <th scope="col">Значение</th>
            <th scope="col">Тип</th>
            <th scope="col">Путь в XML</th>
          </tr>
        </thead>

        <tbody>
          {fields.map((field) => {
            const value = getFieldValue(data, section, field.fieldId);
            const error = fieldErrors[`${section}::${field.fieldId}`];
            const complex = field.kind === 'Reference' || field.kind === 'Table' || field.multiple;

            return (
              <tr key={field.fieldId} id={`field-${section}-${field.fieldId}`} className={styles.fieldTableRow}>
                <th scope="row" className={styles.fieldTableName}>
                  <span className={styles.fieldTableLabel}>
                    {field.label}
                    {field.required && <span className={styles.fieldTableRequired}>*</span>}
                  </span>
                  {field.hint && <span className={styles.fieldTableHint}>{field.hint}</span>}
                  {error && <span className={styles.fieldTableError}>{error}</span>}
                </th>

                <td className={styles.fieldTableCell}>
                  {complex ? (
                    <div className={styles.fieldTableComplex}>
                      <span className={styles.fieldTableValue}>{displayValue(value)}</span>
                      <button
                        type="button"
                        className={styles.fieldTableOpen}
                        onClick={() => onOpenCard(field.fieldId)}
                      >
                        Открыть в карточке
                      </button>
                    </div>
                  ) : (
                    <input
                      className={clsx(styles.fieldTableInput, error && styles.fieldTableInputError)}
                      type={
                        field.kind === 'Date'
                          ? 'date'
                          : field.kind === 'Number'
                            ? 'number'
                            : field.kind === 'Boolean'
                              ? 'checkbox'
                              : 'text'
                      }
                      checked={field.kind === 'Boolean' ? Boolean(value) : undefined}
                      value={
                        field.kind === 'Boolean'
                          ? undefined
                          : typeof value === 'string' || typeof value === 'number'
                            ? String(value)
                            : ''
                      }
                      readOnly={readOnly}
                      disabled={readOnly}
                      aria-label={field.label}
                      aria-invalid={Boolean(error)}
                      onChange={(event) =>
                        commit(
                          field,
                          field.kind === 'Boolean' ? event.target.checked : event.target.value
                        )
                      }
                    />
                  )}
                </td>

                <td className={styles.fieldTableKind}>
                  {FIELD_KIND_LABELS[field.kind] ?? field.kind}
                </td>

                <td className={styles.fieldTablePath}>
                  <code>{field.xmlPath ?? '—'}</code>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
};
