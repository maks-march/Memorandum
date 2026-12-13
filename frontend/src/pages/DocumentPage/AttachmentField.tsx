// frontend/src/pages/DocumentPage/AttachmentField.tsx
//
// Поле-файл: у поля манифеста `format = "file"` значения в JSON нет — есть
// вложение документа. Бэкенд проверяет его правилом `attached_file_missing`,
// поэтому без загрузки документ не пройдёт проверку.
//
// Вложения не влияют на XML и не снимают отметку проверки: файл-справка
// не часть содержимого выгрузки. Поэтому загрузка здесь не делает документ
// черновиком заново — это поведение сервера, экран его не дублирует.

import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  ATTACHMENT_MAX_BYTES,
  ATTACHMENT_MAX_COUNT,
  deleteAttachment,
  downloadAttachment,
  getAttachments,
  uploadAttachment,
  type FieldFile,
} from '@/api';
import { Button } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatBytes, formatDate } from '@/lib/format';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './DocumentPage.module.css';

type AttachmentFieldProps = {
  documentId: number;
  section: string;
  fieldId: string;
  label: string;
  required: boolean;
  readOnly: boolean;
  error?: string;
};

export const AttachmentField: React.FC<AttachmentFieldProps> = ({
  documentId,
  section,
  fieldId,
  label,
  required,
  readOnly,
  error,
}) => {
  const [files, setFiles] = useState<FieldFile[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [dragging, setDragging] = useState(false);
  const inputRef = useRef<HTMLInputElement | null>(null);

  const load = useCallback(async () => {
    const result = await getAttachments(documentId, { section, fieldId });

    if (result.ok) setFiles(result.data);
    else setFailure(toFailure(result));

    setLoading(false);
  }, [documentId, section, fieldId]);

  useEffect(() => {
    void load();
  }, [load]);

  const upload = async (file: File) => {
    setFailure(null);

    // Пределы известны заранее: не гоняем 30 МБ по сети ради 413.
    if (file.size > ATTACHMENT_MAX_BYTES) {
      setFailure({ message: `Файл больше ${formatBytes(ATTACHMENT_MAX_BYTES)}`, action: 'none' });
      return;
    }

    setBusy(true);
    const result = await uploadAttachment(documentId, { file, section, fieldId });
    setBusy(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    // Повторная загрузка того же файла возвращает прежнее вложение.
    setFiles((prev) =>
      prev.some((item) => item.id === result.data.id) ? prev : [...prev, result.data]
    );
  };

  const remove = async (file: FieldFile) => {
    setBusy(true);
    setFailure(null);

    const result = await deleteAttachment(documentId, file.id);
    setBusy(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setFiles((prev) => prev.filter((item) => item.id !== file.id));
  };

  const download = async (file: FieldFile) => {
    const result = await downloadAttachment(documentId, file.id);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    const url = URL.createObjectURL(result.data);
    const link = document.createElement('a');
    link.href = url;
    link.download = file.fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
  };

  const limitReached = files.length >= ATTACHMENT_MAX_COUNT;

  return (
    <div className={styles.attachmentField}>
      <div className={styles.attachmentHead}>
        <span className={styles.tableFieldLabel}>
          {label}
          {required && <span className={ui.required}>*</span>}
        </span>
        <span className={ui.fieldHint}>
          {files.length} из {ATTACHMENT_MAX_COUNT} файлов
        </span>
      </div>

      {loading ? (
        <span className={ui.fieldHint}>Загружаем список файлов…</span>
      ) : files.length > 0 ? (
        <ul className={styles.attachmentList}>
          {files.map((file) => (
            <li key={file.id} className={styles.attachmentItem}>
              <span className={styles.attachmentName} title={file.fileName}>
                {file.fileName}
              </span>
              <span className={ui.fieldHint}>
                {formatBytes(file.sizeBytes)} · {formatDate(file.uploadedAt)}
                {file.uploadedBy ? ` · ${file.uploadedBy}` : ''}
              </span>
              <span className={styles.attachmentActions}>
                <Button variant="ghost" onClick={() => void download(file)}>
                  Скачать
                </Button>
                {!readOnly && (
                  <Button variant="danger" onClick={() => void remove(file)} disabled={busy}>
                    Удалить
                  </Button>
                )}
              </span>
            </li>
          ))}
        </ul>
      ) : (
        <span className={ui.fieldHint}>Файлы не загружены</span>
      )}

      {!readOnly && (
        <div
          className={dragging ? styles.attachmentDropActive : styles.attachmentDrop}
          onDragEnter={(event) => {
            event.preventDefault();
            setDragging(true);
          }}
          onDragOver={(event) => event.preventDefault()}
          onDragLeave={() => setDragging(false)}
          onDrop={(event) => {
            event.preventDefault();
            setDragging(false);
            const dropped = event.dataTransfer.files?.[0];
            if (dropped) void upload(dropped);
          }}
        >
          <input
            ref={inputRef}
            type="file"
            className={ui.visuallyHidden}
            onChange={(event) => {
              const picked = event.target.files?.[0];
              if (picked) void upload(picked);
              event.target.value = '';
            }}
          />
          <Button
            variant="secondary"
            onClick={() => inputRef.current?.click()}
            disabled={busy || limitReached}
            title={limitReached ? `Не больше ${ATTACHMENT_MAX_COUNT} файлов на документ` : undefined}
          >
            {busy ? 'Загружаем…' : 'Загрузить файлы'}
          </Button>
          <span className={ui.fieldHint}>
            {limitReached
              ? `Достигнут предел: ${ATTACHMENT_MAX_COUNT} файлов на документ`
              : `Перетащите файл или выберите: до ${formatBytes(ATTACHMENT_MAX_BYTES)}`}
          </span>
        </div>
      )}

      {failure && <span className={ui.fieldError}>{failure.message}</span>}
      {error && !failure && <span className={ui.fieldError}>{error}</span>}
    </div>
  );
};

export default AttachmentField;
