// frontend/src/pages/AdminSchemasPage/AdminSchemasPage.tsx
//
// «Добавление XML-схемы» — макет 15. Один экран: вид документа, номер версии
// и файл XSD.
//
// Источник схемы — сам XSD: архив не нужен. Каталог полей (путь в XML, тип,
// обязательность, maxLength) собирается из структуры схемы здесь, в браузере,
// чтобы администратор увидел шаблон до сохранения, и ещё раз на сервере при
// загрузке — уже как данные версии. Подписи и разделы формы правятся после:
// это предварительный шаблон, а не ручной маппинг 2000 полей.

import React, { useMemo, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  DEFAULT_DOCUMENT_KIND,
  DOCUMENT_KIND_LABELS,
  uploadSchemaVersion,
  type DocumentKindCode,
  type SchemaUploadInput,
} from '@/api';
import { Button, ErrorAlert, Field, InfoAlert, SuccessAlert } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { downloadSchemaFile, type SchemaVersionDetails } from '@/api';
import { formatBytes } from '@/lib/format';
import { toFailure, type Failure } from '@/lib/errors';
import {
  generateManifest,
  readSchemaRoots,
  validateManifest,
  type GeneratedManifest,
  type SchemaRoot,
} from '@/lib/xsd/manifest';
import styles from './AdminSchemasPage.module.css';

type UploadForm = {
  /** Код вида документа: либо из списка сервера, либо свой ярлык. */
  kind: string;
  /** Свой вид: код латиницей, подпись по-русски. */
  kindCode: string;
  kindTitle: string;
  code: string;
  title: string;
  publishedAt: string;
  effectiveFrom: string;
  registryCode: string;
  isPublic: boolean;
  isDefault: boolean;
};

const EMPTY_FORM: UploadForm = {
  kind: DEFAULT_DOCUMENT_KIND,
  kindCode: '',
  kindTitle: '',
  code: '',
  title: '',
  publishedAt: '',
  effectiveFrom: '',
  registryCode: '',
  isPublic: true,
  isDefault: false,
};

/** Виды документов, которые сервер знает по коду. */
const KIND_OPTIONS = Object.entries(DOCUMENT_KIND_LABELS) as [DocumentKindCode, string][];

/** Код вида: латиница, цифры и дефис — таким он приходит в запросах. */
const KIND_CODE_PATTERN = /^[a-z][a-z0-9-]{2,29}$/;

/** Свой вид документа: код латиницей, подпись по-русски. */
const CUSTOM_KIND = '__custom';

type ParsedFile = {
  file: File;
  /** Текст схемы: из него собирается шаблон и уходит файл на сервер. */
  xsd: string;
  manifest: GeneratedManifest | null;
  error: string | null;
};

