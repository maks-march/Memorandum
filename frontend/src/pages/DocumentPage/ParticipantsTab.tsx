// frontend/src/pages/DocumentPage/ParticipantsTab.tsx
//
// Участники документа: застройщик, проектировщик, ГИП и остальные. Список
// сортируется по order; добавление и правка — в форме под таблицей,
// удаление — с подтверждением. Все мутации идут через sendMutation (XSRF внутри).

import React, { useEffect, useMemo, useState } from 'react';
import {
  PARTY_TYPE_LABELS,
  PARTICIPANT_KIND_LABELS,
  addDocumentParticipant,
  removeDocumentParticipant,
  updateDocumentParticipant,
  type DocumentParticipant,
  type ParticipantKind,
  type PartyTypeCode,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  Field,
  InfoAlert,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import {
  formatSnils,
  PARTY_TYPE_HINTS,
  PARTY_TYPE_REQUIREMENTS,
  PARTY_TYPES,
  PARTICIPANT_KINDS,
  requiredFieldErrors,
  snilsForServer,
  validateNrs,
  validateSnils,
} from './participants';
import styles from './DocumentPage.module.css';

type ParticipantsTabProps = {
  documentId: number;
  participants: DocumentParticipant[];
  readOnly: boolean;
  /** Карточка изменилась — экран обновляет данные целиком. */
  onChanged: (participants: DocumentParticipant[]) => void;
};

type FormState = {
  kind: ParticipantKind;
  partyType: PartyTypeCode;
  fullName: string;
  position: string;
  snils: string;
  nrsNopriz: string;
  order: string;
};

const EMPTY_FORM: FormState = {
  kind: 'Customer',
  partyType: 'Organization',
  fullName: '',
  position: '',
  snils: '',
  nrsNopriz: '',
  order: '1',
};

/** Уже занятые роли: вторая запись той же роли серверу не нужна. */
function takenKinds(participants: DocumentParticipant[], except?: ParticipantKind): Set<ParticipantKind> {
  return new Set(
    participants.filter((participant) => participant.kind !== except).map((participant) => participant.kind)
  );
}

export const ParticipantsTab: React.FC<ParticipantsTabProps> = ({
  documentId,
  participants,
  readOnly,
  onChanged,
}) => {
  const [editingKind, setEditingKind] = useState<ParticipantKind | null>(null);
  const [form, setForm] = useState<FormState>(EMPTY_FORM);
  const [formOpen, setFormOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [saved, setSaved] = useState<string | null>(null);
  const [pendingRemoval, setPendingRemoval] = useState<DocumentParticipant | null>(null);

  const sorted = useMemo(
    () => [...participants].sort((a, b) => a.order - b.order || a.kind.localeCompare(b.kind)),
    [participants]
  );

  const availableKinds = useMemo(() => {
    const taken = takenKinds(participants, editingKind ?? undefined);
    return PARTICIPANT_KINDS.filter((kind) => !taken.has(kind));
  }, [participants, editingKind]);

  useEffect(() => {
    if (!saved) return;
    const timeoutId = setTimeout(() => setSaved(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [saved]);

  const openCreate = () => {
    const nextKind = availableKinds[0] ?? 'Customer';
    setEditingKind(null);
    setForm({ ...EMPTY_FORM, kind: nextKind, order: String(participants.length + 1) });
    setFieldErrors({});
    setFailure(null);
    setFormOpen(true);
  };

  const openEdit = (participant: DocumentParticipant) => {
    setEditingKind(participant.kind);
    setForm({
      kind: participant.kind,
      partyType: participant.partyType,
      fullName: participant.fullName,
      position: participant.position ?? '',
      snils: participant.snils ? formatSnils(participant.snils) : '',
      nrsNopriz: participant.nrsNopriz ?? '',
      order: String(participant.order),
    });
    setFieldErrors({});
    setFailure(null);
    setFormOpen(true);
  };

  const closeForm = () => {
    setFormOpen(false);
    setEditingKind(null);
    setFieldErrors({});
  };

  const validate = (): boolean => {
    const errors: Record<string, string> = {};

    if (!form.fullName.trim()) {
      errors.fullName = 'Укажите наименование организации или ФИО.';
    }

    if (!editingKind && takenKinds(participants).has(form.kind)) {
      errors.kind = 'Этот участник уже добавлен: роль в документе одна.';
    }

    const snils = validateSnils(form.snils);
    if (snils) errors.snils = snils;

    const nrs = validateNrs(form.nrsNopriz);
    if (nrs) errors.nrsNopriz = nrs;

    // Обязательность по типу стороны проверяется только при добавлении:
    // при правке тип стороны не меняется и старые записи не блокируются.
    if (!editingKind) {
      Object.assign(
        errors,
        requiredFieldErrors({ partyType: form.partyType, snils: form.snils, nrs: form.nrsNopriz })
      );
    }

    const order = Number(form.order);
    if (!Number.isInteger(order) || order < 0) {
      errors.order = 'Порядок — целое неотрицательное число.';
    }

    setFieldErrors(errors);
    return Object.keys(errors).length === 0;
  };

  const handleSubmit = async (event: React.FormEvent) => {
    event.preventDefault();
    setFailure(null);

    if (!validate()) return;

    setBusy(true);

    const order = Number(form.order);
    const snils = snilsForServer(form.snils);
    const position = form.position.trim() || null;
    const nrs = form.nrsNopriz.trim() || null;

    const result = editingKind
      ? await updateDocumentParticipant(documentId, editingKind, {
          fullName: form.fullName.trim(),
          position,
          snils,
          nrsNopriz: nrs,
          order,
        })
      : await addDocumentParticipant(documentId, {
          kind: form.kind,
          partyType: form.partyType,
          fullName: form.fullName.trim(),
          position,
          snils,
          nrsNopriz: nrs,
          order,
        });

    setBusy(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    onChanged(result.data);
    setSaved(editingKind ? 'Участник изменён' : 'Участник добавлен');
    closeForm();
  };

  const handleRemove = async () => {
    if (!pendingRemoval) return;

    setBusy(true);
    const result = await removeDocumentParticipant(documentId, pendingRemoval.kind);
    setBusy(false);
    setPendingRemoval(null);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    onChanged(result.data);
    setSaved('Участник удалён');
  };

  const requirements = PARTY_TYPE_REQUIREMENTS[form.partyType];

  return (
    <div className={ui.card}>
      <div className={ui.cardHeader}>
        <h2 className={ui.cardTitle}>Участники подготовки документации</h2>
        {!readOnly && (
          <Button onClick={openCreate} disabled={availableKinds.length === 0 && !formOpen}>
            Добавить участника
          </Button>
        )}
      </div>

      {saved && <SuccessAlert message={saved} />}
      {failure && <ErrorAlert message={failure.message} />}

      {readOnly && (
        <InfoAlert message="Документ в архиве: участников можно только смотреть." />
      )}

      {sorted.length === 0 ? (
        <EmptyState
          title="Участники не указаны"
          hint="Добавьте застройщика, проектировщика и ГИП — они попадут в пояснительную записку."
        />
      ) : (
        <table className={styles.participantTable}>
          <thead>
            <tr>
              <th scope="col">Роль</th>
              <th scope="col">Сторона</th>
              <th scope="col">Наименование / ФИО</th>
              <th scope="col">Должность</th>
              <th scope="col">СНИЛС</th>
              <th scope="col">НРС</th>
              <th scope="col">Порядок</th>
              <th scope="col" aria-label="Действия" />
            </tr>
          </thead>
          <tbody>
            {sorted.map((participant) => (
              <tr key={participant.kind}>
                <td>
                  <span className={styles.participantName}>
                    {PARTICIPANT_KIND_LABELS[participant.kind] ?? participant.kind}
                  </span>
                </td>
                <td>
                  <span className={styles.participantMuted}>
                    {PARTY_TYPE_LABELS[participant.partyType] ?? participant.partyType}
                  </span>
                </td>
                <td>
                  <span className={styles.participantName}>{participant.fullName}</span>
                </td>
                <td>
                  <span className={styles.participantMuted}>{participant.position || '—'}</span>
                </td>
                <td>
                  <span className={styles.participantMuted}>{participant.snils || 'Не требуется'}</span>
                </td>
                <td>
                  <span className={styles.participantMuted}>{participant.nrsNopriz || 'Не требуется'}</span>
                </td>
                <td>
                  <span className={styles.participantMuted}>{participant.order}</span>
                </td>
                <td>
                  {!readOnly && (
                    <div className={styles.participantActions}>
                      <Button variant="ghost" onClick={() => openEdit(participant)}>
                        Изменить
                      </Button>
                      <Button variant="ghost" onClick={() => setPendingRemoval(participant)}>
                        Удалить
                      </Button>
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {formOpen && !readOnly && (
        <form className={styles.participantForm} onSubmit={(event) => void handleSubmit(event)}>
          <h3 className={styles.participantFormTitle}>
            {editingKind ? 'Изменить участника' : 'Новый участник'}
          </h3>

          {failure && <ErrorAlert message={failure.message} />}

          <div className={styles.participantFormRow}>
            <Field label="Роль" required error={fieldErrors.kind}>
              {(id) => (
                <select
                  id={id}
                  className={ui.select}
                  value={form.kind}
                  disabled={editingKind !== null}
                  onChange={(event) =>
                    setForm((prev) => ({ ...prev, kind: event.target.value as ParticipantKind }))
                  }
                >
                  {(editingKind
                    ? [editingKind]
                    : availableKinds.length > 0
                      ? availableKinds
                      : PARTICIPANT_KINDS
                  ).map((kind) => (
                    <option key={kind} value={kind}>
                      {PARTICIPANT_KIND_LABELS[kind]}
                    </option>
                  ))}
                </select>
              )}
            </Field>

            <Field
              label="Тип стороны"
              required
              hint={PARTY_TYPE_HINTS[form.partyType]}
            >
              {(id) => (
                <select
                  id={id}
                  className={ui.select}
                  value={form.partyType}
                  disabled={editingKind !== null}
                  onChange={(event) =>
                    setForm((prev) => ({ ...prev, partyType: event.target.value as PartyTypeCode }))
                  }
                >
                  {PARTY_TYPES.map((partyType) => (
                    <option key={partyType} value={partyType}>
                      {PARTY_TYPE_LABELS[partyType]}
                    </option>
                  ))}
                </select>
              )}
            </Field>
          </div>

          <Field
            label="Наименование организации или ФИО"
            required
            error={fieldErrors.fullName}
          >
            {(id) => (
              <input
                id={id}
                className={ui.input}
                type="text"
                value={form.fullName}
                onChange={(event) => setForm((prev) => ({ ...prev, fullName: event.target.value }))}
                placeholder="ООО «Проект» или Иванов Иван Иванович"
              />
            )}
          </Field>

          <div className={styles.participantFormRow}>
            <Field label="Должность" hint="Должность подписанта указывается для ФИО.">
              {(id) => (
                <input
                  id={id}
                  className={ui.input}
                  type="text"
                  value={form.position}
                  onChange={(event) => setForm((prev) => ({ ...prev, position: event.target.value }))}
                  placeholder="Главный инженер проекта"
                />
              )}
            </Field>

            <Field label="Порядок" required error={fieldErrors.order}>
              {(id) => (
                <input
                  id={id}
                  className={ui.input}
                  type="number"
                  min={0}
                  value={form.order}
                  onChange={(event) => setForm((prev) => ({ ...prev, order: event.target.value }))}
                />
              )}
            </Field>
          </div>

          <div className={styles.participantFormRow}>
            <Field
              label="СНИЛС"
              required={requirements.snils}
              hint="11 цифр; маска подставляется по мере ввода."
              error={fieldErrors.snils}
            >
              {(id) => (
                <input
                  id={id}
                  className={ui.input}
                  type="text"
                  inputMode="numeric"
                  value={form.snils}
                  onChange={(event) =>
                    setForm((prev) => ({ ...prev, snils: formatSnils(event.target.value) }))
                  }
                  placeholder="123-456-789 01"
                />
              )}
            </Field>

            <Field
              label="НРС НОПРИЗ"
              required={requirements.nrs}
              hint="П-123456, ПИ-123456, И-123456 или П-123-123456789012-2026."
              error={fieldErrors.nrsNopriz}
            >
              {(id) => (
                <input
                  id={id}
                  className={ui.input}
                  type="text"
                  value={form.nrsNopriz}
                  onChange={(event) =>
                    setForm((prev) => ({ ...prev, nrsNopriz: event.target.value }))
                  }
                  placeholder="П-123456"
                />
              )}
            </Field>
          </div>

          <div className={ui.buttonRow}>
            <Button type="submit" disabled={busy}>
              {busy ? 'Сохранение…' : editingKind ? 'Сохранить' : 'Добавить'}
            </Button>
            <Button variant="secondary" onClick={closeForm} disabled={busy}>
              Отмена
            </Button>
          </div>
        </form>
      )}

      <ConfirmDialog
        open={pendingRemoval !== null}
        title="Удалить участника?"
        text={
          pendingRemoval
            ? `${PARTICIPANT_KIND_LABELS[pendingRemoval.kind] ?? pendingRemoval.kind}: ${
                pendingRemoval.fullName
              } исчезнет из документа. Вернуть запись можно только добавлением заново.`
            : ''
        }
        confirmLabel="Удалить"
        variant="danger"
        busy={busy}
        onConfirm={() => void handleRemove()}
        onCancel={() => setPendingRemoval(null)}
      />
    </div>
  );
};

export default ParticipantsTab;
