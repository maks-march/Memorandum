import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  compileAdminSchemaVersion,
  deleteAdminSchemaVersion,
  getAdminSchemaVersions,
  setAdminSchemaVersionDefault,
  updateAdminSchemaVersion,
  type AdminSchemaVersionItem,
} from '@/api';
import { formatDateRu } from '@/utils/format';
import styles from './AdminPage.module.css';

interface AdminSchemasTabProps {
  onActionError: (msg: string | null) => void;
}

export const AdminSchemasTab: React.FC<AdminSchemasTabProps> = React.memo(({ onActionError }) => {
  const [schemas, setSchemas] = useState<AdminSchemaVersionItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [editingSchema, setEditingSchema] = useState<AdminSchemaVersionItem | null>(null);
  const [editPublic, setEditPublic] = useState(true);
  const [editRegistryCode, setEditRegistryCode] = useState('');
  const [editEffectiveTo, setEditEffectiveTo] = useState('');
  const [dialogError, setDialogError] = useState<string | null>(null);
  const [dialogSuccess, setDialogSuccess] = useState<string | null>(null);
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  const [saving, setSaving] = useState(false);

  const editDialogRef = useRef<HTMLDialogElement | null>(null);
  const editingSchemaRef = useRef<AdminSchemaVersionItem | null>(null);
  editingSchemaRef.current = editingSchema;

  const loadSchemas = useCallback(async (): Promise<AdminSchemaVersionItem[]> => {
    setLoading(true);
    setError(null);
    const res = await getAdminSchemaVersions();
    if (res.ok) {
      setSchemas(res.data);
      setLoading(false);
      return res.data;
    }
    setSchemas([]);
    setError(res.error);
    setLoading(false);
    return [];
  }, []);

  useEffect(() => {
    void loadSchemas();
  }, [loadSchemas]);

  useEffect(() => {
    const dialog = editDialogRef.current;
    if (!dialog) return;
    if (editingSchema && !dialog.open) {
      dialog.showModal();
    } else if (!editingSchema && dialog.open) {
      dialog.close();
    }
  }, [editingSchema]);

  const hasMultipleKinds = useMemo(
    () => new Set(schemas.map((s) => s.kind)).size > 1,
    [schemas]
  );

  const syncEditingSchema = useCallback(
    (latest: AdminSchemaVersionItem[], target: AdminSchemaVersionItem) => {
      // Не открываем диалог повторно, если пользователь уже закрыл его во время запроса
      if (!editingSchemaRef.current) return;
      const updated = latest.find(
        (item) => item.kind === target.kind && item.code === target.code
      );
      setEditingSchema(updated ?? null);
    },
    []
  );

  const handleOpenEdit = (schema: AdminSchemaVersionItem) => {
    onActionError(null);
    setDialogError(null);
    setDialogSuccess(null);
    setConfirmingDelete(false);
    setEditingSchema(schema);
    setEditPublic(schema.isPublic);
    setEditRegistryCode(schema.registryCode ?? '');
    setEditEffectiveTo(schema.effectiveTo ? schema.effectiveTo.slice(0, 10) : '');
  };

  const handleCloseEdit = () => {
    setEditingSchema(null);
    setDialogError(null);
    setDialogSuccess(null);
    setConfirmingDelete(false);
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
    setDialogSuccess(null);
    onActionError(null);

    const res = await updateAdminSchemaVersion(editingSchema.code, {
      kind: editingSchema.kind,
      isPublic: editPublic,
      registryCode: editRegistryCode.trim() || null,
      effectiveTo: editEffectiveTo.trim() || undefined,
    });
    setSaving(false);

    if (!res.ok) {
      setDialogError(res.error);
      return;
    }

    handleCloseEdit();
    await loadSchemas();
  };

  const handleRecompile = async () => {
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
    setDialogSuccess(null);
    setConfirmingDelete(false);
    onActionError(null);
    const target = editingSchema;
    const res = await compileAdminSchemaVersion(target.code, target.kind);
    setSaving(false);
    if (!res.ok) {
      setDialogError(res.error);
      return;
    }
    const latest = await loadSchemas();
    syncEditingSchema(latest, target);
    setDialogSuccess('Комплект схемы успешно пересобран.');
  };

  const handleSetDefault = async () => {
    if (!editingSchema || !editingSchema.isActive || editingSchema.isDefault) return;
    setSaving(true);
    setDialogError(null);
    setDialogSuccess(null);
    setConfirmingDelete(false);
    onActionError(null);
    const target = editingSchema;
    const result = await setAdminSchemaVersionDefault(target.code, target.kind);
    setSaving(false);

    const latest = await loadSchemas();
    if (!result.ok) {
      const msg = result.status === 409 ? (result.detail || result.error) : result.error;
      setDialogError(msg);
      onActionError(msg);
      syncEditingSchema(latest, target);
      return;
    }
    syncEditingSchema(latest, target);
    setDialogSuccess(`Версия ${target.code} назначена по умолчанию.`);
  };

  const handleConfirmDelete = async () => {
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
    setDialogSuccess(null);
    onActionError(null);
    const target = editingSchema;
    const res = await deleteAdminSchemaVersion(target.code, target.kind);
    setSaving(false);
    setConfirmingDelete(false);

    if (!res.ok) {
      const errMsg = res.status === 409 ? (res.detail || res.error) : res.error;
      setDialogError(errMsg);
      onActionError(errMsg);
      if (res.status === 409) {
        const latest = await loadSchemas();
        syncEditingSchema(latest, target);
      }
      return;
    }
    handleCloseEdit();
    await loadSchemas();
  };

  const canDeleteEditing = Boolean(
    editingSchema && !editingSchema.isDefault && editingSchema.documentsCount === 0
  );

  return (
    <section>
      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>Версия</th>
              <th scope="col" className={styles.th}>Опубликована</th>
              <th scope="col" className={styles.th}>Начало действия</th>
              <th scope="col" className={styles.th}>Доступность</th>
              <th scope="col" className={styles.th}>Документов</th>
              <th scope="col" className={styles.th}>Загрузил</th>
              <th scope="col" className={styles.thAction}>
                <span className={styles.visuallyHidden}>Действия</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Загрузка XML-схем...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : schemas.length === 0 ? (
              <tr>
                <td colSpan={7} className={styles.emptyCell}>
                  Загруженных XML-схем пока нет.
                </td>
              </tr>
            ) : (
              schemas.map((schema) => (
                <tr key={`${schema.kind}-${schema.code}`} className={styles.tableRow}>
                  <td className={styles.td}>
                    <div className={styles.schemaCodeCell}>
                      <div>
                        <span className={styles.boldText}>{schema.code}</span>
                        {schema.isDefault && (
                          <span className={styles.schemaMetaNote}> (по умолчанию)</span>
                        )}
                        {!schema.isActive && (
                          <span className={styles.schemaMetaNote}> (неактивна)</span>
                        )}
                      </div>
                      {(hasMultipleKinds || schema.kind !== 'explanatory-note') && (
                        <span className={styles.schemaKindCaption}>{schema.kindTitle}</span>
                      )}
                      {!schema.isRunnable && (
                        <span className={styles.schemaErrorCaption} role="status">
                          Не собрана: {schema.compileMessage || 'ошибка комплекта'}
                        </span>
                      )}
                    </div>
                  </td>
                  <td className={styles.td}>
                    {schema.publishedAt ? formatDateRu(schema.publishedAt) : '—'}
                  </td>
                  <td className={styles.td}>{formatDateRu(schema.effectiveFrom)}</td>
                  <td className={styles.td}>
                    {schema.isPublic ? 'Для пользователей' : 'Приватно'}
                  </td>
                  <td className={styles.td}>{schema.documentsCount}</td>
                  <td className={styles.td}>{schema.uploadedByName || 'Система'}</td>
                  <td className={styles.tdAction}>
                    <button
                      type="button"
                      className={styles.secondaryPillSmall}
                      onClick={() => handleOpenEdit(schema)}
                    >
                      Изменить
                    </button>
                  </td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>

      <dialog
        ref={editDialogRef}
        className={styles.editDialog}
        aria-labelledby="edit-schema-title"
        onClose={handleCloseEdit}
      >
        <h2 id="edit-schema-title" className={styles.dialogTitle}>
          Схема {editingSchema?.code}
        </h2>

        {editingSchema && (
          <p className={styles.dialogMeta}>
            {editingSchema.kindTitle} ·{' '}
            {editingSchema.isDefault
              ? 'По умолчанию'
              : editingSchema.isActive
                ? 'Активна'
                : 'Неактивна'}{' '}
            · Документов: {editingSchema.documentsCount}
          </p>
        )}

        {dialogError && (
          <div role="alert" className={styles.dialogError}>
            {dialogError}
          </div>
        )}

        {dialogSuccess && (
          <div role="status" className={styles.dialogSuccess}>
            {dialogSuccess}
          </div>
        )}

        {editingSchema?.compileMessage && (
          <p className={styles.dialogHint}>
            Статус компиляции: {editingSchema.compileMessage}
          </p>
        )}

        <form onSubmit={handleSave} className={styles.dialogForm}>
          <div className={styles.dialogField}>
            <span className={styles.dialogLabel}>Доступность</span>
            <div className={styles.segmentedSmall} role="radiogroup" aria-label="Доступность схемы">
              <button
                type="button"
                role="radio"
                aria-checked={!editPublic}
                className={`${styles.segSmallBtn} ${!editPublic ? styles.segSmallBtnActive : ''}`}
                onClick={() => setEditPublic(false)}
              >
                Приватно
              </button>
              <button
                type="button"
                role="radio"
                aria-checked={editPublic}
                className={`${styles.segSmallBtn} ${editPublic ? styles.segSmallBtnActive : ''}`}
                onClick={() => setEditPublic(true)}
              >
                Для всех пользователей
              </button>
            </div>
          </div>

          <label className={styles.dialogField}>
            <span className={styles.dialogLabel}>Код в реестре Минстроя</span>
            <input
              type="text"
              className={styles.dialogInput}
              placeholder="Например, П9.5"
              value={editRegistryCode}
              onChange={(e) => setEditRegistryCode(e.target.value)}
            />
          </label>

          <label className={styles.dialogField}>
            <span className={styles.dialogLabel}>Окончание действия</span>
            <input
              type="date"
              className={styles.dialogInput}
              value={editEffectiveTo}
              onChange={(e) => setEditEffectiveTo(e.target.value)}
            />
          </label>

          {editingSchema?.isActive && !editingSchema.isDefault && (
            <div className={styles.dialogDefaultRow}>
              <span className={styles.dialogHintInline}>
                Сделать эту версию основной для новых документов этого вида
              </span>
              <button
                type="button"
                className={styles.secondaryPillSmall}
                disabled={saving}
                onClick={() => void handleSetDefault()}
              >
                Назначить по умолчанию
              </button>
            </div>
          )}

          {editingSchema?.isDefault && (
            <p className={styles.dialogNote} role="note">
              Нельзя удалить: версия выбрана по умолчанию. Сначала назначьте по умолчанию другую
              активную версию того же вида.
            </p>
          )}

          {(editingSchema?.documentsCount ?? 0) > 0 && (
            <p className={styles.dialogNote} role="note">
              Нельзя удалить: по версии создано документов ({editingSchema?.documentsCount}).
            </p>
          )}

          {confirmingDelete && editingSchema && (
            <div className={styles.confirmDeleteBar} role="alert">
              <p className={styles.confirmDeleteText}>
                Удалить схему {editingSchema.code} ({editingSchema.kindTitle})? Документы не будут
                затронуты.
              </p>
              <div className={styles.confirmDeleteActions}>
                <button
                  type="button"
                  className={styles.secondaryPillSmall}
                  disabled={saving}
                  onClick={() => setConfirmingDelete(false)}
                >
                  Не удалять
                </button>
                <button
                  type="button"
                  className={styles.dangerPillSmall}
                  disabled={saving}
                  onClick={() => void handleConfirmDelete()}
                >
                  {saving ? 'Удаление...' : 'Подтвердить удаление'}
                </button>
              </div>
            </div>
          )}

          <div className={styles.dialogFooterSplit}>
            <div className={styles.dialogLeftBtns}>
              <button
                type="button"
                className={styles.secondaryPillSmall}
                disabled={saving}
                onClick={() => void handleRecompile()}
              >
                Пересобрать
              </button>
              <button
                type="button"
                className={styles.blockButton}
                disabled={saving || !canDeleteEditing}
                onClick={() => {
                  setDialogError(null);
                  setDialogSuccess(null);
                  setConfirmingDelete(true);
                }}
              >
                Удалить
              </button>
            </div>
            <div className={styles.dialogRightBtns}>
              <button
                type="button"
                autoFocus
                className={styles.secondaryPillSmall}
                disabled={saving}
                onClick={handleCloseEdit}
              >
                Отмена
              </button>
              <button
                type="submit"
                className={styles.primaryPillSmall}
                disabled={saving}
              >
                {saving ? 'Сохранение...' : 'Сохранить'}
              </button>
            </div>
          </div>
        </form>
      </dialog>
    </section>
  );
});
