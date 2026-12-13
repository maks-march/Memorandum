// frontend/src/pages/AdminPage/AdminSchemasTab.tsx
//
// Вкладка «XML-схемы» (макет 14). Версия схемы — комплект XSD + XSL +
// manifest.json: документ фиксирует версию при создании, поэтому правка
// комплекта — это новая версия, а не изменение старой.
//
// «Изменить» открывает карточку версии: даты, доступность, снятие с действия.
// Удаление разрешено, пока по версии нет документов (иначе 409).

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import {
  deleteSchemaVersion,
  getSchemaVersionsAdmin,
  updateSchemaVersion,
  type SchemaVersionAdminItem,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  Field,
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { Link } from 'react-router-dom';
import { formatDate } from '@/lib/format';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminPage.module.css';

type SchemasTabProps = {
  currentUser: { isServiceAdmin?: boolean } | null;
};

type EditForm = {
  publishedAt: string;
  effectiveFrom: string;
  isPublic: boolean;
  isActive: boolean;
};

/** Даты приходят ISO-строкой: input[type=date] понимает только yyyy-MM-dd. */
function toDateInput(value: string | null | undefined): string {
  return value ? value.slice(0, 10) : '';
}

export const AdminSchemasTab: React.FC<SchemasTabProps> = ({ currentUser }) => {
  const [versions, setVersions] = useState<SchemaVersionAdminItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [editing, setEditing] = useState<SchemaVersionAdminItem | null>(null);
  const [form, setForm] = useState<EditForm | null>(null);
  const [saving, setSaving] = useState(false);
  const [pendingDelete, setPendingDelete] = useState<SchemaVersionAdminItem | null>(null);
  const [busyCode, setBusyCode] = useState<string | null>(null);

  const canManage = currentUser?.isServiceAdmin === true;

  const load = useCallback(async () => {
    setLoading(true);
    setFailure(null);

    const result = await getSchemaVersionsAdmin();

    if (result.ok) setVersions(result.data);
    else setFailure(toFailure(result));

    setLoading(false);
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 5000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  const startEdit = (version: SchemaVersionAdminItem) => {
    setEditing(version);
    setForm({
      publishedAt: toDateInput(version.publishedAt),
      effectiveFrom: toDateInput(version.effectiveFrom),
      isPublic: version.isPublic !== false,
      isActive: version.isActive !== false,
    });
  };

  const saveEdit = async () => {
    if (!editing || !form) return;

    setSaving(true);
    const result = await updateSchemaVersion(editing.code, {
      publishedAt: form.publishedAt || null,
      effectiveFrom: form.effectiveFrom,
      isPublic: form.isPublic,
      isActive: form.isActive,
    });
    setSaving(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setEditing(null);
    setForm(null);
    setNotice(`Версия ${editing.code} обновлена`);
    void load();
  };

  const confirmDelete = async () => {
    if (!pendingDelete) return;

    const code = pendingDelete.code;
    setBusyCode(code);
    const result = await deleteSchemaVersion(code);
    setBusyCode(null);
    setPendingDelete(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setNotice(`Версия ${code} удалена`);
    void load();
  };

  if (loading) return <LoadingSkeleton blocks={2} />;

  return (
    <>
      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'forbidden'
              ? 'Управлять комплектами может администратор сервиса.'
              : failure.action === 'conflict'
                ? 'По версии уже есть документы: удаление запрещено, снимите флаг активности.'
                : undefined
          }
        />
      )}
      {notice && <SuccessAlert message={notice} />}

      <div className={styles.filters}>
        <AddSchemaLink canManage={canManage} />
        <Button variant="ghost" onClick={() => void load()}>
          Обновить
        </Button>
      </div>

      {versions.length === 0 ? (
        <EmptyState
          title="Схем нет"
          hint="Без действующей версии схемы нельзя создать документ: форма строится по её каталогу полей."
        />
      ) : (
        <div className={styles.tableCard}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th>Версия</th>
                <th title="Дата публикации в реестре">Опубликована</th>
                <th title="Дата начала действия">Начало действия</th>
                <th>Доступность</th>
                <th>Загрузил</th>
                <th aria-label="Действие" />
              </tr>
            </thead>
            <tbody>
              {versions.map((version) => {
                const archived = version.isActive === false;

                return (
                  <tr key={version.code} className={clsx(archived && styles.rowMuted)}>
                    <td className={styles.nameCell}>{version.code}</td>
                    <td>{version.publishedAt ? formatDate(version.publishedAt) : '—'}</td>
                    <td>{formatDate(version.effectiveFrom)}</td>
                    <td>
                      {archived ? (
                        <span className={styles.statusBlocked}>Архивирован</span>
                      ) : version.isPublic === false ? (
                        <span>Приватно</span>
                      ) : (
                        <span>Для пользователей</span>
                      )}
                    </td>
                    <td>{version.uploadedByName ?? '—'}</td>
                    <td className={styles.actionsCell}>
                      <button
                        type="button"
                        className={styles.pillAction}
                        disabled={!canManage || busyCode === version.code}
                        onClick={() => startEdit(version)}
                      >
                        Изменить
                      </button>
                      <button
                        type="button"
                        className={clsx(styles.pillAction, styles.pillDanger)}
                        disabled={!canManage || busyCode === version.code}
                        onClick={() => setPendingDelete(version)}
                      >
                        Удалить
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {!canManage && (
        <InfoAlert
          message="Доступен только просмотр"
          hint="Загружать, менять и удалять комплекты может администратор сервиса."
        />
      )}

      {editing && form && (
        <div className={ui.card}>
          <div className={ui.cardHeader}>
            <h2 className={ui.cardTitle}>Версия {editing.code}</h2>
            <div className={ui.buttonRow}>
              <Button variant="secondary" onClick={() => setEditing(null)} disabled={saving}>
                Отмена
              </Button>
              <Button variant="primary" onClick={() => void saveEdit()} disabled={saving}>
                {saving ? 'Сохраняем…' : 'Сохранить'}
              </Button>
            </div>
          </div>

          <div className={styles.editGrid}>
            <Field label="Дата публикации">
              {(id) => (
                <input
                  id={id}
                  type="date"
                  className={ui.input}
                  value={form.publishedAt}
                  onChange={(event) => setForm({ ...form, publishedAt: event.target.value })}
                />
              )}
            </Field>

            <Field label="Дата начала действия" required>
              {(id) => (
                <input
                  id={id}
                  type="date"
                  className={ui.input}
                  value={form.effectiveFrom}
                  onChange={(event) => setForm({ ...form, effectiveFrom: event.target.value })}
                />
              )}
            </Field>
          </div>

          <div className={styles.switchRow}>
            <span className={styles.switchLabel}>Доступность:</span>
            <div className={styles.segmented} role="group" aria-label="Доступность версии">
              <button
                type="button"
                className={!form.isPublic ? styles.segmentActive : styles.segment}
                onClick={() => setForm({ ...form, isPublic: false })}
              >
                Приватно
              </button>
              <button
                type="button"
                className={form.isPublic ? styles.segmentActive : styles.segment}
                onClick={() => setForm({ ...form, isPublic: true })}
              >
                Для всех пользователей
              </button>
            </div>
          </div>

          <label className={ui.checkboxRow}>
            <input
              type="checkbox"
              checked={!form.isActive}
              onChange={(event) => setForm({ ...form, isActive: !event.target.checked })}
            />
            <span>Снять с действия (архивировать версию)</span>
          </label>
        </div>
      )}

      <ConfirmDialog
        open={pendingDelete !== null}
        title="Удалить версию схемы?"
        text={
          pendingDelete
            ? `Версия ${pendingDelete.code} «${pendingDelete.title}» будет удалена вместе с XSD и каталогом полей. Документы, созданные по ней, останутся, но открыть их форму будет нечем.`
            : ''
        }
        confirmLabel="Удалить"
        variant="danger"
        busy={busyCode !== null}
        onConfirm={() => void confirmDelete()}
        onCancel={() => setPendingDelete(null)}
      />
    </>
  );
};

/** Кнопка «Добавить» из макета 14: ведёт на форму загрузки комплекта. */
const AddSchemaLink: React.FC<{ canManage: boolean }> = ({ canManage }) => (
  <Link
    className={clsx(styles.addButton, !canManage && styles.addButtonDisabled)}
    to="/admin/schemas?upload=1"
    aria-disabled={!canManage}
  >
    Добавить
  </Link>
);

export default AdminSchemasTab;
