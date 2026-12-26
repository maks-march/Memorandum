import React, { useEffect, useState } from 'react';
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

export const ParticipantsBlock: React.FC<ParticipantsBlockProps> = React.memo(({
  documentId,
  participants,
  schemaCode,
  readOnly,
  onChange,
  onError,
}) => {
  // По XSD 01.07 тип tForeignOrganization упразднён; оставляем только для 01.06
  const availableParties =
    schemaCode?.trim() === '01.06'
      ? ALL_PARTIES
      : ALL_PARTIES.filter((pt) => pt !== 'Foreign');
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
        <div
          key={`${p.kind}-${p.order}-${p.fullName}-${p.position ?? ''}-${p.snils ?? ''}-${p.nrsNopriz ?? ''}`}
          className={styles.subCard}
        >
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
                onClick={() => void handleDelete(p.kind)}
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
              <span className={styles.fieldLabel}>Наименование / ФИО *</span>
              <input
                type="text"
                className={styles.textInput}
                defaultValue={p.fullName}
                disabled={readOnly || busy}
                onBlur={(e) => {
                  const el = e.currentTarget;
                  const next = el.value.trim();
                  if (!next) {
                    el.value = p.fullName;
                    return;
                  }
                  if (next !== p.fullName) {
                    void handleUpdate(p, { fullName: next }).then((ok) => {
                      if (!ok) el.value = p.fullName;
                    });
                  }
                }}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Должность</span>
              <input
                type="text"
                className={styles.textInput}
                defaultValue={p.position ?? ''}
                placeholder="Введите текст"
                disabled={readOnly || busy}
                onBlur={(e) => {
                  const el = e.currentTarget;
                  const next = el.value.trim() || null;
                  if (next !== p.position) {
                    void handleUpdate(p, { position: next }).then((ok) => {
                      if (!ok) el.value = p.position ?? '';
                    });
                  }
                }}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>СНИЛС</span>
              <input
                type="text"
                className={styles.textInput}
                defaultValue={p.snils ?? ''}
                placeholder="123-456-789 01"
                disabled={readOnly || busy}
                onBlur={(e) => {
                  const el = e.currentTarget;
                  const next = el.value.trim() || null;
                  if (next !== p.snils) {
                    void handleUpdate(p, { snils: next }).then((ok) => {
                      if (!ok) el.value = p.snils ?? '';
                    });
                  }
                }}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Реестровый номер НРС / НОПРИЗ</span>
              <input
                type="text"
                className={styles.textInput}
                defaultValue={p.nrsNopriz ?? ''}
                placeholder="П-123456"
                disabled={readOnly || busy}
                onBlur={(e) => {
                  const el = e.currentTarget;
                  const next = el.value.trim() || null;
                  if (next !== p.nrsNopriz) {
                    void handleUpdate(p, { nrsNopriz: next }).then((ok) => {
                      if (!ok) el.value = p.nrsNopriz ?? '';
                    });
                  }
                }}
              />
            </div>
          </div>
        </div>
      ))}

      {adding && !readOnly && (
        <form onSubmit={handleAdd} className={styles.subCard}>
          <div className={styles.subCardStaticHeader}>
            <span className={styles.subCardTitle}>Новый участник</span>
          </div>
          <div className={styles.subCardBody}>
            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Роль *</span>
              <select
                className={styles.selectInput}
                value={kind}
                onChange={(e) => setKind(e.target.value as ParticipantKind)}
              >
                {ALL_KINDS.map((k) => (
                  <option key={k} value={k}>
                    {KIND_LABELS[k]}
                  </option>
                ))}
              </select>
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Выберите один из вариантов: *</span>
              <div className={styles.radioStack}>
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
              <span className={styles.fieldLabel}>Наименование / ФИО *</span>
              <input
                type="text"
                className={styles.textInput}
                placeholder="Введите текст"
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Должность</span>
              <input
                type="text"
                className={styles.textInput}
                placeholder="Введите текст"
                value={position}
                onChange={(e) => setPosition(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>СНИЛС</span>
              <input
                type="text"
                className={styles.textInput}
                placeholder="123-456-789 01"
                value={snils}
                onChange={(e) => setSnils(e.target.value)}
              />
            </div>

            <div className={styles.fieldRow}>
              <span className={styles.fieldLabel}>Номер НРС / НОПРИЗ</span>
              <input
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

      {!readOnly && !adding && (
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
