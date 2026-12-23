import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  compileAdminSchemaVersion,
  deleteAdminSchemaVersion,
  getAdminSchemaVersions,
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
    } else {
      setSchemas([]);
      setError(res.error);
    }
    setLoading(false);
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

  const handleDelete = async () => {
    if (!editingSchema) return;
    setSaving(true);
    setDialogError(null);
    onActionError(null);
    const res = await deleteAdminSchemaVersion(editingSchema.code, editingSchema.kind);
    setSaving(false);
    if (!res.ok) {
      setDialogError(res.error);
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
              <th scope="col" className={styles.th}>Версия</th>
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
                <td colSpan={6} className={styles.emptyCell}>
                  Загрузка XML-схем...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={6} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : schemas.length === 0 ? (
              <tr>
                <td colSpan={6} className={styles.emptyCell}>
                  Загруженных XML-схем пока нет.
                </td>
              </tr>
            ) : (
              schemas.map((schema) => (
                <tr key={`${schema.kind}-${schema.code}`} className={styles.tableRow}>
                  <td className={styles.td}>
                    <span className={styles.boldText}>{schema.code}</span>
                    {schema.isDefault && (
                      <span className={styles.schemaMetaNote}> (по умолчанию)</span>
                    )}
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
          Схема {editingSchema?.code}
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
                  (editingSchema?.documentsCount ?? 0) > 0 ||
                  Boolean(editingSchema?.isDefault)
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
