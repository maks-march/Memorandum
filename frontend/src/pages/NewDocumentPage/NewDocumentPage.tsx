// frontend/src/pages/NewDocumentPage/NewDocumentPage.tsx
import React, { useEffect, useId, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import {
  createDocument,
  getDocumentKinds,
  getSchemaFields,
  getSchemaVersions,
  DEFAULT_DOCUMENT_KIND,
  documentKindLabel,
  schemaKindOf,
  type DocumentKindItem,
  type SchemaVersionItem,
} from '@/api';
import { useProjectTitle } from '@/pages/DocumentsPage/documentHelpers';
import styles from './NewDocumentPage.module.css';

type LocationState = {
  projectName?: string;
  /** Вид документа, выбранный на предыдущем экране. */
  kind?: string;
} | null;

/**
 * Страница создания документа (макет Figma «Документы - Создание записки»):
 * - Хлебные крошки: «Проекты / <Проект>»
 * - Поля: Название документа*, Вид документа, Версия XML-схемы
 * - Кнопки: «Отмена» и «Создать документ»
 *
 * Вид документа переключает список версий: коды версий нумеруются независимо
 * у каждого вида, поэтому «01.07» у записки и у заключения — разные комплекты.
 * В запрос создания вид уходит всегда.
 */
export const NewDocumentPage: React.FC = () => {
  const { projectId: projectIdParam } = useParams<{ projectId: string }>();
  const navigate = useNavigate();
  const location = useLocation();

  const numericProjectId = Number(projectIdParam);
  const locationState = location.state as LocationState;
  const projectTitle = useProjectTitle(
    !Number.isNaN(numericProjectId) ? numericProjectId : undefined,
    locationState?.projectName
  );

  // Вид документа можно передать ссылкой: /documents/new?kind=conclusion.
  const [searchParams] = useSearchParams();
  const requestedKind = searchParams.get('kind') ?? locationState?.kind ?? null;

  const [schemas, setSchemas] = useState<SchemaVersionItem[]>([]);
  /** Виды документа из GET /document-kinds: код и название, которое задал админ. */
  const [kindItems, setKindItems] = useState<DocumentKindItem[]>([]);
  const [kind, setKind] = useState<string>(requestedKind ?? DEFAULT_DOCUMENT_KIND);
  // Заголовок заполняется по виду документа и остаётся правимым.
  const [title, setTitle] = useState(documentKindLabel(requestedKind ?? DEFAULT_DOCUMENT_KIND));
  const [titleTouched, setTitleTouched] = useState(false);
  const [schemasLoading, setSchemasLoading] = useState(true);
  const [schemaCode, setSchemaCode] = useState('');
  const [submitting, setSubmitting] = useState(false);
  /** Число полей в каталоге версии: null — ещё не знаем, -1 — комплект не прочитан. */
  const [schemasReady, setSchemasReady] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  const titleInputId = useId();
  const errorId = useId();
  const titleInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    document.title = `Создание: ${documentKindLabel(kind).toLowerCase()} | Memorandum`;
  }, [kind]);

  // Перечень видов — отдельная ручка: сервер отдаёт код и название вида для тех
  // видов, у которых есть активная версия схемы. Загружается параллельно со схемами.
  useEffect(() => {
    let isMounted = true;

    getDocumentKinds().then((res) => {
      if (isMounted && res.ok) setKindItems(res.data);
    });

    return () => {
      isMounted = false;
    };
  }, []);

  // Схемы загружаются один раз, все виды сразу: по ним строится список версий.
  useEffect(() => {
    let isMounted = true;
    getSchemaVersions().then((res) => {
      if (!isMounted) return;
      setSchemasLoading(false);

      if (res.ok) setSchemas(res.data);
      else setError(res.error);
    });

    return () => {
      isMounted = false;
    };
  }, []);

  // Виды, под которые в сервисе есть действующие схемы. Основной источник —
  // GET /document-kinds; если ручка не ответила, список выводится из схем,
  // чтобы форма оставалась рабочей.
  const kinds = useMemo(() => {
    if (kindItems.length > 0) return kindItems.map((item) => item.code);

    return Array.from(new Set(schemas.map((schema) => schemaKindOf(schema))));
  }, [kindItems, schemas]);

  // Схемы выбранного вида: коды версий у видов совпадают, поэтому фильтр обязателен.
  const kindSchemas = useMemo(
    () => schemas.filter((schema) => schemaKindOf(schema) === kind),
    [schemas, kind]
  );

  // Схема под видом: версия по умолчанию вида, иначе первая активная. Уже выбранную
  // версию не сбрасываем — иначе смена вида обнуляла бы выбор пользователя.
  useEffect(() => {
    const own = schemas.filter((schema) => schemaKindOf(schema) === kind);

    if (own.length === 0) {
      setSchemaCode('');
      return;
    }

    setSchemaCode((prev) => {
      if (prev && own.some((schema) => schema.code === prev)) return prev;

      const next = own.find((schema) => schema.isDefault) ?? own[0];
      return next.code;
    });
  }, [schemas, kind]);

  useEffect(() => {
    if (!titleTouched) setTitle(documentKindLabel(kind));
  }, [kind, titleTouched]);

  // Если запрошенного ссылкой вида в сервисе нет — берём первый доступный.
  useEffect(() => {
    if (kinds.length === 0 || kinds.includes(kind)) return;
    setKind(kinds.includes(requestedKind ?? '') ? (requestedKind as string) : kinds[0]);
  }, [kinds, kind, requestedKind]);

  const projectDocsUrl =
    !Number.isNaN(numericProjectId) && numericProjectId > 0
      ? `/projects/${numericProjectId}/documents`
      : '/documents';

  // Комплект выбранной версии проверяем заранее: пустой каталог полей означает,
  // что форма редактора не построится, — лучше сказать это до создания документа.
  useEffect(() => {
    if (!schemaCode) {
      setSchemasReady(null);
      return;
    }

    let isMounted = true;
    setSchemasReady(null);

    getSchemaFields(schemaCode, kind).then((res) => {
      if (isMounted) setSchemasReady(res.ok ? res.data.length : -1);
    });

    return () => {
      isMounted = false;
    };
  }, [schemaCode, kind]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (Number.isNaN(numericProjectId)) {
      setError('Некорректный идентификатор проекта');
      return;
    }

    if (!title.trim()) {
      setError('Введите название документа');
      titleInputRef.current?.focus();
      return;
    }

    if (!schemaCode) {
      setError('Выберите версию XML-схемы');
      return;
    }

    setSubmitting(true);
    const result = await createDocument(numericProjectId, {
      title: title.trim(),
      schemaCode,
      // Вид обязателен для сервера, когда один код версии есть у нескольких видов.
      kind,
    });
    setSubmitting(false);

    if (result.ok) {
      navigate(projectDocsUrl, { state: { projectName: projectTitle } });
    } else {
      setError(result.error || 'Не удалось создать документ');
    }
  };

  return (
    <div className={styles.container}>
      <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
        <Link to="/projects" className={styles.breadcrumbLink}>
          Проекты
        </Link>
        <span aria-hidden="true">/</span>
        <Link
          to={projectDocsUrl}
          state={{ projectName: projectTitle }}
          className={styles.breadcrumbLink}
        >
          {projectTitle}
        </Link>
      </nav>

      <h1 className={styles.title}>Создание: {documentKindLabel(kind).toLowerCase()}</h1>

      <div className={styles.card}>
        <form onSubmit={handleSubmit} className={styles.form} noValidate>
          {error && (
            <div id={errorId} role="alert" className={styles.errorMessage}>
              {error}
            </div>
          )}

          <div className={styles.field}>
            <label className={styles.label} htmlFor={titleInputId}>
              Название документа<span aria-hidden="true">*</span>
            </label>
            <input
              ref={titleInputRef}
              id={titleInputId}
              name="title"
              type="text"
              required
              aria-invalid={Boolean(error && !title.trim())}
              aria-describedby={error ? errorId : undefined}
              className={styles.input}
              placeholder={documentKindLabel(kind)}
              value={title}
              onChange={(e) => {
                setTitle(e.target.value);
                setTitleTouched(true);
                if (error) setError(null);
              }}
            />
          </div>

          {/* Вид документа: от него зависит, какие версии схемы доступны */}
          <fieldset className={styles.fieldset}>
            <legend className={styles.legend}>Вид документа</legend>

            {schemasLoading ? (
              <div className={styles.schemaLoading}>Загрузка видов документа...</div>
            ) : kinds.length === 0 ? (
              <div className={styles.schemaLoading}>
                Нет ни одной действующей версии схемы: администратор сервиса загружает комплект.
              </div>
            ) : (
              <>
                <div className={styles.radioList}>
                  {kinds.map((code) => (
                    <label
                      key={code}
                      htmlFor={`kind-${code}`}
                      className={kind === code ? styles.radioCardActive : styles.radioCard}
                    >
                      <input
                        id={`kind-${code}`}
                        type="radio"
                        name="documentKind"
                        value={code}
                        checked={kind === code}
                        onChange={() => setKind(code)}
                        className={styles.radioInput}
                      />
                      <span className={styles.radioText}>
                        {kindItems.find((item) => item.code === code)?.title ?? documentKindLabel(code)}
                      </span>
                    </label>
                  ))}
                </div>

                {kinds.length === 1 && (
                  <p className={styles.kindHint}>
                    Других видов документа в сервисе пока нет: администратор сервиса загружает их
                    на странице «XML-схемы» — вид указывается при загрузке схемы.
                  </p>
                )}
              </>
            )}
          </fieldset>

          <fieldset className={styles.fieldset}>
            <legend className={styles.legend}>Версия XML-схемы · {documentKindLabel(kind)}</legend>

            {schemasLoading ? (
              <div className={styles.schemaLoading}>Загрузка доступных версий схем...</div>
            ) : kindSchemas.length === 0 ? (
              <div className={styles.schemaLoading}>
                Для этого вида документа нет действующих версий схемы
              </div>
            ) : (
              <div className={styles.radioList}>
                {kindSchemas.map((schema) => {
                  const isSelected = schemaCode === schema.code;
                  // Ключ и id — с видом: «01.07» бывает у разных видов документа.
                  const radioId = `schema-option-${schemaKindOf(schema)}-${schema.code}`;
                  const labelText = schema.isDefault
                    ? `${schema.code} - актуальная`
                    : schema.code;

                  return (
                    <label
                      key={`${schemaKindOf(schema)}-${schema.code}`}
                      htmlFor={radioId}
                      className={isSelected ? styles.radioCardActive : styles.radioCard}
                    >
                      <input
                        id={radioId}
                        type="radio"
                        name="schemaCode"
                        value={schema.code}
                        checked={isSelected}
                        onChange={() => setSchemaCode(schema.code)}
                        className={styles.radioInput}
                      />
                      <span className={styles.radioText}>{labelText}</span>
                    </label>
                  );
                })}
              </div>
            )}
          </fieldset>

          {!schemasLoading && kindSchemas.length > 0 && (
            <p className={schemasReady !== null && schemasReady <= 0 ? styles.kindWarning : styles.kindHint}>
              {schemasReady === null
                ? 'Проверяем каталог полей комплекта...'
                : schemasReady > 0
                ? `В комплекте ${schemaCode}: полей ${schemasReady}.`
                : schemasReady === 0
                  ? 'Каталог полей этой версии пуст: редактор не построит форму. Администратор сервиса пересобирает комплект на странице «XML-схемы».'
                  : 'Каталог полей версии не прочитан, но документ создать можно: разделы появятся после того, как администратор сервиса пересоберёт комплект.'}
            </p>
          )}

          <div className={styles.actions}>
            <Link
              to={projectDocsUrl}
              state={{ projectName: projectTitle }}
              className={styles.cancelButton}
            >
              Отмена
            </Link>
            <button
              type="submit"
              className={styles.submitButton}
              disabled={submitting || kindSchemas.length === 0}
            >
              {submitting ? 'Создание...' : `Создать: ${documentKindLabel(kind).toLowerCase()}`}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

export default NewDocumentPage;
