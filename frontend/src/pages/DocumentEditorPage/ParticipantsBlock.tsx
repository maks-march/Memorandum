import React, { useEffect, useId, useMemo, useState } from 'react';
import {
  addDocumentParticipant,
  deleteDocumentParticipant,
  updateDocumentParticipant,
  type DocumentParticipant,
  type ParticipantKind,
  type ParticipantPartyType,
} from '@/api';
import styles from './DocumentEditorPage.module.css';

interface ParticipantsBlockProps {
  documentId: number;
  participants: DocumentParticipant[];
  schemaCode?: string;
  readOnly: boolean;
  onChange: (next: DocumentParticipant[]) => void;
  onError: (msg: string) => void;
}

const KIND_LABELS: Record<ParticipantKind, string> = {
  Customer: 'Застройщик / Технический заказчик',
  Designer: 'Генеральный проектировщик',
  Gip: 'Главный инженер проекта (ГИП)',
  Gap: 'Главный архитектор проекта (ГАП)',
  Nrs: 'Специалист НРС',
  Surveyor: 'Организация инженерных изысканий',
  Contractor: 'Подрядчик',
};

const PARTY_LABELS: Record<ParticipantPartyType, string> = {
  Organization: 'Юридическое лицо',
  Entrepreneur: 'Индивидуальный предприниматель',
  Individual: 'Физическое лицо',
  Foreign: 'Иностранное юридическое лицо',
};

const ALL_KINDS = Object.keys(KIND_LABELS) as ParticipantKind[];
const ALL_PARTIES = Object.keys(PARTY_LABELS) as ParticipantPartyType[];

interface ParticipantCardProps {
  participant: DocumentParticipant;
  readOnly: boolean;
  busy: boolean;
  onUpdate: (
    participant: DocumentParticipant,
    patch: Partial<Omit<DocumentParticipant, 'kind' | 'partyType'>>
  ) => Promise<boolean>;
  onDelete: (targetKind: ParticipantKind) => Promise<void>;
}

const ParticipantCard: React.FC<ParticipantCardProps> = React.memo(({
  participant: p,
  readOnly,
  busy,
  onUpdate,
  onDelete,
}) => {
  const baseId = useId();
  const [fullName, setFullName] = useState(p.fullName);
  const [position, setPosition] = useState(p.position ?? '');
  const [snils, setSnils] = useState(p.snils ?? '');
  const [nrsNopriz, setNrsNopriz] = useState(p.nrsNopriz ?? '');

  useEffect(() => {
    setFullName(p.fullName);
    setPosition(p.position ?? '');
    setSnils(p.snils ?? '');
    setNrsNopriz(p.nrsNopriz ?? '');
  }, [p.fullName, p.position, p.snils, p.nrsNopriz]);

  return (
    <div className={styles.subCard}>
      <div className={styles.subCardStaticHeader}>
        <span className={styles.subCardTitle}>
          {KIND_LABELS[p.kind] ?? p.kind} — {PARTY_LABELS[p.partyType] ?? p.partyType}
        </span>
        {!readOnly && (
          <button
            type="button"
            className={styles.trashButton}
            disabled={busy}
            aria-label={`Удалить участника ${p.fullName}`}
            onClick={() => void onDelete(p.kind)}
          >
            <svg
              width="15"
              height="15"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <polyline points="3 6 5 6 21 6" />
              <path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6" />
              <path d="M10 11v6" />
              <path d="M14 11v6" />
            </svg>
          </button>
        )}
      </div>

      <div className={styles.subCardBody}>
        <div className={styles.fieldRow}>
          <label htmlFor={`${baseId}-name`} className={styles.fieldLabel}>
            Наименование / ФИО *
          </label>
          <input
            id={`${baseId}-name`}
            type="text"
            className={styles.textInput}
            value={fullName}
            disabled={readOnly || busy}
            onChange={(e) => setFullName(e.target.value)}
            onBlur={() => {
              const next = fullName.trim();
              if (!next) {
                setFullName(p.fullName);
                return;
              }
              if (next !== p.fullName) {
                void onUpdate(p, { fullName: next }).then((ok) => {
                  if (!ok) setFullName(p.fullName);
                });
              }
            }}
          />
        </div>

        <div className={styles.fieldRow}>
          <label htmlFor={`${baseId}-pos`} className={styles.fieldLabel}>
            Должность
          </label>
          <input
            id={`${baseId}-pos`}
            type="text"
            className={styles.textInput}
            value={position}
            placeholder="Введите текст"
            disabled={readOnly || busy}
            onChange={(e) => setPosition(e.target.value)}
            onBlur={() => {
              const trimmed = position.trim();
              const prev = p.position ?? '';
              if (trimmed !== prev) {
                void onUpdate(p, { position: trimmed }).then((ok) => {
                  if (!ok) setPosition(prev);
                });
              }
            }}
          />
        </div>

        <div className={styles.fieldRow}>
          <label htmlFor={`${baseId}-snils`} className={styles.fieldLabel}>
            СНИЛС
          </label>
          <input
            id={`${baseId}-snils`}
            type="text"
            className={styles.textInput}
            value={snils}
            placeholder="123-456-789 01"
            disabled={readOnly || busy}
            onChange={(e) => setSnils(e.target.value)}
            onBlur={() => {
              const trimmed = snils.trim();
              const prev = p.snils ?? '';
              if (trimmed !== prev) {
                void onUpdate(p, { snils: trimmed }).then((ok) => {
                  if (!ok) setSnils(prev);
                });
              }
            }}
          />
        </div>

        <div className={styles.fieldRow}>
          <label htmlFor={`${baseId}-nrs`} className={styles.fieldLabel}>
            Реестровый номер НРС / НОПРИЗ
          </label>
          <input
            id={`${baseId}-nrs`}
            type="text"
            className={styles.textInput}
            value={nrsNopriz}
            placeholder="П-123456"
            disabled={readOnly || busy}
            onChange={(e) => setNrsNopriz(e.target.value)}
            onBlur={() => {
              const trimmed = nrsNopriz.trim();
              const prev = p.nrsNopriz ?? '';
              if (trimmed !== prev) {
                void onUpdate(p, { nrsNopriz: trimmed }).then((ok) => {
                  if (!ok) setNrsNopriz(prev);
                });
              }
            }}
          />
        </div>
      </div>
    </div>
  );
});

