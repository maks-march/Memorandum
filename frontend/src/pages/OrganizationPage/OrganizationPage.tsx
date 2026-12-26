import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  getCurrentOrganization,
  getOrganizationMembers,
  updateCurrentOrganization,
  ORGANIZATION_ROLE_LABELS,
  removeOrganizationMember,
  requestInviteCode,
  updateOrganizationMember,
  type OrganizationInfo,
  type OrganizationMember,
  type OrganizationRole,
} from '@/api';
import {
  useDashboardUser,
  useDashboardUserRefresh,
} from '@/components/layout/DashboardLayout/DashboardLayout';
import styles from './OrganizationPage.module.css';

const ASSIGNABLE_ROLES: OrganizationRole[] = ['OrgAdmin', 'Editor', 'Viewer'];
const INVITE_STORAGE_KEY = 'memorandum_org_invite_code';

interface StoredInvite {
  organizationId: number;
  code: string;
  expiresAt: string;
}

function readStoredInvite(organizationId: number | null): string | null {
  if (!organizationId) return null;
  try {
    const raw = sessionStorage.getItem(INVITE_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as StoredInvite;
    if (parsed.organizationId !== organizationId) return null;
    if (parsed.expiresAt && new Date(parsed.expiresAt).getTime() <= Date.now()) {
      sessionStorage.removeItem(INVITE_STORAGE_KEY);
      return null;
    }
    return parsed.code || null;
  } catch {
    return null;
  }
}

function writeStoredInvite(invite: StoredInvite): void {
  try {
    sessionStorage.setItem(INVITE_STORAGE_KEY, JSON.stringify(invite));
  } catch {
    // sessionStorage недоступен — игнорируем
  }
}

export const OrganizationPage: React.FC = () => {
  const user = useDashboardUser();
  const refreshUser = useDashboardUserRefresh();
  const [organization, setOrganization] = useState<OrganizationInfo | null>(null);
  const [members, setMembers] = useState<OrganizationMember[]>([]);
  const [positionDrafts, setPositionDrafts] = useState<Record<number, string>>({});
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [orgDraft, setOrgDraft] = useState<Partial<OrganizationInfo>>({});
  const [orgSaving, setOrgSaving] = useState(false);
  const [orgSaved, setOrgSaved] = useState(false);

  const [busyUserId, setBusyUserId] = useState<number | null>(null);
  const [pendingRemove, setPendingRemove] = useState<OrganizationMember | null>(null);
  const removeDialogRef = useRef<HTMLDialogElement | null>(null);

  const [inviteCode, setInviteCode] = useState<string | null>(null);
  const [inviteRole, setInviteRole] = useState<2 | 3>(2);
  const [inviteLoading, setInviteLoading] = useState(false);
  const [copied, setCopied] = useState(false);

  // Права на управление организацией и приглашениями на бэкенде проверяются строго по OrgAdmin.
  const isAdmin = user?.role === 'OrgAdmin';

  useEffect(() => {
    document.title = 'Сотрудники | Memorandum';
  }, []);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);

    const [orgRes, membersRes] = await Promise.all([
      getCurrentOrganization(),
      getOrganizationMembers(),
    ]);

    if (orgRes.ok) {
      setOrganization(orgRes.data);
      setOrgDraft(orgRes.data);
      setInviteCode((prev) => prev ?? readStoredInvite(orgRes.data.id));
    } else if (!user) {
      setError('Необходима авторизация для просмотра организации');
    } else {
      setError(orgRes.error);
    }

    if (membersRes.ok) {
      setMembers(membersRes.data);
      const drafts: Record<number, string> = {};
      for (const m of membersRes.data) {
        drafts[m.userId] = m.position ?? '';
      }
      setPositionDrafts(drafts);
    } else if (orgRes.ok) {
      setError(membersRes.error);
    }

    setLoading(false);
  }, [user]);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  useEffect(() => {
    const dialog = removeDialogRef.current;
    if (!dialog) return;
    if (pendingRemove && !dialog.open) {
      dialog.showModal();
    } else if (!pendingRemove && dialog.open) {
      dialog.close();
    }
  }, [pendingRemove]);

  const handleOrganizationSave = async (event: React.FormEvent) => {
    event.preventDefault();
    setActionError(null);
    setOrgSaved(false);
    setOrgSaving(true);
    const payload = {
      name: orgDraft.name ?? '',
      inn: orgDraft.inn ?? '',
      kpp: orgDraft.kpp ?? '',
      ogrn: orgDraft.ogrn ?? '',
      address: orgDraft.address ?? '',
      nrsNopriz: orgDraft.nrsNopriz ?? '',
      selfRegulatoryOrganization: orgDraft.selfRegulatoryOrganization ?? '',
      isForeign: Boolean(orgDraft.isForeign),
    };
    const result = await updateCurrentOrganization(payload);
    setOrgSaving(false);
    if (!result.ok) {
      setActionError(result.error);
      return;
    }
    setOrganization(result.data);
    setOrgDraft(result.data);
    setOrgSaved(true);
    void refreshUser();
  };

  const handlePositionSave = async (member: OrganizationMember) => {
    const nextPosition = (positionDrafts[member.userId] ?? '').trim();
    const currentPosition = (member.position ?? '').trim();
    if (nextPosition === currentPosition) return;
    setActionError(null);
    setBusyUserId(member.userId);
    const res = await updateOrganizationMember(member.userId, {
      position: nextPosition || null,
    });
    setBusyUserId(null);
    if (!res.ok) {
      setActionError(res.error);
      setPositionDrafts((prev) => ({ ...prev, [member.userId]: member.position ?? '' }));
      return;
    }
    setMembers((prev) =>
      prev.map((item) => (item.userId === member.userId ? res.data : item))
    );
    setPositionDrafts((prev) => ({ ...prev, [member.userId]: res.data.position ?? '' }));
  };

  const handleRoleChange = async (member: OrganizationMember, nextRole: OrganizationRole) => {
    if (member.role === nextRole) return;
    setActionError(null);
    setBusyUserId(member.userId);

    const res = await updateOrganizationMember(member.userId, { role: nextRole });
    setBusyUserId(null);

    if (!res.ok) {
      setActionError(res.error);
      return;
    }

    setMembers((prev) =>
      prev.map((item) => (item.userId === member.userId ? res.data : item))
    );
  };

  const handleConfirmRemove = async () => {
    if (!pendingRemove) return;
    const targetId = pendingRemove.userId;
    setActionError(null);
    setBusyUserId(targetId);

    const res = await removeOrganizationMember(targetId);
    setBusyUserId(null);
    setPendingRemove(null);

    if (!res.ok) {
      setActionError(res.error);
      return;
    }

    setMembers((prev) => prev.filter((item) => item.userId !== targetId));
  };

  const handleGenerateInvite = async () => {
    setActionError(null);
    setInviteLoading(true);
    setCopied(false);

    const res = await requestInviteCode(inviteRole);
    setInviteLoading(false);

    if (!res.ok) {
      setActionError(res.error);
      return;
    }

    setInviteCode(res.data.code);
    writeStoredInvite({
      organizationId: res.data.organizationId,
      code: res.data.code,
      expiresAt: res.data.expiresAt,
    });
  };

  const handleCopyInvite = async () => {
    if (!inviteCode) return;
    try {
      await navigator.clipboard.writeText(inviteCode);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      setActionError('Не удалось скопировать код в буфер обмена');
    }
  };

  const orgTitle = organization?.name || user?.organizationName || 'Организация';

  return (
    <div className={styles.container}>
      <p className={styles.subtitle}>Организация - {orgTitle}</p>
      <h1 className={styles.title}>Сотрудники</h1>

      {actionError && (
        <div role="alert" className={styles.alertError}>
          {actionError}
        </div>
      )}

      <div className={styles.tableWrapper}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>
                Сотрудник
              </th>
              <th scope="col" className={styles.th}>
                Почта
              </th>
              <th scope="col" className={styles.th}>
                Роль
              </th>
              <th scope="col" className={styles.thAction}>
                <span className={styles.visuallyHidden}>Действие</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  Загрузка сотрудников...
                </td>
              </tr>
            ) : error ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  {error}
                </td>
              </tr>
            ) : members.length === 0 ? (
              <tr>
                <td colSpan={4} className={styles.emptyCell}>
                  В организации пока нет сотрудников.
                </td>
              </tr>
            ) : (
              members.map((member) => {
                const isSelf = user?.id === member.userId;
                const isBusy = busyUserId === member.userId;

                return (
                  <tr key={member.userId} className={styles.tableRow}>
                    <td className={styles.td}>
                      <div className={styles.memberCell}>
                        <span className={styles.memberName}>{member.fullName}</span>
                        {isAdmin ? (
                          <input
                            type="text"
                            className={styles.positionInput}
                            value={positionDrafts[member.userId] ?? ''}
                            placeholder="Должность не указана"
                            aria-label={`Должность сотрудника ${member.fullName}`}
                            disabled={isBusy}
                            onChange={(e) =>
                              setPositionDrafts((prev) => ({
                                ...prev,
                                [member.userId]: e.target.value,
                              }))
                            }
                            onBlur={() => void handlePositionSave(member)}
                            onKeyDown={(e) => {
                              if (e.key === 'Enter') {
                                e.currentTarget.blur();
                              }
                            }}
                          />
                        ) : member.position ? (
                          <span className={styles.memberPosition}>{member.position}</span>
                        ) : null}
                      </div>
                    </td>
                    <td className={styles.td}>
                      <span className={styles.memberEmail}>{member.email}</span>
                    </td>
                    <td className={styles.td}>
                      {isAdmin ? (
                        <select
                          className={styles.roleSelect}
                          value={member.role}
                          disabled={isBusy || isSelf}
                          aria-label={`Роль сотрудника ${member.fullName}`}
                          onChange={(e) =>
                            void handleRoleChange(member, e.target.value as OrganizationRole)
                          }
                        >
                          {ASSIGNABLE_ROLES.map((role) => (
                            <option key={role} value={role}>
                              {ORGANIZATION_ROLE_LABELS[role]}
                            </option>
                          ))}
                        </select>
                      ) : (
                        <span className={styles.roleText}>
                          {ORGANIZATION_ROLE_LABELS[member.role] ?? member.role}
                        </span>
                      )}
                    </td>
                    <td className={styles.tdAction}>
                      {isSelf ? (
                        <span className={styles.selfBadge}>Это Вы</span>
                      ) : isAdmin ? (
                        <button
                          type="button"
                          className={styles.removeButton}
                          disabled={isBusy}
                          onClick={() => setPendingRemove(member)}
                        >
                          Исключить
                        </button>
                      ) : null}
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>

      <div className={styles.bottomCards}>
        {isAdmin && (
          <section className={styles.inviteCard} aria-labelledby="invite-heading">
            <h2 id="invite-heading" className={styles.inviteTitle}>
              Приглашение сотрудника
            </h2>

            <div className={styles.inviteCodeRow}>
              <span className={styles.inviteLabel}>Роль для нового сотрудника:</span>
              <select
                className={styles.roleSelect}
                aria-label="Роль приглашаемого сотрудника"
                value={inviteRole}
                disabled={inviteLoading}
                onChange={(e) => setInviteRole(Number(e.target.value) === 3 ? 3 : 2)}
              >
                <option value={2}>Редактор</option>
                <option value={3}>Наблюдатель</option>
              </select>
            </div>

            <div className={styles.inviteCodeRow}>
              <span className={styles.inviteLabel}>Код Вашей организации:</span>
              <output className={styles.inviteCodeBox} aria-live="polite">
                {inviteCode ?? 'Не создан'}
              </output>
            </div>

            <div className={styles.inviteActions}>
              <button
                type="button"
                className={styles.secondaryPillButton}
                onClick={() => void handleGenerateInvite()}
                disabled={inviteLoading}
              >
                {inviteLoading ? 'Генерация...' : 'Сгенерировать новый код'}
              </button>
              <button
                type="button"
                className={styles.primaryPillButton}
                onClick={() => void handleCopyInvite()}
                disabled={!inviteCode}
              >
                {copied ? 'Скопировано' : 'Скопировать'}
              </button>
            </div>
          </section>
        )}

        {!loading && organization && (
          <section aria-labelledby="org-details-title" className={styles.orgDetailsCard}>
            <h2 id="org-details-title" className={styles.inviteTitle}>
              Реквизиты организации
            </h2>
            {isAdmin ? (
              <form onSubmit={handleOrganizationSave} className={styles.orgForm}>
                <div className={styles.orgFormGrid}>
                  {(
                    [
                      ['name', 'Название'],
                      ['inn', 'ИНН'],
                      ['kpp', 'КПП'],
                      ['ogrn', 'ОГРН'],
                      ['address', 'Адрес'],
                      ['nrsNopriz', 'Реестр НОПРИЗ'],
                      ['selfRegulatoryOrganization', 'Саморегулируемая организация'],
                    ] as const
                  ).map(([key, label]) => (
                    <label
                      key={key}
                      className={`${styles.orgField} ${
                        key === 'name' || key === 'address' || key === 'selfRegulatoryOrganization'
                          ? styles.orgFieldFull
                          : ''
                      }`}
                    >
                      <span className={styles.orgFieldLabel}>{label}</span>
                      <input
                        type="text"
                        className={styles.orgInput}
                        value={String(orgDraft[key] ?? '')}
                        onChange={(e) => {
                          setOrgSaved(false);
                          setOrgDraft((prev) => ({ ...prev, [key]: e.target.value }));
                        }}
                      />
                    </label>
                  ))}
                </div>
                <label className={styles.orgCheckboxRow}>
                  <input
                    type="checkbox"
                    checked={Boolean(orgDraft.isForeign)}
                    onChange={(e) => {
                      setOrgSaved(false);
                      setOrgDraft((prev) => ({ ...prev, isForeign: e.target.checked }));
                    }}
                  />
                  <span>Иностранная организация</span>
                </label>
                <div className={styles.orgFormFooter}>
                  <button
                    type="submit"
                    className={styles.primaryPillButton}
                    disabled={orgSaving}
                  >
                    {orgSaving ? 'Сохранение...' : 'Сохранить реквизиты'}
                  </button>
                  {orgSaved && (
                    <span className={styles.orgSavedNote} role="status">
                      Реквизиты сохранены
                    </span>
                  )}
                </div>
              </form>
            ) : (
              <dl className={styles.orgDetailsList}>
                {(
                  [
                    ['Название', organization.name],
                    ['ИНН', organization.inn],
                    ['КПП', organization.kpp],
                    ['ОГРН', organization.ogrn],
                    ['Адрес', organization.address],
                    ['Реестр НОПРИЗ', organization.nrsNopriz],
                    ['Саморегулируемая организация', organization.selfRegulatoryOrganization],
                    ['Иностранная организация', organization.isForeign ? 'Да' : 'Нет'],
                  ] as const
                ).map(([label, value]) => (
                  <div key={label} className={styles.orgDetailsItem}>
                    <dt className={styles.orgDetailsTerm}>{label}</dt>
                    <dd className={styles.orgDetailsValue}>{value || '—'}</dd>
                  </div>
                ))}
              </dl>
            )}
          </section>
        )}
      </div>

      <dialog
        ref={removeDialogRef}
        className={styles.confirmDialog}
        aria-labelledby="remove-member-title"
        onClose={() => setPendingRemove(null)}
      >
        <h2 id="remove-member-title" className={styles.dialogTitle}>
          Исключить сотрудника?
        </h2>
        <p className={styles.dialogText}>
          Сотрудник {pendingRemove?.fullName} потеряет доступ к проектам и документам
          организации.
        </p>
        <div className={styles.dialogActions}>
          <button
            type="button"
            autoFocus
            disabled={busyUserId !== null}
            className={styles.secondaryPillButton}
            onClick={() => setPendingRemove(null)}
          >
            Отмена
          </button>
          <button
            type="button"
            disabled={busyUserId !== null}
            className={styles.dangerPillButton}
            onClick={() => void handleConfirmRemove()}
          >
            {busyUserId !== null ? 'Исключение...' : 'Исключить'}
          </button>
        </div>
      </dialog>
    </div>
  );
};

export default OrganizationPage;
