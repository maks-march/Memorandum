// frontend/src/pages/DocumentPage/ObjectEditForm.tsx
//
// Срез 2: заголовок, ответственный и снимок объекта в документе.
// Правка частичная — в запрос уходят только изменённые поля; подписи
// («Строительство») в запрос не попадают никогда, только коды домена.

import React, { useEffect, useMemo, useState } from 'react';
import {
  OBJECT_KIND_LABELS,
  WORK_TYPE_LABELS,
  getOktmo,
  getProjectMembers,
  getRegions,
  updateDocument,
  updateDocumentObject,
  type DictionaryItem,
  type DocumentDetails,
  type DocumentObjectPatch,
  type ObjectKindCode,
  type ProjectMember,
  type WorkTypeCode,
} from '@/api';
import { Button, ErrorAlert, Field, SuccessAlert } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatSavedAt, toFailure, type Failure } from '@/lib/errors';
import styles from './DocumentPage.module.css';

type ObjectEditFormProps = {
  details: DocumentDetails;
  readOnly: boolean;
  /** Сервер вернул карточку целиком — экран обновляет состояние и заголовок. */
  onSaved: (details: DocumentDetails) => void;
};

type FormState = {
  title: string;
  responsibleUserId: string;
  objectName: string;
  workType: WorkTypeCode;
  objectKind: ObjectKindCode;
  addressText: string;
  regionCode: string;
  oktmoCode: string;
};

function formFromDetails(details: DocumentDetails): FormState {
  return {
    title: details.document.title,
    responsibleUserId: details.responsible ? String(details.responsible.id) : '',
    objectName: details.object.objectName,
    workType: details.object.workType,
    objectKind: details.object.objectKind,
    addressText: details.object.addressText ?? '',
    regionCode: details.object.regionCode ?? '',
    oktmoCode: details.object.oktmoCode ?? '',
  };
}

