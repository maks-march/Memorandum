// frontend/src/pages/OrganizationPage/OrganizationPage.tsx
//
// Организация: реквизиты и сотрудники. Реквизиты правит только OrgAdmin —
// остальным поля показываются только для чтения, кнопка сохранения скрыта.
// Роль сотрудника меняется списком OrgAdmin | Editor | Viewer: значение
// ServiceAdmin в интерфейсе не предлагается.

import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  getCurrentUser,
  getOrganization,
  removeOrganizationMember,
  requestInviteCode,
  getOrganizationMembers,
  ORGANIZATION_ROLE_LABELS,
  updateOrganization,
  updateOrganizationMember,
  type Organization,
  type OrganizationMember,
  type OrganizationPatch,
  type OrganizationRole,
  type UserProfile,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  Field,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatSavedAt, toFailure, type Failure } from '@/lib/errors';
import styles from './OrganizationPage.module.css';

const ASSIGNABLE_ROLES: OrganizationRole[] = ['OrgAdmin', 'Editor', 'Viewer'];

type RequisitesForm = {
  name: string;
  inn: string;
  kpp: string;
  ogrn: string;
  address: string;
  isForeign: boolean;
  nrsNopriz: string;
  selfRegulatoryOrganization: string;
};

function formFromOrganization(organization: Organization): RequisitesForm {
  return {
    name: organization.name,
    inn: organization.inn ?? '',
    kpp: organization.kpp ?? '',
    ogrn: organization.ogrn ?? '',
    address: organization.address ?? '',
    isForeign: organization.isForeign,
    nrsNopriz: organization.nrsNopriz ?? '',
    selfRegulatoryOrganization: organization.selfRegulatoryOrganization ?? '',
  };
}

