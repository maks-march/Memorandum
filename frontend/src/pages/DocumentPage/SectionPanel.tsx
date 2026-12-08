// frontend/src/pages/DocumentPage/SectionPanel.tsx
//
// Панель раздела: единственный рабочий способ записать раздел —
// PUT /documents/{id}/sections/{section} с телом { dataJson }.
// Формы по полям нет: каталог полей схемы ещё не наполнен.

import React, { useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import { saveDocumentSection, type DocumentSection } from '@/api';
import { Button, ErrorAlert, Field } from '@/components/ui/Ui';
import { toFailure, type Failure } from '@/lib/errors';
import ui from '@/components/ui/ui.module.css';
import styles from './DocumentPage.module.css';

type SectionPanelProps = {
  documentId: number;
  section: DocumentSection;
  /** Документ в архиве: записывать разделы нельзя, только смотреть. */
  readOnly: boolean;
  onClose: () => void;
  onSaved: (section: DocumentSection) => void;
};

/** Приведение JSON к читаемому виду; неразобранный текст возвращается как есть. */
function prettyJson(value: string | null): string {
  if (!value) return '';
  try {
    return JSON.stringify(JSON.parse(value) as unknown, null, 2);
  } catch {
    return value;
  }
}

export const SectionPanel: React.FC<SectionPanelProps> = ({
  documentId,
  section,
  readOnly,
  onClose,
  onSaved,
}) => {
  const [draft, setDraft] = useState(() => prettyJson(section.dataJson));
  const [saving, setSaving] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);

  useEffect(() => {
    setDraft(prettyJson(section.dataJson));
    setFailure(null);
  }, [section]);

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [onClose]);

  // Клиентская проверка только для понятной ошибки: сервер всё равно разберёт JSON сам.
  const jsonError = useMemo(() => {
    const trimmed = draft.trim();
    if (!trimmed) return undefined;

    try {
      JSON.parse(trimmed);
      return undefined;
    } catch {
      return 'Содержимое не является корректным JSON — сервер его не примет.';
    }
  }, [draft]);

  const isDirty = draft !== prettyJson(section.dataJson);

  const handleSave = async () => {
    setFailure(null);

    if (jsonError) return;

    setSaving(true);
    const result = await saveDocumentSection(documentId, section.code, draft.trim() ? draft : null);
    setSaving(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    onSaved(result.data);
  };

  return (
    <div
      className={styles.panelOverlay}
      role="presentation"
      onMouseDown={(event) => event.target === event.currentTarget && onClose()}
    >
      <div className={styles.panel} role="dialog" aria-modal="true" aria-label={`Раздел ${section.title}`}>
        <div className={styles.panelHeader}>
          <div>
            <h2 className={styles.panelTitle}>{section.title}</h2>
            <p className={styles.panelSubtitle}>
              Код раздела: {section.code} · {section.filled ? 'заполнен' : 'не заполнен'}
            </p>
          </div>
          <button type="button" className={styles.panelClose} onClick={onClose} aria-label="Закрыть">
            ×
          </button>
        </div>

        <div className={styles.panelBody}>
          {failure && <ErrorAlert message={failure.message} />}

          <Field
            label="Содержимое раздела (JSON)"
            hint={
              readOnly
                ? 'Документ в архиве: разделы доступны только для чтения.'
                : 'Форма по полям появится вместе с каталогом полей схемы. Пока раздел правится как JSON.'
            }
            error={jsonError}
          >
            {(id) => (
              <textarea
                id={id}
                className={clsx(ui.textarea, styles.panelTextarea)}
                value={draft}
                onChange={(event) => setDraft(event.target.value)}
                readOnly={readOnly}
                spellCheck={false}
                placeholder='{ "objectName": "…" }'
              />
            )}
          </Field>

          {isDirty && !readOnly && (
            <p className={styles.countdown}>Есть несохранённые изменения</p>
          )}
        </div>

        <div className={styles.panelFooter}>
          <Button variant="secondary" onClick={onClose}>
            Закрыть
          </Button>
          {!readOnly && (
            <Button onClick={() => void handleSave()} disabled={saving || !isDirty || Boolean(jsonError)}>
              {saving ? 'Сохранение…' : 'Сохранить'}
            </Button>
          )}
        </div>
      </div>
    </div>
  );
};

export default SectionPanel;
