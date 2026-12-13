// frontend/src/pages/AdminSchemasPage/AdminSchemasPage.tsx
//
// «Добавление XML-схемы» — макет 15. Один экран: номер версии, даты
// публикации и начала действия, доступность и файлы XSD.
//
// Комплект загружается архивом: XSD, XSL и manifest.json вместе. По отдельности
// их нельзя — форма и проверка разъедутся с каталогом полей.
// Список версий живёт на /admin?tab=schemas: после сохранения возвращаемся туда.

import React, { useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  DEFAULT_DOCUMENT_KIND,
  DOCUMENT_KIND_LABELS,
  uploadSchemaVersion,
  type SchemaUploadInput,
} from '@/api';
import { Button, ErrorAlert, Field, InfoAlert, SuccessAlert } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatBytes } from '@/lib/format';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './AdminSchemasPage.module.css';

type UploadForm = {
  code: string;
  kind: string;
  title: string;
  publishedAt: string;
  effectiveFrom: string;
  registryCode: string;
  isPublic: boolean;
};

const EMPTY_FORM: UploadForm = {
  code: '',
  kind: DEFAULT_DOCUMENT_KIND,
  title: '',
  publishedAt: '',
  effectiveFrom: '',
  registryCode: '',
  isPublic: true,
};

/** Виды документов, для которых в сервисе бывают схемы. */
const KIND_OPTIONS = Object.entries(DOCUMENT_KIND_LABELS);