export const AdminSchemasPage: React.FC = () => {
  const navigate = useNavigate();

  const [form, setForm] = useState<UploadForm>(EMPTY_FORM);
  const [file, setFile] = useState<ParsedFile | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [saved, setSaved] = useState<SchemaVersionDetails | null>(null);
  const [uploading, setUploading] = useState(false);
  const [dragOver, setDragOver] = useState(false);
  /** Корневой элемент схемы: от него сервер строит каталог полей. */
  const [rootElement, setRootElement] = useState('');
  /** Корни прочитанной схемы: администратор выбирает, если их несколько. */
  const [roots, setRoots] = useState<SchemaRoot[]>([]);

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const dragDepth = useRef(0);
  /** Текущий вид: свой код или известный серверу. */
  const isCustomKind = form.kind === CUSTOM_KIND;
  const kindCode = isCustomKind ? form.kindCode.trim() : form.kind;
  const kindTitle = isCustomKind
    ? form.kindTitle.trim()
    : (DOCUMENT_KIND_LABELS[form.kind] ?? form.kind);

  const setField = <K extends keyof UploadForm>(key: K, value: UploadForm[K]) =>
    setForm((prev) => ({ ...prev, [key]: value }));

  /** Каталог по прочитанной схеме: пересобирается при смене корневого элемента. */
  const applySchema = (source: File, xsd: string, root?: string) => {
    try {
      const manifest = generateManifest(xsd, {
        rootElement: root || undefined,
        schemaCode: form.code.trim(),
      });

      setFile({ file: source, xsd, manifest, error: null });
    } catch (error) {
      setFile({
        file: source,
        xsd,
        manifest: null,
        error: error instanceof Error ? error.message : 'Схема не разбирается.',
      });
    }
  };

  /** Разбор выбранного файла: каталог полей собирается из XSD. */
  const readFile = async (next: File) => {
    if (!next.name.toLowerCase().endsWith('.xsd')) {
      setFile({
        file: next,
        xsd: '',
        manifest: null,
        error: 'Нужен файл XSD: из него собирается шаблон документа.',
      });
      return;
    }

    const xsd = await next.text();
    const found = readSchemaRoots(xsd);
    // Корень по умолчанию — первый глобальный элемент: так же действует сервер,
    // когда rootSection не передан.
    const first = found[0]?.name ?? '';

    setRoots(found);
    setRootElement(first);
    applySchema(next, xsd, first);
  };

  const pickFile = (next: File | null) => {
    setFormError(null);
    setFailure(null);

    if (!next) {
      setFile(null);
      setRoots([]);
      setRootElement('');
      return;
    }

    // Версию удобно не набирать руками: 01.07 из имени схемы.
    if (!form.code.trim()) {
      const match = next.name.match(/(\d{1,2}[.-]\d{1,2})/);

      if (match?.[1]) setField('code', match[1].replace('-', '.'));
    }

    void readFile(next);
  };

  /** Смена корневого элемента: каталог пересобирается по уже прочитанной схеме. */
  const changeRoot = (element: string) => {
    setRootElement(element);

    if (file?.xsd) applySchema(file.file, file.xsd, element);
  };

  const onDrop = (event: React.DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    dragDepth.current = 0;
    setDragOver(false);

    const dropped = event.dataTransfer.files?.[0] ?? null;
    if (dropped) pickFile(dropped);
  };

  const manifest = file?.manifest ?? null;
  const manifestProblems = useMemo(
    () => (manifest ? validateManifest(manifest) : []),
    [manifest]
  );

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setFormError(null);
    setFailure(null);

    if (isCustomKind && !KIND_CODE_PATTERN.test(form.kindCode.trim())) {
      return setFormError(
        'Код вида документа: латиница, цифры и дефис, от 3 до 30 символов — например conclusion или expert-opinion.'
      );
    }

    if (isCustomKind && !form.kindTitle.trim()) {
      return setFormError('Укажите название вида документа: оно видно в списке и при создании документа.');
    }

    if (!form.code.trim()) return setFormError('Укажите номер версии, например 1.08');
    if (!form.title.trim()) return setFormError('Укажите название редакции: оно видно в списке');
    if (!form.effectiveFrom) return setFormError('Укажите дату начала действия');
    if (!file) return setFormError('Выберите файл схемы в формате XSD');
    if (file.error) return setFormError(file.error);
    if (manifestProblems.length > 0) return setFormError(manifestProblems[0]);

    const input: SchemaUploadInput = {
      file: file.file,
      code: form.code.trim(),
      title: form.title.trim(),
      effectiveFrom: form.effectiveFrom,
      publishedAt: form.publishedAt || undefined,
      registryCode: form.registryCode || undefined,
      isPublic: form.isPublic,
      isDefault: form.isDefault,
      kind: kindCode,
      kindTitle: isCustomKind ? kindTitle : undefined,
      // Сервер трактует rootSection как имя корневого элемента схемы: от него
      // строится каталог полей. Пусто — весь каталог верхнего уровня.
      rootSection: rootElement || undefined,
    };

    setUploading(true);
    const result = await uploadSchemaVersion(input);
    setUploading(false);

    if (!result.ok) {
      setFailure(toFailure(result));
      return;
    }

    setSaved(result.data);
  };

  if (saved) {
    const entry = saved.files?.find((item) => item.path === saved.entryPoint) ?? saved.files?.[0];

    return (
      <div className={styles.container}>
        <SuccessAlert
          message={`Версия ${saved.code} (${saved.kindTitle || kindTitle}) сохранена`}
          hint={
            saved.compileMessage
              ? `Схема загружена, но комплект не собрался: ${saved.compileMessage}`
              : 'Схема скомпилирована: вид появится в списке при создании документа. Документы создаются по этой версии и проверяются по её каталогу полей.'
          }
        />

        <div className={styles.catalogBlock}>
          <div className={styles.catalogHeader}>
            <span className={styles.catalogTitle}>
              Что сохранилось: {saved.fieldCount ?? 0} полей каталога
            </span>
            {entry && (
              <button
                type="button"
                className={styles.savedDownload}
                onClick={() => void downloadSchemaFile(saved.code, entry.path, saved.kind)}
              >
                Скачать {entry.path.split('/').pop()}
              </button>
            )}
          </div>

          <ul className={styles.catalogList}>
            <li className={styles.catalogItem}>
              <span className={styles.catalogLabel}>Корневой XSD</span>
              <code className={styles.catalogPath}>{saved.entryPoint ?? entry?.path ?? '—'}</code>
            </li>
            <li className={styles.catalogItem}>
              <span className={styles.catalogLabel}>Пространство имён</span>
              <code className={styles.catalogPath}>{saved.targetNamespace ?? '—'}</code>
            </li>
            <li className={styles.catalogItem}>
              <span className={styles.catalogLabel}>Хеш файла</span>
              <code className={styles.catalogPath}>{saved.sha256 ?? '—'}</code>
            </li>
            <li className={styles.catalogItem}>
              <span className={styles.catalogLabel}>Файлов в комплекте</span>
              <code className={styles.catalogPath}>{saved.files?.length ?? 0}</code>
            </li>
          </ul>
        </div>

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
              setRoots([]);
              setRootElement('');
            }}
          >
            Добавить ещё
          </Button>
        </div>
      </div>
    );
  }

  const fields = file?.manifest?.fields ?? [];
  const preview = fields.slice(0, 8);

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
              ? 'Загружать схемы может администратор сервиса.'
              : failure.action === 'conflict'
                ? 'Версия с таким номером уже есть у этого вида: измените номер или выберите другой вид документа.'
                : failure.status === 422
                  ? 'Сервер не собрал схему: проверьте, что файл — XSD нужной редакции и компилируется целиком.'
                  : undefined
          }
        />
      )}

      <form className={styles.card} onSubmit={(event) => void submit(event)}>
        <div className={styles.grid2}>
          <Field
            label="Вид документа"
            required
            hint="Версия схемы принадлежит одному виду; код вида — латиницей"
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
                <option value={CUSTOM_KIND}>Другой вид документа…</option>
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

        {isCustomKind && (
          <div className={styles.grid2}>
            <Field
              label="Код вида"
              required
              hint="Латиница, цифры и дефис: conclusion, expert-opinion"
            >
              {(id) => (
                <input
                  id={id}
                  className={styles.input}
                  placeholder="expert-opinion"
                  value={form.kindCode}
                  onChange={(event) => setField('kindCode', event.target.value.toLowerCase())}
                />
              )}
            </Field>

            <Field label="Название вида" required hint="Как вид называется в интерфейсе">
              {(id) => (
                <input
                  id={id}
                  className={styles.input}
                  placeholder="Заключение экспертизы"
                  value={form.kindTitle}
                  onChange={(event) => setField('kindTitle', event.target.value)}
                />
              )}
            </Field>
          </div>
        )}

        <Field label="Название редакции" required hint="Подпись в списке версий и в форме создания">
          {(id) => (
            <input
              id={id}
              className={styles.input}
              placeholder={`${kindTitle}, редакция ${form.code || '1.08'}`}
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

          <Field label="Код в реестре Минстроя" hint="Необязательно: например П9.5">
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
              ? `${file.file.name} · ${formatBytes(file.file.size)}`
              : 'Выберите XSD-файл на компьютере или перетащите в это окно — шаблон соберём из него'}
          </p>
          <span className={styles.dropzoneButton}>
            {file ? 'Выбрать другой файл' : 'Выбрать файл'}
          </span>
          <input
            ref={fileInputRef}
            type="file"
            accept=".xsd,application/xml,text/xml"
            className={ui.visuallyHidden}
            onChange={(event) => pickFile(event.target.files?.[0] ?? null)}
          />
        </div>

        {file?.error && <ErrorAlert message={file.error} />}

        {/* Каталог полей собирается из XSD: администратор видит, что попадёт в форму. */}
        {file?.xsd && (
          <div className={styles.catalogBlock}>
            <div className={styles.catalogHeader}>
              <span className={styles.catalogTitle}>
                Каталог полей: {fields.length}
                {rootElement ? ` · корневой элемент «${rootElement}»` : ''}
              </span>

              {roots.length > 1 && (
                <label className={styles.catalogSection}>
                  <span>Корневой элемент</span>
                  <select
                    className={styles.catalogSelect}
                    value={rootElement}
                    onChange={(event) => changeRoot(event.target.value)}
                  >
                    {roots.map((root) => (
                      <option key={root.name} value={root.name}>
                        {root.name === root.label ? root.name : `${root.name} — ${root.label}`}
                        {root.paths > 0 ? ` · полей: ${root.paths}` : ''}
                      </option>
                    ))}
                  </select>
                </label>
              )}
            </div>

            {preview.length > 0 && (
              <ul className={styles.catalogList}>
                {preview.map((field) => (
                  <li key={field.fieldId} className={styles.catalogItem}>
                    <span className={styles.catalogLabel}>
                      {field.label}
                      {field.required && <span className={styles.catalogRequired}>*</span>}
                    </span>
                    <code className={styles.catalogPath}>{field.xmlPath}</code>
                  </li>
                ))}
                {fields.length > preview.length && (
                  <li className={styles.catalogMore}>и ещё {fields.length - preview.length} полей</li>
                )}
              </ul>
            )}

            {file.manifest && file.manifest.notes.length > 0 && (
              <ul className={styles.catalogNotes}>
                {file.manifest.notes.slice(0, 4).map((note) => (
                  <li key={note}>{note}</li>
                ))}
              </ul>
            )}

            <InfoAlert
              message="Откуда берётся каталог"
              hint="Поля выведены из структуры XSD: путь в XML, обязательность и тип. Из них сервер собирает шаблон документа и проверку. Раздел выбран выше; подписи полей берутся из xs:documentation, а уточнить их можно новой редакцией схемы."
            />
          </div>
        )}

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

        {/* Версия по умолчанию — одна на вид документа: её подставляет форма создания. */}
        <label className={styles.defaultRow}>
          <input
            type="checkbox"
            checked={form.isDefault}
            onChange={(event) => setField('isDefault', event.target.checked)}
          />
          <span>Сделать версией по умолчанию для этого вида документа</span>
        </label>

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
            {uploading ? 'Загружаем…' : 'Сохранить схему'}
          </Button>
        </div>
      </form>
    </div>
  );
};

export default AdminSchemasPage;
