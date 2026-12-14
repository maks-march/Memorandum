// frontend/src/pages/AdminPage/AdminSchemasTab.tsx
//
// Вкладка «XML-схемы» (макет 14). Версия схемы — загруженный XSD и каталог
// полей, собранный из него: документ фиксирует версию при создании, поэтому
// правка схемы — это новая версия, а не изменение старой.
//
// «Изменить» открывает карточку версии: код реестра, срок действия, публичность.
// Версии идут отдельными группами по виду документа: код версии уникален внутри вида,
// и «01.07» у записки и у заключения — два разных комплекта.
// Удаления версии в API нет: комплект снимают новой загрузкой с выключенной доступностью.

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import {
  compileSchemaVersion,
  deleteSchemaVersion,
  getSchemaManifest,
  getSchemaVersionsAdmin,
  updateSchemaVersion,
  documentKindLabel,
  schemaKindOf,
  type SchemaVersionAdminItem,
} from '@/api';
import {
  Button,
  EmptyState,
  ErrorAlert,
  Field,
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
  ConfirmDialog,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { Link } from 'react-router-dom';
import { formatDate } from '@/lib/format';
import { toFailure, type Failure } from '@/lib/errors';
import { SchemaCatalogDialog } from './SchemaCatalogDialog';
import styles from './AdminPage.module.css';

type SchemasTabProps = {
  currentUser: { isServiceAdmin?: boolean } | null;
};

type EditForm = {
  registryCode: string;
  effectiveTo: string;
  isPublic: boolean;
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

  const [busyCode, setBusyCode] = useState<string | null>(null);
  /** Версия, которую собираются удалить: удаление необратимо, нужен подтверждающий шаг. */
  const [pendingDelete, setPendingDelete] = useState<SchemaVersionAdminItem | null>(null);
  /** Версия, для которой открыт состав комплекта и сравнение каталогов. */
  const [catalogOf, setCatalogOf] = useState<SchemaVersionAdminItem | null>(null);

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

  /** Пересборка комплекта: набор XSD и каталог полей собираются заново. */
  const recompile = async (version: SchemaVersionAdminItem) => {
    setBusyCode(version.code);
    const result = await compileSchemaVersion(version.code, schemaKindOf(version));
    setBusyCode(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setNotice(`Комплект ${version.code} собран`);
    void load();
  };

  /**
   * Состав комплекта: манифест версии для скачивания. Поля приходят тем же
   * набором, что читает загрузка XSD, — по нему видно, что распознается.
   */
  const downloadManifest = async (version: SchemaVersionAdminItem) => {
    setBusyCode(version.code);
    const result = await getSchemaManifest(version.code, schemaKindOf(version));
    setBusyCode(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    const blob = new Blob([JSON.stringify(result.data, null, 2)], {
      type: 'application/json;charset=utf-8',
    });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `manifest-${schemaKindOf(version)}-${version.code}.json`;
    link.click();
    URL.revokeObjectURL(url);

    setNotice(`Манифест ${version.code} выгружен: полей ${result.data.fields.length}`);
  };

  /**
   * Удаление версии (DELETE /admin/schema-versions/{code}). Сервер разрешает его,
   * только пока по версии нет документов и она не выбрана по умолчанию: иначе 409
   * с объяснением — версию тогда снимают с публикации новой загрузкой.
   */
  const removeVersion = async () => {
    const version = pendingDelete;

    if (!version) return;

    setPendingDelete(null);
    setBusyCode(version.code);

    const result = await deleteSchemaVersion(version.code, schemaKindOf(version));
    setBusyCode(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setNotice(`Версия ${version.code} удалена`);
    void load();
  };

  const startEdit = (version: SchemaVersionAdminItem) => {
    setEditing(version);
    setForm({
      registryCode: version.registryCode ?? '',
      effectiveTo: toDateInput(version.effectiveTo),
      isPublic: version.isPublic !== false,
    });
  };

  const saveEdit = async () => {
    if (!editing || !form) return;

    setSaving(true);
    // Сервер меняет только эти три поля; схема приходит загрузкой XSD.
    const result = await updateSchemaVersion(editing.code, {
      registryCode: form.registryCode.trim() || null,
      effectiveTo: form.effectiveTo || null,
      isPublic: form.isPublic,
      kind: schemaKindOf(editing),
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


  if (loading) return <LoadingSkeleton blocks={2} />;

  // Схем много — по одной на вид документа: группируем по коду вида.
  const groups = new Map<string, SchemaVersionAdminItem[]>();
  for (const version of versions) {
    const kind = schemaKindOf(version);
    const list = groups.get(kind);
    if (list) list.push(version);
    else groups.set(kind, [version]);
  }

  return (
    <>
      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'forbidden'
              ? 'Управлять комплектами может администратор сервиса.'
              : failure.code === 'SCHEMA_IN_USE'
                ? 'По версии уже заполняются документы: удалить её нельзя. Изменения оформляются новой версией схемы.'
                : failure.code === 'REFERENCE_IN_USE'
                  ? 'Версия выбрана по умолчанию: сначала назначьте другую актуальную версию.'
                  : failure.code === 'SCHEMA_AMBIGUOUS'
                    ? 'Код версии есть у нескольких видов документа: вид не определился, повторите действие из группы нужного вида.'
                    : failure.action === 'conflict'
                      ? 'Версия опубликована: правка и удаление запрещены, изменения оформляются новой версией схемы.'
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
        [...groups.entries()].map(([kind, list]) => (
          <section key={kind} className={styles.kindGroup}>
            <div className={styles.kindHeader}>
              <h3 className={styles.kindTitle}>
                {list[0]?.kindTitle ?? documentKindLabel(kind)}
              </h3>
              <span className={styles.kindCount}>
                версий: {list.length}
              </span>
            </div>

            <div className={styles.tableCard}>
              <table className={styles.table}>
                <thead>
                  <tr>
                    <th>Версия</th>
                    <th title="Дата публикации в реестре">Опубликована</th>
                    <th title="Дата начала действия">Начало действия</th>
                    <th title="Последняя дата действия редакции">Действует до</th>
                    <th>Доступность</th>
                    <th title="Версия предлагается по умолчанию при создании документа">Актуальная</th>
                    <th title="Код версии в реестре Минстроя">Реестр</th>
                    <th aria-label="Действие" />
                  </tr>
                </thead>
                <tbody>
                  {list.map((version) => {
                    const inactive = version.isActive === false;

                    return (
                      <tr key={`${kind}-${version.code}`} className={clsx(inactive && styles.rowMuted)}>
                        <td className={styles.nameCell}>{version.code}</td>
                        <td>{version.publishedAt ? formatDate(version.publishedAt) : '—'}</td>
                        <td>{formatDate(version.effectiveFrom)}</td>
                        <td>{version.effectiveTo ? formatDate(version.effectiveTo) : '—'}</td>
                        <td>
                          {inactive ? (
                            <span className={styles.statusBlocked}>Снята</span>
                          ) : version.isPublic === false ? (
                            <span>Приватно</span>
                          ) : (
                            <span>Для пользователей</span>
                          )}
                        </td>
                        <td>{version.isDefault ? 'да' : '—'}</td>
                        <td>{version.registryCode ?? '—'}</td>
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
                            className={styles.pillAction}
                            disabled={!canManage || busyCode === version.code}
                            title="Заново собрать набор XSD и каталог полей по загруженному комплекту"
                            onClick={() => void recompile(version)}
                          >
                            Пересобрать
                          </button>
                          <button
                            type="button"
                            className={styles.pillAction}
                            disabled={busyCode === version.code}
                            title="Скачать манифест комплекта: код версии и каталог полей"
                            onClick={() => void downloadManifest(version)}
                          >
                            Скачать манифест
                          </button>
                          <button
                            type="button"
                            className={styles.pillAction}
                            title="Состав комплекта: типы, словари и элементы из XSD, сравнение с другой версией"
                            onClick={() => setCatalogOf(version)}
                          >
                            Состав
                          </button>
                          <button
                            type="button"
                            className={clsx(styles.pillAction, styles.pillDanger)}
                            disabled={
                              !canManage || busyCode === version.code || (version.documentsCount ?? 0) > 0
                            }
                            title={
                              (version.documentsCount ?? 0) > 0
                                ? `По версии заполняется документов: ${version.documentsCount}. Удалить нельзя — снимите с публикации новой загрузкой`
                                : 'Удалить версию схемы вместе с каталогом полей. Версию по умолчанию сервер удалить не даст: 409'
                            }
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
          </section>
        ))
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
            <Field
              label="Код в реестре Минстроя"
              hint="Пустое значение снимает код: версия может быть служебной"
            >
              {(id) => (
                <input
                  id={id}
                  className={ui.input}
                  value={form.registryCode}
                  onChange={(event) => setForm({ ...form, registryCode: event.target.value })}
                />
              )}
            </Field>

            <Field
              label="Действует до"
              hint="Последняя дата действия редакции; раньше начала — ошибка"
            >
              {(id) => (
                <input
                  id={id}
                  type="date"
                  className={ui.input}
                  value={form.effectiveTo}
                  onChange={(event) => setForm({ ...form, effectiveTo: event.target.value })}
                />
              )}
            </Field>
          </div>

          <p className={ui.fieldHint}>
            Название, дата начала действия и доступность меняются только новой загрузкой
            комплекта: правкой эти поля не трогаются.
          </p>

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


        </div>
      )}

      {catalogOf && (
        <SchemaCatalogDialog
          version={catalogOf}
          versions={versions}
          onClose={() => setCatalogOf(null)}
        />
      )}

      <ConfirmDialog
        open={pendingDelete !== null}
        title="Удалить версию схемы?"
        text={
          pendingDelete
            ? `Версия ${pendingDelete.code} (${documentKindLabel(schemaKindOf(pendingDelete))}) будет удалена вместе с каталогом полей. Действие необратимо.`
            : ''
        }
        confirmLabel="Удалить"
        variant="danger"
        busy={pendingDelete !== null && busyCode === pendingDelete.code}
        onConfirm={() => void removeVersion()}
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