export const AdminSchemasPage: React.FC = () => {
  const navigate = useNavigate();

  const [form, setForm] = useState<UploadForm>(EMPTY_FORM);
  const [file, setFile] = useState<File | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const [uploading, setUploading] = useState(false);
  const [dragOver, setDragOver] = useState(false);

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const dragDepth = useRef(0);

  const setField = <K extends keyof UploadForm>(key: K, value: UploadForm[K]) =>
    setForm((prev) => ({ ...prev, [key]: value }));

  const pickFile = (next: File | null) => {
    setFile(next);
    setFormError(null);

    // Версию удобно не набирать руками: 01.07 из имени комплекта.
    if (next && !form.code.trim()) {
      const match = next.name.match(/(\d{1,2}[.-]\d{1,2})/);
      if (match?.[1]) setField('code', match[1].replace('-', '.'));
    }
  };

  const onDrop = (event: React.DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    dragDepth.current = 0;
    setDragOver(false);

    const dropped = event.dataTransfer.files?.[0] ?? null;
    if (dropped) pickFile(dropped);
  };

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setFormError(null);
    setFailure(null);

    if (!form.code.trim()) return setFormError('Укажите номер версии, например 1.07');
    if (!form.title.trim()) return setFormError('Укажите название редакции: оно видно в списке');
    if (!form.effectiveFrom) return setFormError('Укажите дату начала действия');
    if (!file) return setFormError('Выберите файл схемы');

    if (!file.name.toLowerCase().endsWith('.zip')) {
      return setFormError('Комплект загружается одним zip-архивом: XSD, XSL и manifest.json');
    }

    const input: SchemaUploadInput = {
      file,
      code: form.code,
      title: form.title,
      effectiveFrom: form.effectiveFrom,
      publishedAt: form.publishedAt || undefined,
      registryCode: form.registryCode || undefined,
      isPublic: form.isPublic,
      // Поле уходит на сервер, когда он начнёт принимать вид документа;
      // до этого комплект считается схемой пояснительной записки.
      kind: form.kind,
    };

    setUploading(true);
    const result = await uploadSchemaVersion(input);
    setUploading(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setSaved(result.data.code);
  };

  if (saved) {
    return (
      <div className={styles.container}>
        <SuccessAlert
          message={`Версия ${saved} (${DOCUMENT_KIND_LABELS[form.kind] ?? form.kind}) сохранена`}
          hint="XSD компилируется при первом сохранении: если схема не собралась, в списке будет отметка «не собрана»."
        />
        <div className={ui.buttonRow}>
          <Button variant="primary" onClick={() => navigate('/admin?tab=schemas')}>
            К списку версий
          </Button>
          <Button
            variant="secondary"
            onClick={() => {
              setSaved(null);
              setForm(EMPTY_FORM);
              setFile(null);
            }}
          >
            Добавить ещё
          </Button>
        </div>
      </div>
    );
  }

  return (
    <div className={styles.container}>
      <div className={styles.headerRow}>
        <h1 className={styles.title}>Добавление XML-схемы</h1>
        <Link className={styles.backLink} to="/admin?tab=schemas">
          К списку версий
        </Link>
      </div>

      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'forbidden'
              ? 'Загружать комплекты может администратор сервиса.'
              : failure.action === 'conflict'
                ? 'Версия с таким номером уже есть: измените её или загрузите схему под новым номером.'
                : undefined
          }
        />
      )}

      <form className={styles.card} onSubmit={(event) => void submit(event)}>
        <div className={styles.grid2}>
          <Field
            label="Вид документа"
            required
            hint="Схем много: версия принадлежит одному виду документа"
          >
            {(id) => (
              <select
                id={id}
                className={styles.input}
                value={form.kind}
                onChange={(event) => setField('kind', event.target.value)}
              >
                {KIND_OPTIONS.map(([code, label]) => (
                  <option key={code} value={code}>
                    {label}
                  </option>
                ))}
              </select>
            )}
          </Field>

          <Field label="Номер версии" required hint="Как в реестре Минстроя: 1.06, 1.07">
            {(id) => (
              <input
                id={id}
                className={styles.input}
                placeholder="1.08"
                value={form.code}
                onChange={(event) => setField('code', event.target.value)}
              />
            )}
          </Field>
        </div>

        <Field label="Название редакции" required hint="Подпись в списке версий и в форме создания">
          {(id) => (
            <input
              id={id}
              className={styles.input}
              placeholder="Пояснительная записка, редакция 1.08"
              value={form.title}
              onChange={(event) => setField('title', event.target.value)}
            />
          )}
        </Field>

        <div className={styles.grid2}>
          <Field label="Дата начала действия" required>
            {(id) => (
              <input
                id={id}
                type="date"
                className={styles.input}
                value={form.effectiveFrom}
                onChange={(event) => setField('effectiveFrom', event.target.value)}
              />
            )}
          </Field>

          <Field label="Код в реестре Минстроя" hint="Необязательно: П9.5 для ПЗ">
            {(id) => (
              <input
                id={id}
                className={styles.input}
                placeholder="П9.5"
                value={form.registryCode}
                onChange={(event) => setField('registryCode', event.target.value)}
              />
            )}
          </Field>
        </div>

        <div className={styles.availabilityRow}>
          <span className={styles.availabilityLabel}>Доступность:</span>
          <div className={styles.segmented} role="group" aria-label="Доступность версии">
            <button
              type="button"
              className={!form.isPublic ? styles.segmentActive : styles.segment}
              onClick={() => setField('isPublic', false)}
            >
              Приватно
            </button>
            <button
              type="button"
              className={form.isPublic ? styles.segmentActive : styles.segment}
              onClick={() => setField('isPublic', true)}
            >
              Для всех пользователей
            </button>
          </div>
        </div>

        <div
          className={dragOver ? styles.dropzoneActive : styles.dropzone}
          role="button"
          tabIndex={0}
          aria-label="Выберите файл схемы или перетащите его в это окно"
          onClick={() => fileInputRef.current?.click()}
          onKeyDown={(event) => {
            if (event.key === 'Enter' || event.key === ' ') {
              event.preventDefault();
              fileInputRef.current?.click();
            }
          }}
          onDragEnter={(event) => {
            event.preventDefault();
            dragDepth.current += 1;
            setDragOver(true);
          }}
          onDragOver={(event) => event.preventDefault()}
          onDragLeave={() => {
            dragDepth.current -= 1;
            if (dragDepth.current <= 0) setDragOver(false);
          }}
          onDrop={onDrop}
        >
          <p className={styles.dropzoneText}>
            {file
              ? `${file.name} · ${formatBytes(file.size)}`
              : 'Выберите XSD-файлы на компьютере или перетащите в это окно'}
          </p>
          <span className={styles.dropzoneButton}>
            {file ? 'Выбрать другой файл' : 'Выбрать файл'}
          </span>
          <input
            ref={fileInputRef}
            type="file"
            accept=".zip,application/zip"
            className={ui.visuallyHidden}
            onChange={(event) => pickFile(event.target.files?.[0] ?? null)}
          />
        </div>

        <InfoAlert
          message="Внутри архива"
          hint="XSD, XSL и manifest.json. Обход путей, ссылки наружу и внешние сущности отклоняются при разборе: DtdProcessing = Prohibit."
        />

        {formError && <ErrorAlert message={formError} />}

        <div className={styles.actions}>
          <Button
            variant="secondary"
            onClick={() => navigate('/admin?tab=schemas')}
            disabled={uploading}
          >
            Отмена
          </Button>
          <Button variant="primary" type="submit" disabled={uploading}>
            {uploading ? 'Загружаем…' : 'Сохранить'}
          </Button>
        </div>
      </form>
    </div>
  );
};

export default AdminSchemasPage;
