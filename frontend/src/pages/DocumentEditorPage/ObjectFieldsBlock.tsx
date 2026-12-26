import React, { useEffect, useId, useState } from 'react';
import {
  getDictionary,
  OBJECT_KIND_LABELS,
  WORK_TYPE_LABELS,
  type DictionaryItem,
  type DocumentObjectInfo,
} from '@/api';
import styles from './DocumentEditorPage.module.css';

interface ObjectFieldsBlockProps {
  value: DocumentObjectInfo;
  readOnly: boolean;
  fieldErrors?: Record<string, string>;
  onChange: (patch: Partial<DocumentObjectInfo>) => void;
}

function findObjectError(
  fieldErrors: Record<string, string> | undefined,
  keys: string[]
): string | undefined {
  if (!fieldErrors) return undefined;
  for (const key of keys) {
    const lower = key.toLowerCase();
    for (const [k, msg] of Object.entries(fieldErrors)) {
      if (k === lower || k.endsWith(`::${lower}`)) return msg;
    }
  }
  return undefined;
}

const OBJECT_KINDS = ['Industrial', 'NonIndustrial', 'Linear'] as const;
const WORK_TYPES = ['Construction', 'Reconstruction', 'MajorRepair', 'Demolition'] as const;

export const ObjectFieldsBlock: React.FC<ObjectFieldsBlockProps> = React.memo(({
  value,
  readOnly,
  fieldErrors,
  onChange,
}) => {
  const nameId = useId();
  const workTypeId = useId();
  const addressId = useId();
  const regionId = useId();
  const oktmoId = useId();

  const [regions, setRegions] = useState<DictionaryItem[]>([]);
  const [oktmoList, setOktmoList] = useState<DictionaryItem[]>([]);

  useEffect(() => {
    let active = true;
    Promise.all([getDictionary('regions'), getDictionary('oktmo')]).then(([rRes, oRes]) => {
      if (!active) return;
      if (rRes.ok) setRegions(rRes.data);
      if (oRes.ok) setOktmoList(oRes.data);
    });
    return () => {
      active = false;
    };
  }, []);

  const filteredOktmo = value.regionCode
    ? oktmoList.filter((o) => !o.parentCode || o.parentCode === value.regionCode)
    : oktmoList;

  const nameErr = findObjectError(fieldErrors, ['object.objectname', 'object.name']);
  const workTypeErr = findObjectError(fieldErrors, ['object.worktype']);
  const objectKindErr = findObjectError(fieldErrors, ['object.objectkind']);
  const addressErr = findObjectError(fieldErrors, ['object.address', 'object.addresstext']);
  const regionErr = findObjectError(fieldErrors, ['object.region', 'object.regioncode']);
  const oktmoErr = findObjectError(fieldErrors, ['object.oktmo', 'object.oktmocode']);

  return (
    <div className={styles.subCard}>
      <div className={styles.subCardStaticHeader}>
        <span className={styles.subCardTitle}>Общие сведения об объекте</span>
      </div>

      <div className={styles.subCardBody}>
        <div className={styles.fieldRow} data-field-id="object.name">
          <label htmlFor={nameId} className={styles.fieldLabel}>
            Наименование объекта<span className={styles.requiredMark}> *</span>
          </label>
          <div className={styles.fieldControlCol}>
            <input
              id={nameId}
              type="text"
              className={`${styles.textInput} ${nameErr ? styles.inputError : ''}`}
              placeholder="Многоквартирный жилой дом"
              value={value.objectName || ''}
              disabled={readOnly}
              aria-invalid={Boolean(nameErr)}
              onChange={(e) => onChange({ objectName: e.target.value })}
            />
            {nameErr && <p className={styles.fieldError}>{nameErr}</p>}
          </div>
        </div>

        <div className={styles.fieldRow} data-field-id="object.workType">
          <label htmlFor={workTypeId} className={styles.fieldLabel}>
            Вид работ<span className={styles.requiredMark}> *</span>
          </label>
          <div className={styles.fieldControlCol}>
            <select
              id={workTypeId}
              className={`${styles.selectInput} ${workTypeErr ? styles.inputError : ''}`}
              value={
                value.workType === 'CapitalRepair'
                  ? 'MajorRepair'
                  : value.workType || 'Construction'
              }
              disabled={readOnly}
              aria-invalid={Boolean(workTypeErr)}
              onChange={(e) => onChange({ workType: e.target.value })}
            >
              {WORK_TYPES.map((code) => (
                <option key={code} value={code}>
                  {WORK_TYPE_LABELS[code]}
                </option>
              ))}
            </select>
            {workTypeErr && <p className={styles.fieldError}>{workTypeErr}</p>}
          </div>
        </div>

        <div className={styles.fieldRow} data-field-id="object.objectKind">
          <span className={styles.fieldLabel}>
            Тип объекта<span className={styles.requiredMark}> *</span>
          </span>
          <div className={styles.fieldControlCol}>
            <div className={styles.radioStack} role="radiogroup" aria-label="Тип объекта">
              {OBJECT_KINDS.map((kind) => {
                const active = value.objectKind === kind;
                return (
                  <label
                    key={kind}
                    className={`${styles.radioCard} ${active ? styles.radioCardActive : ''}`}
                  >
                    <input
                      type="radio"
                      name="document-object-kind"
                      checked={active}
                      disabled={readOnly}
                      onChange={() => onChange({ objectKind: kind })}
                    />
                    <span>{OBJECT_KIND_LABELS[kind]}</span>
                  </label>
                );
              })}
            </div>
            {objectKindErr && <p className={styles.fieldError}>{objectKindErr}</p>}
          </div>
        </div>

        <div className={styles.fieldRow} data-field-id="object.address">
          <label htmlFor={addressId} className={styles.fieldLabel}>
            Адрес объекта<span className={styles.requiredMark}> *</span>
          </label>
          <div className={styles.fieldControlCol}>
            <input
              id={addressId}
              type="text"
              className={`${styles.textInput} ${addressErr ? styles.inputError : ''}`}
              placeholder="г. Первоуральск, ул. Ватутина 1"
              value={value.addressText || ''}
              disabled={readOnly}
              aria-invalid={Boolean(addressErr)}
              onChange={(e) => onChange({ addressText: e.target.value })}
            />
            {addressErr && <p className={styles.fieldError}>{addressErr}</p>}
          </div>
        </div>

        <div className={styles.fieldRow} data-field-id="object.region">
          <label htmlFor={regionId} className={styles.fieldLabel}>
            Регион
          </label>
          <div className={styles.fieldControlCol}>
            <select
              id={regionId}
              className={`${styles.selectInput} ${regionErr ? styles.inputError : ''}`}
              value={value.regionCode || ''}
              disabled={readOnly}
              aria-invalid={Boolean(regionErr)}
              onChange={(e) => {
                const nextRegion = e.target.value || null;
                const oktmoStillValid =
                  !value.oktmoCode ||
                  !nextRegion ||
                  oktmoList.some(
                    (o) =>
                      o.code === value.oktmoCode &&
                      (!o.parentCode || o.parentCode === nextRegion)
                  );
                onChange(
                  oktmoStillValid
                    ? { regionCode: nextRegion }
                    : { regionCode: nextRegion, oktmoCode: null, oktmoName: null }
                );
              }}
            >
              <option value="">Ничего не выбрано</option>
              {regions.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.code} — {r.name}
                </option>
              ))}
            </select>
            {regionErr && <p className={styles.fieldError}>{regionErr}</p>}
          </div>
        </div>

        <div className={styles.fieldRow} data-field-id="object.oktmo">
          <label htmlFor={oktmoId} className={styles.fieldLabel}>
            Код ОКТМО
          </label>
          <div className={styles.fieldControlCol}>
            <select
              id={oktmoId}
              className={`${styles.selectInput} ${oktmoErr ? styles.inputError : ''}`}
              value={value.oktmoCode || ''}
              disabled={readOnly}
              aria-invalid={Boolean(oktmoErr)}
              onChange={(e) => {
                const picked = oktmoList.find((o) => o.code === e.target.value);
                onChange({
                  oktmoCode: picked?.code ?? null,
                  oktmoName: picked?.name ?? null,
                });
              }}
            >
              <option value="">Ничего не выбрано</option>
              {filteredOktmo.map((o) => (
                <option key={o.code} value={o.code}>
                  {o.code} — {o.name}
                </option>
              ))}
            </select>
            {oktmoErr && <p className={styles.fieldError}>{oktmoErr}</p>}
          </div>
        </div>
      </div>
    </div>
  );
});
