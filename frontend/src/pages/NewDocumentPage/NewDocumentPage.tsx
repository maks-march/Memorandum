// frontend/src/pages/NewDocumentPage/NewDocumentPage.tsx
import React, { useEffect, useId, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  createDocument,
  getSchemaVersions,
  documentKindLabel,
  schemaKindOf,
  type SchemaVersionItem,
} from '@/api';
import { useProjectTitle } from '@/pages/DocumentsPage/documentHelpers';
import styles from './NewDocumentPage.module.css';

type LocationState = {
  projectName?: string;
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

  const [title, setTitle] = useState('Пояснительная записка');
  // Заголовок подставляется по виду: записка, заключение, задание.
  const [schemas, setSchemas] = useState<SchemaVersionItem[]>([]);
  // Вид документа по умолчанию — пояснительная записка: из неё и создаётся документ.
  const [kind, setKind] = useState<string>('explanatory-note');
  const [schemasLoading, setSchemasLoading] = useState(true);
  const [schemaCode, setSchemaCode] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const titleInputId = useId();
  const errorId = useId();
  const titleInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    document.title = `Создание: ${documentKindLabel(kind).toLowerCase()} | Memorandum`;
  }, [kind]);

  useEffect(() => {
    let isMounted = true;
    getSchemaVersions().then((res) => {
      if (!isMounted) return;
      setSchemasLoading(false);

      if (res.ok) {
        // Версия принадлежит виду документа: чужую схему в форму не подставляем.
        const own = res.data.filter((schema) => schemaKindOf(schema) === kind);
        setSchemas(res.data);
        // Код версии уникален внутри вида: у заключения своя «01.07».
        const defaultSchema = own.find((s) => s.isDefault) ?? own[0];
        if (defaultSchema) {
          setSchemaCode(defaultSchema.code);
        }
      } else {
        setError(res.error);
      }
    });

    return () => {
      isMounted = false;
    };
    // kind в зависимостях: смена вида документа пересобирает список версий.
  }, [kind]);

  // Версии, относящиеся к выбранному виду документа.
  const kindSchemas = schemas.filter((schema) => schemaKindOf(schema) === kind);
  const kinds = Array.from(new Set(schemas.map((schema) => schemaKindOf(schema))));

  const projectDocsUrl =
    !Number.isNaN(numericProjectId) && numericProjectId > 0
      ? `/projects/${numericProjectId}/documents`
      : '/documents';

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
      setError(result.error || 'Не удалось создать пояснительную записку');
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
              placeholder="Пояснительная записка"
              value={title}
              onChange={(e) => {
                setTitle(e.target.value);
                if (error) setError(null);
              }}
            />
          </div>

          {/* Вид документа: схем много, и версии нумеруются независимо */}
          <fieldset className={styles.fieldset}>
            <legend className={styles.legend}>Вид документа</legend>

            {kinds.length <= 1 ? (
              <div className={styles.schemaLoading}>
                {documentKindLabel(kinds[0] ?? kind)}
              </div>
            ) : (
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
                      onChange={() => {
                        setKind(code);
                        setSchemaCode('');
                      }}
                      className={styles.radioInput}
                    />
                    <span className={styles.radioText}>{documentKindLabel(code)}</span>
                  </label>
                ))}
              </div>
            )}
          </fieldset>

          <fieldset className={styles.fieldset}>
            <legend className={styles.legend}>Версия XML-схемы</legend>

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
              disabled={submitting}
            >
              {submitting ? 'Создание...' : 'Создать документ'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

export default NewDocumentPage;
