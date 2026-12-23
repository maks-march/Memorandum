import React, { useCallback, useEffect, useRef, useState } from 'react';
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
  const [saving, setSaving] = useState(false);

  const editDialogRef = useRef<HTMLDialogElement | null>(null);

  const loadSchemas = useCallback(async () => {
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

  const handleOpenEdit = (schema: AdminSchemaVersionItem) => {
    onActionError(null);
    setDialogError(null);
    setEditingSchema(schema);
    setEditPublic(schema.isPublic);
    setEditRegistryCode(schema.registryCode ?? '');
    setEditEffectiveTo(schema.effectiveTo ? schema.effectiveTo.slice(0, 10) : '');
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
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

    setEditingSchema(null);
    await loadSchemas();
  };

  const handleRecompile = async () => {
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
    onActionError(null);
    const res = await compileAdminSchemaVersion(editingSchema.code, editingSchema.kind);
    setSaving(false);
    if (!res.ok) {
      setDialogError(res.error);
      return;
    }
    setEditingSchema(null);
    await loadSchemas();
  };

  const handleSetDefault = async (target: AdminSchemaVersionItem) => {
    if (!target.isActive || target.isDefault) return;
    const current = schemas.find((item) => item.kind === target.kind && item.isDefault);
    const message = current
      ? `Назначить «${target.code}» версией по умолчанию для вида «${target.kindTitle}» вместо «${current.code}»?`
      : `Назначить «${target.code}» версией по умолчанию для вида «${target.kindTitle}»?`;
    if (!window.confirm(message)) return;

    setSaving(true);
    onActionError(null);
    const result = await setAdminSchemaVersionDefault(target.code, target.kind);
    setSaving(false);
    if (!result.ok) {
      onActionError(result.status === 409 ? (result.detail || result.error) : result.error);
      const latest = await loadSchemas();
      setEditingSchema((currentEditing) => currentEditing
        ? latest.find((item) => item.kind === currentEditing.kind && item.code === currentEditing.code) ?? null
        : currentEditing);
      return;
    }
    const latest = await loadSchemas();
    setEditingSchema((currentEditing) => currentEditing
      ? latest.find((item) => item.kind === currentEditing.kind && item.code === currentEditing.code) ?? currentEditing
      : currentEditing);
  };

  const handleDelete = async () => {
    if (!editingSchema) return;
    if (!window.confirm(`Удалить схему ${editingSchema.code} для вида «${editingSchema.kindTitle}»? Документы не будут затронуты.`)) return;
    setSaving(true);
    setDialogError(null);
    onActionError(null);
    const res = await deleteAdminSchemaVersion(editingSchema.code, editingSchema.kind);
    setSaving(false);
    if (!res.ok) {
      const errMsg = res.status === 409 ? (res.detail || res.error) : res.error;
      setDialogError(errMsg);
      onActionError(errMsg);
      if (res.status === 409) {
        const latest = await loadSchemas();
        setEditingSchema(
          latest.find((item) => item.kind === editingSchema.kind && item.code === editingSchema.code) ?? null
        );
      }
      return;
    }
    setEditingSchema(null);
    await loadSchemas();
  };

  return (
    <section>
      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>Вид документа</th>
              <th scope="col" className={styles.th}>Версия</th>
              <th scope="col" className={styles.th}>Состояние</th>
              <th scope="col" className={styles.th}>Опубликована</th>
              <th scope="col" className={styles.th}>Начало действия</th>
              <th scope="col" className={styles.th}>Доступность</th>
              <th scope="col" className={styles.th}>Загрузил</th>
              <th scope="col" className={styles.thAction} />
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={8} className={styles.emptyCell}>
                  Загрузка XML-схем...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={8} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : schemas.length === 0 ? (
              <tr>
                <td colSpan={8} className={styles.emptyCell}>
                  Загруженных XML-схем пока нет.
                </td>
              </tr>
            ) : (
              schemas.map((schema) => (
                <tr key={`${schema.kind}-${schema.code}`} className={styles.tableRow}>
                  <td className={styles.td}>{schema.kindTitle} <small>({schema.kind})</small></td>
                  <td className={styles.td}>
                    <span className={styles.boldText}>{schema.code}</span>
                    {schema.isDefault && (
                      <span className={styles.schemaMetaNote}> (по умолчанию)</span>
                    )}
                  </td>
                  <td className={styles.td}>
                    {schema.isDefault ? 'По умолчанию' : schema.isActive ? 'Активна' : 'Неактивна'}
                    {!schema.isRunnable && <div role="status">Не собрана: {schema.compileMessage || 'ошибка комплекта'}</div>}
                  </td>
                  <td className={styles.td}>
                    {formatDateRu(schema.publishedAt ?? schema.effectiveFrom)}
                  </td>
                  <td className={styles.td}>{formatDateRu(schema.effectiveFrom)}</td>
                  <td className={styles.td}>
                    {schema.isPublic ? 'Для пользователей' : 'Приватно'}
                  </td>
                  <td className={styles.td}>{schema.uploadedByName || 'Система'}</td>
                  <td className={styles.tdAction}>
                    <button
                      type="button"
                      className={styles.secondaryPillSmall}
                      onClick={() => handleOpenEdit(schema)}
                    >
                      Изменить
                    </button>
                    {schema.isActive && !schema.isDefault && (
                      <button
                        type="button"
                        className={styles.secondaryPillSmall}
                        disabled={saving}
                        onClick={() => void handleSetDefault(schema)}
                      >
                        Назначить по умолчанию
                      </button>
                    )}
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
        onClose={() => {
          setEditingSchema(null);
          setDialogError(null);
        }}
      >
        <h2 id="edit-schema-title" className={styles.dialogTitle}>
          Схема {editingSchema?.kindTitle} ({editingSchema?.kind}) — {editingSchema?.code}
        </h2>

        {dialogError && (
          <div role="alert" className={styles.dialogError}>
            {dialogError}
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
            <div className={styles.segmentedSmall}>
              <button
                type="button"
                className={`${styles.segSmallBtn} ${!editPublic ? styles.segSmallBtnActive : ''}`}
                onClick={() => setEditPublic(false)}
              >
                Приватно
              </button>
              <button
                type="button"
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
                disabled={
                  saving ||
                  Boolean(editingSchema?.isDefault) ||
                  (editingSchema?.documentsCount ?? 0) > 0
                }
                title={
                  editingSchema?.isDefault
                    ? 'Версия выбрана по умолчанию: сначала назначьте другую'
                    : (editingSchema?.documentsCount ?? 0) > 0
                      ? `По версии заполнено документов: ${editingSchema?.documentsCount}`
                      : undefined
                }
                onClick={() => void handleDelete()}
              >
                Удалить
              </button>
              {editingSchema?.isDefault && <small role="note">Нельзя удалить: версия выбрана по умолчанию. Сначала закройте это окно и назначьте по умолчанию другую активную версию того же вида.</small>}
              {editingSchema?.isActive && !editingSchema.isDefault && (
                <button type="button" className={styles.secondaryPillSmall} disabled={saving} onClick={() => void handleSetDefault(editingSchema)}>
                  Назначить эту версию по умолчанию
                </button>
              )}
              {(editingSchema?.documentsCount ?? 0) > 0 && <small role="note">Нельзя удалить: по версии создано документов ({editingSchema?.documentsCount}).</small>}
            </div>
            <div className={styles.dialogRightBtns}>
              <button
                type="button"
                autoFocus
                className={styles.secondaryPillSmall}
                onClick={() => setEditingSchema(null)}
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