export const ParticipantsBlock: React.FC<ParticipantsBlockProps> = React.memo(({
  documentId,
  participants,
  schemaCode,
  readOnly,
  onChange,
  onError,
}) => {
  const newFormId = useId();
  // По XSD 01.07 тип tForeignOrganization упразднён; оставляем только для 01.06
  const availableParties = useMemo(
    () =>
      schemaCode?.trim() === '01.06'
        ? ALL_PARTIES
        : ALL_PARTIES.filter((pt) => pt !== 'Foreign'),
    [schemaCode]
  );

  const usedKinds = useMemo(
    () => new Set(participants.map((p) => p.kind)),
    [participants]
  );
  const availableKinds = useMemo(
    () => ALL_KINDS.filter((k) => !usedKinds.has(k)),
    [usedKinds]
  );

  const [adding, setAdding] = useState(false);
  const [busy, setBusy] = useState(false);

  const [kind, setKind] = useState<ParticipantKind>('Designer');
  const [partyType, setPartyType] = useState<ParticipantPartyType>('Organization');
  const [fullName, setFullName] = useState('');
  const [position, setPosition] = useState('');
  const [snils, setSnils] = useState('');
  const [nrsNopriz, setNrsNopriz] = useState('');

  useEffect(() => {
    if (!availableParties.includes(partyType)) {
      setPartyType('Organization');
    }
  }, [availableParties, partyType]);

  useEffect(() => {
    if (availableKinds.length > 0 && !availableKinds.includes(kind)) {
      setKind(availableKinds[0]);
    }
  }, [availableKinds, kind]);

  const handleAdd = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!fullName.trim()) {
      onError('Укажите ФИО или наименование участника');
      return;
    }
    setBusy(true);
    const res = await addDocumentParticipant(documentId, {
      kind,
      partyType,
      fullName: fullName.trim(),
      position: position.trim() || null,
      snils: snils.trim() || null,
      nrsNopriz: nrsNopriz.trim() || null,
      order: participants.length + 1,
    });
    setBusy(false);

    if (!res.ok) {
      onError(res.error);
      return;
    }

    onChange(res.data);
    setAdding(false);
    setFullName('');
    setPosition('');
    setSnils('');
    setNrsNopriz('');
  };

  const handleUpdate = async (
    participant: DocumentParticipant,
    patch: Partial<Omit<DocumentParticipant, 'kind' | 'partyType'>>
  ): Promise<boolean> => {
    setBusy(true);
    const res = await updateDocumentParticipant(documentId, participant.kind, patch);
    setBusy(false);
    if (!res.ok) {
      onError(res.error);
      return false;
    }
    onChange(res.data);
    return true;
  };

  const handleDelete = async (targetKind: ParticipantKind) => {
    setBusy(true);
    const res = await deleteDocumentParticipant(documentId, targetKind);
    setBusy(false);
    if (!res.ok) {
      onError(res.error);
      return;
    }
    onChange(res.data);
  };

  return (
    <div className={styles.participantsWrapper}>
      {participants.map((p) => (
        <ParticipantCard
          key={`${p.kind}-${p.order}`}
          participant={p}
          readOnly={readOnly}
          busy={busy}
          onUpdate={handleUpdate}
          onDelete={handleDelete}
        />
      ))}

      {adding && !readOnly && availableKinds.length > 0 && (
        <form onSubmit={handleAdd} className={styles.subCard}>
          <div className={styles.subCardStaticHeader}>
            <span className={styles.subCardTitle}>Новый участник</span>
          </div>
          <div className={styles.subCardBody}>
            <div className={styles.fieldRow}>
              <label htmlFor={`${newFormId}-kind`} className={styles.fieldLabel}>
                Роль *
              </label>
              <select
                id={`${newFormId}-kind`}
                className={styles.selectInput}
                value={kind}
                onChange={(e) => setKind(e.target.value as ParticipantKind)}
              >
                {ALL_KINDS.map((k) => (
                  <option key={k} value={k} disabled={usedKinds.has(k)}>
                    {KIND_LABELS[k]}
                    {usedKinds.has(k) ? ' (уже добавлен)' : ''}
                  </option>
                ))}
              </select>
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Выберите один из вариантов: *</span>
              <div className={styles.radioStack} role="radiogroup" aria-label="Тип участника">
                {availableParties.map((pt) => (
                  <label
                    key={pt}
                    className={`${styles.radioCard} ${partyType === pt ? styles.radioCardActive : ''}`}
                  >
                    <input
                      type="radio"
                      name="new-participant-party"
                      checked={partyType === pt}
                      onChange={() => setPartyType(pt)}
                    />
                    <span>{PARTY_LABELS[pt]}</span>
                  </label>
                ))}
              </div>
            </div>

            <div className={styles.fieldRow}>
              <label htmlFor={`${newFormId}-name`} className={styles.fieldLabel}>
                Наименование / ФИО *
              </label>
              <input
                id={`${newFormId}-name`}
                type="text"
                className={styles.textInput}
                placeholder="Введите текст"
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <label htmlFor={`${newFormId}-pos`} className={styles.fieldLabel}>
                Должность
              </label>
              <input
                id={`${newFormId}-pos`}
                type="text"
                className={styles.textInput}
                placeholder="Введите текст"
                value={position}
                onChange={(e) => setPosition(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <label htmlFor={`${newFormId}-snils`} className={styles.fieldLabel}>
                СНИЛС
              </label>
              <input
                id={`${newFormId}-snils`}
                type="text"
                className={styles.textInput}
                placeholder="123-456-789 01"
                value={snils}
                onChange={(e) => setSnils(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <label htmlFor={`${newFormId}-nrs`} className={styles.fieldLabel}>
                Номер НРС / НОПРИЗ
              </label>
              <input
                id={`${newFormId}-nrs`}
                type="text"
                className={styles.textInput}
                placeholder="П-123456"
                value={nrsNopriz}
                onChange={(e) => setNrsNopriz(e.target.value)}
              />
            </div>

            <div className={styles.footerActions}>
              <button
                type="button"
                className={styles.secondaryPillButton}
                onClick={() => setAdding(false)}
                disabled={busy}
              >
                Отмена
              </button>
              <button type="submit" className={styles.primaryPillButton} disabled={busy}>
                {busy ? 'Добавление...' : 'Сохранить участника'}
              </button>
            </div>
          </div>
        </form>
      )}

      {!readOnly && !adding && availableKinds.length > 0 && (
        <button
          type="button"
          className={styles.addSmallPill}
          onClick={() => setAdding(true)}
        >
          Добавить
        </button>
      )}
    </div>
  );
});