export const OrganizationPage: React.FC = () => {
  const [user, setUser] = useState<UserProfile | null>(null);
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [members, setMembers] = useState<OrganizationMember[]>([]);
  const [form, setForm] = useState<RequisitesForm | null>(null);

  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [memberFailure, setMemberFailure] = useState<Failure | null>(null);
  const [saving, setSaving] = useState(false);
  const [savedAt, setSavedAt] = useState<Date | null>(null);
  const [busyUserId, setBusyUserId] = useState<number | null>(null);
  const [pendingRemove, setPendingRemove] = useState<OrganizationMember | null>(null);
  const [inviteCode, setInviteCode] = useState<string | null>(null);
  const [inviteBusy, setInviteBusy] = useState(false);
  const [inviteCopied, setInviteCopied] = useState(false);

  const isOrgAdmin = user?.role === 'OrgAdmin' || user?.isServiceAdmin === true;

  const load = useCallback(async () => {
    const [organizationResult, membersResult] = await Promise.all([
      getOrganization(),
      getOrganizationMembers(),
    ]);

    if (!organizationResult.ok) {
      setFailure(toFailure(organizationResult));
    } else {
      setOrganization(organizationResult.data);
      setForm(formFromOrganization(organizationResult.data));
    }

    if (membersResult.ok) {
      setMembers(membersResult.data);
    }

    setLoading(false);
  }, []);

  useEffect(() => {
    document.title = 'Организация | Memorandum';
    void getCurrentUser().then(setUser);
    void load();
  }, [load]);

  useEffect(() => {
    if (!savedAt) return;
    const timeoutId = setTimeout(() => setSavedAt(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [savedAt]);

  const initial = useMemo(
    () => (organization ? formFromOrganization(organization) : null),
    [organization]
  );

  const dirty = Boolean(form && initial && JSON.stringify(form) !== JSON.stringify(initial));

  const handleSave = async () => {
    if (!form || !initial) return;

    setFailure(null);

    // Отправляются только изменённые поля: пустая строка очищает необязательное.
    const patch: OrganizationPatch = {};

    if (form.name !== initial.name) patch.name = form.name.trim();
    if (form.inn !== initial.inn) patch.inn = form.inn.trim() || null;
    if (form.kpp !== initial.kpp) patch.kpp = form.kpp.trim() || null;
    if (form.ogrn !== initial.ogrn) patch.ogrn = form.ogrn.trim() || null;
    if (form.address !== initial.address) patch.address = form.address.trim() || null;
    if (form.isForeign !== initial.isForeign) patch.isForeign = form.isForeign;
    if (form.nrsNopriz !== initial.nrsNopriz) patch.nrsNopriz = form.nrsNopriz.trim() || null;
    if (form.selfRegulatoryOrganization !== initial.selfRegulatoryOrganization) {
      patch.selfRegulatoryOrganization = form.selfRegulatoryOrganization.trim() || null;
    }

    if (Object.keys(patch).length === 0) return;

    setSaving(true);
    const result = await updateOrganization(patch);
    setSaving(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setOrganization(result.data);
    setForm(formFromOrganization(result.data));
    setSavedAt(new Date());
  };

  const handleMemberPatch = async (
    member: OrganizationMember,
    patch: { role?: OrganizationRole; position?: string | null }
  ) => {
    setMemberFailure(null);
    setBusyUserId(member.userId);

    const result = await updateOrganizationMember(member.userId, patch);
    setBusyUserId(null);

    if (!result.ok) {
      setMemberFailure(toFailure(result));
      return;
    }

    setMembers((prev) =>
      prev.map((item) => (item.userId === result.data.userId ? result.data : item))
    );
  };

  /** Исключение сотрудника: подтверждение → DELETE → перечитывание списка. */
  const handleRemoveMember = async () => {
    if (!pendingRemove) return;

    setMemberFailure(null);
    setBusyUserId(pendingRemove.userId);
    const result = await removeOrganizationMember(pendingRemove.userId);
    setBusyUserId(null);
    setPendingRemove(null);

    if (!result.ok) {
      setMemberFailure(toFailure(result));
      return;
    }

    setMembers((prev) => prev.filter((item) => item.userId !== pendingRemove.userId));
  };

  /** Код приглашения организации: показывается один раз, хранится только хеш. */
  const handleGenerateInvite = async () => {
    setInviteBusy(true);
    setMemberFailure(null);
    setInviteCopied(false);

    const result = await requestInviteCode('Editor');
    setInviteBusy(false);

    if (!result.ok) {
      setMemberFailure(toFailure(result));
      return;
    }

    setInviteCode(result.data.code);
  };

  const handleCopyInvite = async () => {
    if (!inviteCode) return;

    try {
      await navigator.clipboard.writeText(inviteCode);
      setInviteCopied(true);
    } catch {
      setMemberFailure({ message: 'Браузер не дал доступ к буферу обмена', action: 'none' });
    }
  };

  if (loading) {
    return (
      <div className={styles.container}>
        <LoadingSkeleton blocks={2} />
      </div>
    );
  }

  if (!organization || !form) {
    return (
      <div className={styles.container}>
        {failure ? (
          <ErrorAlert message={failure.message} />
        ) : (
          <EmptyState title="Организация не найдена" hint="Пользователь не состоит в организации." />
        )}
      </div>
    );
  }

  const readOnly = !isOrgAdmin;

  return (
    <div className={styles.container}>
      <p className={styles.breadcrumb}>Организация — {organization.name}</p>
      <h1 className={styles.title}>Сотрудники</h1>

      {savedAt && <SuccessAlert message={`Реквизиты сохранены в ${formatSavedAt(savedAt)}`} />}
      {failure && <ErrorAlert message={failure.message} />}
      {readOnly && (
        <p className={ui.fieldHint}>
          Реквизиты меняет администратор организации — у вас поля доступны только для чтения.
        </p>
      )}

      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Реквизиты</h2>
          {!readOnly && (
            <Button onClick={() => void handleSave()} disabled={saving || !dirty}>
              {saving ? 'Сохранение…' : 'Сохранить'}
            </Button>
          )}
        </div>

        <div className={styles.formGrid}>
          <Field label="Наименование" required error={failure?.fieldErrors?.name?.[0]}>
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={form.name}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, name: event.target.value })}
              />
            )}
          </Field>

          <Field label="ИНН" hint="10 цифр для организации." error={failure?.fieldErrors?.inn?.[0]}>
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                inputMode="numeric"
                value={form.inn}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, inn: event.target.value })}
              />
            )}
          </Field>

          <Field label="КПП" hint="9 цифр." error={failure?.fieldErrors?.kpp?.[0]}>
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                inputMode="numeric"
                value={form.kpp}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, kpp: event.target.value })}
              />
            )}
          </Field>

          <Field label="ОГРН" hint="13 цифр." error={failure?.fieldErrors?.ogrn?.[0]}>
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                inputMode="numeric"
                value={form.ogrn}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, ogrn: event.target.value })}
              />
            )}
          </Field>

          <Field label="Адрес" error={failure?.fieldErrors?.address?.[0]}>
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={form.address}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, address: event.target.value })}
              />
            )}
          </Field>

          <Field
            label="НРС НОПРИЗ организации"
            error={failure?.fieldErrors?.nrsNopriz?.[0]}
          >
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={form.nrsNopriz}
                readOnly={readOnly}
                onChange={(event) => setForm({ ...form, nrsNopriz: event.target.value })}
              />
            )}
          </Field>

          <Field
            label="Саморегулируемая организация"
            error={failure?.fieldErrors?.selfRegulatoryOrganization?.[0]}
          >
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={form.selfRegulatoryOrganization}
                readOnly={readOnly}
                onChange={(event) =>
                  setForm({ ...form, selfRegulatoryOrganization: event.target.value })
                }
              />
            )}
          </Field>

          <div className={ui.field}>
            <span className={ui.fieldLabel}>Иностранная организация</span>
            <label className={ui.checkboxRow}>
              <input
                type="checkbox"
                checked={form.isForeign}
                disabled={readOnly}
                onChange={(event) => setForm({ ...form, isForeign: event.target.checked })}
              />
              {form.isForeign ? 'Да' : 'Нет'}
            </label>
          </div>
        </div>
      </div>

      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Сотрудники</h2>
          <span className={ui.fieldHint}>Всего: {members.length}</span>
        </div>

        {memberFailure && (
          <ErrorAlert
            message={memberFailure.message}
            hint={
              memberFailure.code === 'LAST_ORG_ADMIN_REQUIRED'
                ? 'Администратор в организации должен остаться хотя бы один.'
                : undefined
            }
          />
        )}

        {members.length === 0 ? (
          <EmptyState title="Сотрудников нет" hint="Пригласите коллег на странице «Администрирование»." />
        ) : (
          <table className={styles.memberTable}>
            <thead>
              <tr>
                <th scope="col">Сотрудник</th>
                <th scope="col">Почта</th>
                <th scope="col">Роль</th>
                <th scope="col">
                  <span className={ui.visuallyHidden}>Действие</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {members.map((member) => {
                const isMe = member.userId === user?.id;
                const busy = busyUserId === member.userId;

                return (
                  <tr key={member.userId}>
                    <td>
                      <span className={styles.memberName}>{member.fullName}</span>
                    </td>
                    <td>
                      <span className={styles.memberMuted}>{member.email}</span>
                    </td>
                    <td>
                      {readOnly ? (
                        <span className={styles.memberMuted}>
                          {ORGANIZATION_ROLE_LABELS[member.role as OrganizationRole] ?? member.role}
                        </span>
                      ) : (
                        <select
                          className={styles.roleSelect}
                          value={member.role}
                          disabled={busy || isMe}
                          aria-label={`Роль сотрудника ${member.fullName}`}
                          onChange={(event) =>
                            void handleMemberPatch(member, {
                              role: event.target.value as OrganizationRole,
                            })
                          }
                        >
                          {ASSIGNABLE_ROLES.map((role) => (
                            <option key={role} value={role}>
                              {ORGANIZATION_ROLE_LABELS[role]}
                            </option>
                          ))}
                          {!ASSIGNABLE_ROLES.includes(member.role as OrganizationRole) && (
                            <option value={member.role}>{member.role}</option>
                          )}
                        </select>
                      )}
                    </td>
                    <td className={styles.memberActions}>
                      {isMe ? (
                        <span className={styles.meBadge}>Это Вы</span>
                      ) : readOnly ? (
                        <span className={styles.memberMuted}>
                          {member.isActive ? '' : 'отключён'}
                        </span>
                      ) : (
                        <button
                          type="button"
                          className={styles.removeButton}
                          disabled={busy}
                          onClick={() => setPendingRemove(member)}
                        >
                          Исключить
                        </button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>

      {/* Приглашение сотрудника: код организации из макета 2 */}
      <div className={styles.inviteCard}>
        <h2 className={styles.inviteTitle}>Приглашение сотрудника</h2>

        {inviteCode ? (
          <div className={styles.inviteRow}>
            <span className={styles.inviteLabel}>Код Вашей организации:</span>
            <code className={styles.inviteCode}>{inviteCode}</code>
          </div>
        ) : (
          <p className={styles.inviteHint}>
            Код действует до первого использования: сотрудник вводит его при регистрации и
            попадает в вашу организацию.
          </p>
        )}

        <div className={styles.inviteActions}>
          <Button
            variant="secondary"
            onClick={() => void handleGenerateInvite()}
            disabled={inviteBusy || readOnly}
          >
            {inviteBusy ? 'Создаём…' : inviteCode ? 'Сгенерировать новый код' : 'Сгенерировать код'}
          </Button>
          <Button variant="primary" onClick={() => void handleCopyInvite()} disabled={!inviteCode}>
            {inviteCopied ? 'Скопировано' : 'Скопировать'}
          </Button>
        </div>
      </div>

      <ConfirmDialog
        open={pendingRemove !== null}
        title="Исключить сотрудника?"
        text={
          pendingRemove
            ? `${pendingRemove.fullName} потеряет доступ к организации. Документы, которые он вёл, останутся на месте.`
            : ''
        }
        confirmLabel="Исключить"
        variant="danger"
        busy={busyUserId !== null}
        onConfirm={() => void handleRemoveMember()}
        onCancel={() => setPendingRemove(null)}
      />
    </div>
  );
};

export default OrganizationPage;