export const ObjectEditForm: React.FC<ObjectEditFormProps> = ({ details, readOnly, onSaved }) => {
  const [form, setForm] = useState<FormState>(() => formFromDetails(details));
  const [members, setMembers] = useState<ProjectMember[]>([]);
  const [regions, setRegions] = useState<DictionaryItem[]>([]);
  const [oktmo, setOktmo] = useState<DictionaryItem[]>([]);

  const [savingMeta, setSavingMeta] = useState(false);
  const [savingObject, setSavingObject] = useState(false);
  const [metaFailure, setMetaFailure] = useState<Failure | null>(null);
  const [objectFailure, setObjectFailure] = useState<Failure | null>(null);
  const [metaSavedAt, setMetaSavedAt] = useState<Date | null>(null);
  const [objectSavedAt, setObjectSavedAt] = useState<Date | null>(null);

  const initial = useMemo(() => formFromDetails(details), [details]);

  useEffect(() => {
    setForm(formFromDetails(details));
  }, [details]);

  // Ответственные — участники проекта: назначать можно только их.
  useEffect(() => {
    let isMounted = true;
    getProjectMembers(details.document.projectId).then((result) => {
      if (isMounted && result.ok) setMembers(result.data);
    });
    return () => {
      isMounted = false;
    };
  }, [details.document.projectId]);

  // Регионы: список подгружается один раз, поиск идёт по уже полученному.
  useEffect(() => {
    let isMounted = true;
    getRegions().then((result) => {
      if (isMounted && result.ok) setRegions(result.data);
    });
    return () => {
      isMounted = false;
    };
  }, []);

  // ОКТМО активно только после выбора региона.
  useEffect(() => {
    setOktmo([]);
    if (!form.regionCode) return;

    let isMounted = true;
    getOktmo({ region: form.regionCode }).then((result) => {
      if (isMounted && result.ok) setOktmo(result.data);
    });
    return () => {
      isMounted = false;
    };
  }, [form.regionCode]);

  const metaDirty =
    form.title !== initial.title || form.responsibleUserId !== initial.responsibleUserId;

  const objectDirty =
    form.objectName !== initial.objectName ||
    form.workType !== initial.workType ||
    form.objectKind !== initial.objectKind ||
    form.addressText !== initial.addressText ||
    form.regionCode !== initial.regionCode ||
    form.oktmoCode !== initial.oktmoCode;

  const handleSaveMeta = async () => {
    setMetaFailure(null);

    const patch: { title?: string; responsibleUserId?: number | null } = {};

    if (form.title !== initial.title) patch.title = form.title.trim();
    if (form.responsibleUserId !== initial.responsibleUserId) {
      patch.responsibleUserId = form.responsibleUserId ? Number(form.responsibleUserId) : null;
    }

    if (Object.keys(patch).length === 0) return;

    setSavingMeta(true);
    const result = await updateDocument(details.document.id, patch);
    setSavingMeta(false);

    if (!result.ok) {
      setMetaFailure(toFailure(result));
      return;
    }

    setMetaSavedAt(new Date());
    onSaved(result.data);
  };

  const handleSaveObject = async () => {
    setObjectFailure(null);

    const patch: DocumentObjectPatch = {};

    if (form.objectName !== initial.objectName) patch.objectName = form.objectName.trim();
    if (form.workType !== initial.workType) patch.workType = form.workType;
    if (form.objectKind !== initial.objectKind) patch.objectKind = form.objectKind;
    if (form.addressText !== initial.addressText) patch.addressText = form.addressText.trim() || null;
    if (form.regionCode !== initial.regionCode) patch.regionCode = form.regionCode || null;
    if (form.oktmoCode !== initial.oktmoCode) {
      patch.oktmoCode = form.oktmoCode || null;
      const selected = oktmo.find((item) => item.code === form.oktmoCode);
      patch.oktmoName = selected ? selected.name : null;
    }

    if (Object.keys(patch).length === 0) return;

    setSavingObject(true);
    const result = await updateDocumentObject(details.document.id, patch);
    setSavingObject(false);

    if (!result.ok) {
      setObjectFailure(toFailure(result));
      return;
    }

    setObjectSavedAt(new Date());
    onSaved(result.data);
  };

  return (
    <>
      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Заголовок и ответственный</h2>
          {!readOnly && (
            <Button onClick={() => void handleSaveMeta()} disabled={savingMeta || !metaDirty}>
              {savingMeta ? 'Сохранение…' : 'Сохранить'}
            </Button>
          )}
        </div>

        {readOnly && <p className={ui.fieldHint}>Документ в архиве — поля доступны только для чтения.</p>}
        {metaSavedAt && <SuccessAlert message={`Сохранено в ${formatSavedAt(metaSavedAt)}`} />}
        {metaFailure && (
          <ErrorAlert
            message={metaFailure.message}
            hint={
              metaFailure.code === 'DOCUMENT_TITLE_DUPLICATE'
                ? 'В проекте уже есть документ с таким названием.'
                : undefined
            }
          />
        )}

        <Field
          label="Название документа"
          required
          error={metaFailure?.fieldErrors?.title?.[0]}
        >
          {(id) => (
            <input
              id={id}
              className={ui.input}
              type="text"
              value={form.title}
              readOnly={readOnly}
              onChange={(event) => setForm((prev) => ({ ...prev, title: event.target.value }))}
            />
          )}
        </Field>

        <Field
          label="Ответственный"
          hint="Только участники проекта — иначе ответственный не увидит документ."
          error={metaFailure?.fieldErrors?.responsibleUserId?.[0]}
        >
          {(id) => (
            <select
              id={id}
              className={ui.select}
              value={form.responsibleUserId}
              disabled={readOnly}
              onChange={(event) =>
                setForm((prev) => ({ ...prev, responsibleUserId: event.target.value }))
              }
            >
              <option value="">Не назначен</option>
              {members.map((member) => (
                <option key={member.userId} value={member.userId}>
                  {member.fullName}
                  {member.isResponsible ? ' (ответственный проекта)' : ''}
                </option>
              ))}
            </select>
          )}
        </Field>
      </div>

      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Сведения об объекте</h2>
          {!readOnly && (
            <Button onClick={() => void handleSaveObject()} disabled={savingObject || !objectDirty}>
              {savingObject ? 'Сохранение…' : 'Сохранить'}
            </Button>
          )}
        </div>

        <p className={ui.fieldHint} style={{ marginTop: 0 }}>
          Это снимок объекта внутри документа: правка здесь не меняет карточку проекта.
        </p>

        {objectSavedAt && <SuccessAlert message={`Сохранено в ${formatSavedAt(objectSavedAt)}`} />}
        {objectFailure && <ErrorAlert message={objectFailure.message} />}

        <Field label="Наименование объекта" required error={objectFailure?.fieldErrors?.objectName?.[0]}>
          {(id) => (
            <input
              id={id}
              className={ui.input}
              type="text"
              value={form.objectName}
              readOnly={readOnly}
              onChange={(event) => setForm((prev) => ({ ...prev, objectName: event.target.value }))}
            />
          )}
        </Field>

        <div className={styles.objectGrid}>
          <Field
            label="Вид работ"
            required
            hint="В запрос уходит код домена, не подпись."
            error={objectFailure?.fieldErrors?.workType?.[0]}
          >
            {(id) => (
              <select
                id={id}
                className={ui.select}
                value={form.workType}
                disabled={readOnly}
                onChange={(event) =>
                  setForm((prev) => ({ ...prev, workType: event.target.value as WorkTypeCode }))
                }
              >
                {(Object.keys(WORK_TYPE_LABELS) as WorkTypeCode[]).map((code) => (
                  <option key={code} value={code}>
                    {WORK_TYPE_LABELS[code]}
                  </option>
                ))}
              </select>
            )}
          </Field>

          <Field label="Тип объекта" required error={objectFailure?.fieldErrors?.objectKind?.[0]}>
            {(id) => (
              <select
                id={id}
                className={ui.select}
                value={form.objectKind}
                disabled={readOnly}
                onChange={(event) =>
                  setForm((prev) => ({ ...prev, objectKind: event.target.value as ObjectKindCode }))
                }
              >
                {(Object.keys(OBJECT_KIND_LABELS) as ObjectKindCode[]).map((code) => (
                  <option key={code} value={code}>
                    {OBJECT_KIND_LABELS[code]}
                  </option>
                ))}
              </select>
            )}
          </Field>

          <Field label="Регион" error={objectFailure?.fieldErrors?.regionCode?.[0]}>
            {(id) => (
              <select
                id={id}
                className={ui.select}
                value={form.regionCode}
                disabled={readOnly}
                onChange={(event) =>
                  setForm((prev) => ({
                    ...prev,
                    regionCode: event.target.value,
                    // ОКТМО принадлежит региону: при смене региона выбор сбрасывается.
                    oktmoCode: '',
                  }))
                }
              >
                <option value="">Не указан</option>
                {regions.map((region) => (
                  <option key={region.code} value={region.code}>
                    {region.name}
                  </option>
                ))}
              </select>
            )}
          </Field>

          <Field
            label="ОКТМО"
            hint={
              form.regionCode
                ? oktmo.length === 0
                  ? 'Для этого региона справочник ОКТМО пуст.'
                  : 'Список ограничен выбранным регионом.'
                : 'Сначала выберите регион — ОКТМО принадлежит субъекту РФ.'
            }
            error={objectFailure?.fieldErrors?.oktmoCode?.[0]}
          >
            {(id) => (
              <select
                id={id}
                className={ui.select}
                value={form.oktmoCode}
                disabled={readOnly || !form.regionCode}
                onChange={(event) => setForm((prev) => ({ ...prev, oktmoCode: event.target.value }))}
              >
                <option value="">Не указан</option>
                {oktmo.map((item) => (
                  <option key={item.code} value={item.code}>
                    {item.code} — {item.name}
                  </option>
                ))}
              </select>
            )}
          </Field>
        </div>

        <Field label="Адрес (местоположение)" error={objectFailure?.fieldErrors?.addressText?.[0]}>
          {(id) => (
            <input
              id={id}
              className={ui.input}
              type="text"
              value={form.addressText}
              readOnly={readOnly}
              onChange={(event) => setForm((prev) => ({ ...prev, addressText: event.target.value }))}
              placeholder="г. Екатеринбург, ул. Ленина, 15"
            />
          )}
        </Field>
      </div>
    </>
  );
};

export default ObjectEditForm;
