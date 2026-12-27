// frontend/src/pages/ImportDocumentPage/ImportDocumentPage.tsx
import React, { useEffect, useId, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  getSchemaVersions,
  importDocumentXml,
  type ImportWarningItem,
  type SchemaVersionItem,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import { useProjectTitle } from '@/pages/DocumentsPage/documentHelpers';
import styles from './ImportDocumentPage.module.css';

type LocationState = {
  projectName?: string;
} | null;

type ImportViewState =
  | { status: 'form' }
  | { status: 'uploading'; fileName: string }
  | {
      status: 'error';
      fileName: string;
      detectedSchema?: string;
      title: string;
      detail?: string;
    }
  | {
      status: 'success';
      fileName: string;
      documentTitle: string;
      documentId: number;
      detectedSchema: string;
      importedFields: number;
      warnings: ImportWarningItem[];
    };

function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} Б`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} КБ`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} МБ`;
}

function stripXmlExtension(fileName: string): string {
  return fileName.replace(/\.xml$/i, '').trim();
}

/**
 * Извлекает код версии XML-схемы из начала файла только для отображения в ошибке,
 * если сервер вернул 415/422 без поля detectedSchema в ProblemDetails.
 */
async function extractSchemaHintFromXml(file: File): Promise<string | undefined> {
  try {
    const head = await file.slice(0, 4096).text();
    const attrMatch = head.match(
      /(?:SchemaVersion|schemaVersion|ВерсияСхемы|SchemaCode)\s*=\s*["']([^"']{2,20})["']/i
    );
    if (attrMatch?.[1]) return attrMatch[1];

    const tagMatch = head.match(/<SchemaVersion>\s*([^<\s]{2,20})\s*<\/SchemaVersion>/i);
    if (tagMatch?.[1]) return tagMatch[1];
  } catch {
    // Ошибка чтения префикса файла не критична
  }
  return undefined;
}

/**
 * Страница «Импорт XML»:
 * 1. Форма импорта: название документа, выбор версии XML-схемы и зона выбора/перетаскивания файла
 * 2. Ошибка / несоответствие схеме: карточка с деталями и возвратом к форме
 * 3. Успех: карточка с итоговым названием, версией схемы, предупреждениями и переходом в редактор
 */
export const ImportDocumentPage: React.FC = () => {
  const { projectId: projectIdParam } = useParams<{ projectId: string }>();
  const navigate = useNavigate();
  const location = useLocation();
  const currentUser = useDashboardUser();
  const isViewer = Boolean(
    currentUser && currentUser.role !== 'OrgAdmin' && currentUser.role !== 'Editor'
  );

  const numericProjectId = Number(projectIdParam);
  const validProjectId = Number.isInteger(numericProjectId) && numericProjectId > 0;
  const locationState = location.state as LocationState;
  const projectTitle = useProjectTitle(
    validProjectId ? numericProjectId : undefined,
    locationState?.projectName
  );

  const [docTitle, setDocTitle] = useState('');
  const [titleEditedManually, setTitleEditedManually] = useState(false);
  const [schemas, setSchemas] = useState<SchemaVersionItem[]>([]);
  const [schemasLoading, setSchemasLoading] = useState(true);
  // По ТЗ п. 5.4 версия схемы определяется автоматически по содержимому XML (с возможностью явного выбора)
  const [selectedSchemaKey, setSelectedSchemaKey] = useState('auto');
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [formError, setFormError] = useState<string | null>(null);

  const [viewState, setViewState] = useState<ImportViewState>({ status: 'form' });
  const [isDragOver, setIsDragOver] = useState(false);

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const selectFileBtnRef = useRef<HTMLButtonElement | null>(null);
  const dragDepthRef = useRef(0);

  const titleInputId = useId();
  const formErrorId = useId();

  useEffect(() => {
    document.title = 'Импорт XML | Memorandum';
  }, []);

  useEffect(() => {
    if (isViewer) {
      const target =
        !Number.isNaN(numericProjectId) && numericProjectId > 0
          ? `/projects/${numericProjectId}/documents`
          : '/documents';
      navigate(target, { replace: true });
    }
  }, [isViewer, navigate, numericProjectId]);

  useEffect(() => {
    if (isViewer) return;
    let isMounted = true;
    getSchemaVersions().then((res) => {
      if (!isMounted) return;
      setSchemasLoading(false);

      if (res.ok) {
        setSchemas(res.data);
      } else {
        setFormError(res.error);
      }
    });

    return () => {
      isMounted = false;
    };
  }, [isViewer]);

  const projectDocsUrl = validProjectId
    ? `/projects/${numericProjectId}/documents`
    : '/documents';

  const handleSelectFile = (file: File) => {
    setFormError(null);
    if (!file.name.toLowerCase().endsWith('.xml')) {
      setFormError('Загрузите файл пояснительной записки в формате XML (.xml).');
      return;
    }
    if (file.size === 0 || file.size > 10 * 1024 * 1024) {
      setFormError('Размер XML-файла должен быть больше 0 и не превышать 10 МБ.');
      return;
    }

    setSelectedFile(file);
    if (!titleEditedManually || !docTitle.trim()) {
      setDocTitle(stripXmlExtension(file.name));
    }
    if (viewState.status !== 'form') {
      setViewState({ status: 'form' });
    }
  };

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (file) {
      handleSelectFile(file);
    }
  };

  const handleDragEnter = (e: React.DragEvent) => {
    e.preventDefault();
    if (viewState.status === 'uploading') return;
    dragDepthRef.current += 1;
    setIsDragOver(true);
  };

  const handleDragOver = (e: React.DragEvent) => {
    e.preventDefault();
  };

  const handleDragLeave = (e: React.DragEvent) => {
    e.preventDefault();
    dragDepthRef.current = Math.max(0, dragDepthRef.current - 1);
    if (dragDepthRef.current === 0) {
      setIsDragOver(false);
    }
  };

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    dragDepthRef.current = 0;
    setIsDragOver(false);
    if (viewState.status === 'uploading') return;

    const file = e.dataTransfer.files?.[0];
    if (file) {
      handleSelectFile(file);
    }
  };

  const handleSubmit = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setFormError(null);

    if (!validProjectId) {
      setFormError('Некорректный идентификатор проекта.');
      return;
    }

    if (!selectedFile) {
      setFormError('Выберите XML-файл для импорта.');
      selectFileBtnRef.current?.focus();
      return;
    }

    const isAutoDetect = !selectedSchemaKey || selectedSchemaKey === 'auto';
    const selectedSchema = isAutoDetect
      ? undefined
      : schemas.find((s) => `${s.kind ?? ''}::${s.code}` === selectedSchemaKey);
    if (!isAutoDetect && schemas.length > 0 && !selectedSchema) {
      setFormError('Выберите версию XML-схемы.');
      return;
    }

    const finalTitle = docTitle.trim() || stripXmlExtension(selectedFile.name);
    setViewState({ status: 'uploading', fileName: selectedFile.name });

    const res = await importDocumentXml(numericProjectId, selectedFile, {
      title: finalTitle || undefined,
      schemaCode: selectedSchema?.code,
      kind: selectedSchema?.kind,
    });

    if (res.ok) {
      setViewState({
        status: 'success',
        fileName: selectedFile.name,
        documentTitle: finalTitle || selectedFile.name,
        documentId: res.data.documentId,
        detectedSchema: res.data.detectedSchema || selectedSchema?.code || '',
        importedFields: res.data.importedFields,
        warnings: res.data.warnings,
      });
      return;
    }

    const schemaHint = res.detectedSchema || (await extractSchemaHintFromXml(selectedFile));
    const isUnsupportedVersion =
      res.status === 415 || res.code === 'IMPORT_UNKNOWN_VERSION';

    setViewState({
      status: 'error',
      fileName: selectedFile.name,
      detectedSchema: schemaHint,
      title: isUnsupportedVersion ? 'Версия схемы не подходит для этого файла' : res.error,
      detail: res.detail || (isUnsupportedVersion ? 'Проверьте выбранную версию XML-схемы или загрузите другой файл.' : undefined),
    });
  };

  const handleReset = () => {
    setFormError(null);
    setViewState({ status: 'form' });
  };

  const isUploading = viewState.status === 'uploading';

  if (isViewer) return null;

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

      <h1 className={styles.title}>Импорт XML</h1>

      <input
        ref={fileInputRef}
        type="file"
        accept=".xml,text/xml,application/xml"
        className={styles.visuallyHidden}
        aria-label="Выберите XML-файл"
        onChange={handleFileChange}
      />

      {(viewState.status === 'form' || viewState.status === 'uploading') && (
        <div className={styles.formCard}>
          <form className={styles.form} onSubmit={handleSubmit} noValidate>
            {formError && (
              <div id={formErrorId} role="alert" className={styles.formErrorMessage}>
                {formError}
              </div>
            )}

            <div className={styles.field}>
              <label className={styles.label} htmlFor={titleInputId}>
                Название документа
              </label>
              <input
                id={titleInputId}
                name="title"
                type="text"
                maxLength={200}
                disabled={isUploading}
                aria-describedby={formError ? formErrorId : undefined}
                className={styles.input}
                placeholder="По умолчанию — имя выбранного файла"
                value={docTitle}
                onChange={(e) => {
                  setDocTitle(e.target.value);
                  setTitleEditedManually(e.target.value.trim().length > 0);
                  if (formError) setFormError(null);
                }}
              />
            </div>

            <fieldset className={styles.fieldset} disabled={isUploading}>
              <legend className={styles.legend}>Версия XML-схемы</legend>

              {schemasLoading ? (
                <div className={styles.schemaLoading}>Загрузка доступных версий схем...</div>
              ) : schemas.length === 0 ? (
                <div className={styles.schemaLoading}>Нет доступных версий XML-схем</div>
              ) : (
                <div className={styles.radioList}>
                  <label
                    htmlFor="import-schema-auto"
                    className={
                      selectedSchemaKey === 'auto' ? styles.radioCardActive : styles.radioCard
                    }
                  >
                    <input
                      id="import-schema-auto"
                      type="radio"
                      name="schemaCode"
                      value="auto"
                      checked={selectedSchemaKey === 'auto'}
                      onChange={() => {
                        setSelectedSchemaKey('auto');
                        if (formError) setFormError(null);
                      }}
                      className={styles.radioInput}
                    />
                    <span className={styles.radioText}>
                      Определить автоматически по содержимому файла
                    </span>
                  </label>
                  {schemas.map((schema) => {
                    const itemKey = `${schema.kind ?? ''}::${schema.code}`;
                    const isSelected = selectedSchemaKey === itemKey;
                    const radioId = `import-schema-${schema.kind ?? 'default'}-${schema.code}`;
                    const kindSuffix =
                      schema.kindTitle && schema.kind && schema.kind !== 'explanatory-note'
                        ? ` (${schema.kindTitle})`
                        : '';
                    const labelText = schema.isDefault
                      ? `${schema.code}${kindSuffix} - актуальная`
                      : `${schema.code}${kindSuffix}`;

                    return (
                      <label
                        key={itemKey}
                        htmlFor={radioId}
                        className={isSelected ? styles.radioCardActive : styles.radioCard}
                      >
                        <input
                          id={radioId}
                          type="radio"
                          name="schemaCode"
                          value={itemKey}
                          checked={isSelected}
                          onChange={() => {
                            setSelectedSchemaKey(itemKey);
                            if (formError) setFormError(null);
                          }}
                          className={styles.radioInput}
                        />
                        <span className={styles.radioText}>{labelText}</span>
                      </label>
                    );
                  })}
                </div>
              )}
            </fieldset>

            <div className={styles.field}>
              <span className={styles.label}>XML-файл</span>
              <div
                className={`${styles.dropzone} ${isDragOver ? styles.dropzoneActive : ''} ${selectedFile ? styles.dropzoneSelected : ''}`}
                onDragEnter={handleDragEnter}
                onDragOver={handleDragOver}
                onDragLeave={handleDragLeave}
                onDrop={handleDrop}
              >
                {selectedFile ? (
                  <>
                    <div className={styles.selectedFileInfo}>
                      <span className={styles.selectedFileName}>{selectedFile.name}</span>
                      <span className={styles.selectedFileSize}>{formatFileSize(selectedFile.size)}</span>
                    </div>
                    <button
                      ref={selectFileBtnRef}
                      type="button"
                      className={styles.secondaryPillButton}
                      disabled={isUploading}
                      onClick={() => fileInputRef.current?.click()}
                    >
                      Заменить файл
                    </button>
                  </>
                ) : (
                  <>
                    <p className={styles.dropzoneText}>
                      Выберите XML-файл на компьютере или перетащите в это окно
                    </p>
                    <button
                      ref={selectFileBtnRef}
                      type="button"
                      className={styles.secondaryPillButton}
                      disabled={isUploading}
                      onClick={() => fileInputRef.current?.click()}
                    >
                      Выбрать файл
                    </button>
                  </>
                )}
              </div>
            </div>

            <div className={styles.formActions}>
              <Link
                to={projectDocsUrl}
                state={{ projectName: projectTitle }}
                className={styles.secondaryPillButton}
              >
                Отмена
              </Link>
              <button
                type="submit"
                className={styles.primaryPillButton}
                disabled={isUploading}
              >
                {isUploading ? 'Импорт файла...' : 'Импортировать'}
              </button>
            </div>
          </form>
        </div>
      )}

      {viewState.status === 'error' && (
        <div className={styles.resultCard} role="alert">
          <div className={styles.resultHeader}>
            <span className={styles.fileName}>{viewState.fileName}</span>
            {viewState.detectedSchema && (
              <span className={styles.versionError}>
                Версия {viewState.detectedSchema}
              </span>
            )}
          </div>

          <p className={styles.errorTitle}>{viewState.title}</p>
          {viewState.detail && (
            <p className={styles.errorDetail}>{viewState.detail}</p>
          )}

          <div className={styles.cardActions}>
            <button
              type="button"
              className={styles.secondaryPillButton}
              onClick={handleReset}
            >
              Изменить параметры или файл
            </button>
          </div>
        </div>
      )}

      {viewState.status === 'success' && (
        <div className={styles.resultCard} role="status">
          <div className={styles.resultHeader}>
            <div className={styles.successHeaderTitles}>
              <span className={styles.successDocTitle}>{viewState.documentTitle}</span>
              <span className={styles.fileName}>{viewState.fileName}</span>
            </div>
            {viewState.detectedSchema && (
              <span className={styles.versionSuccess}>
                Версия {viewState.detectedSchema}
              </span>
            )}
          </div>

          <p className={styles.successText}>
            Перенесено полей: {viewState.importedFields}. Документ готов к редактированию.
          </p>

          {viewState.warnings.length > 0 && (
            <ul className={styles.warningsList}>
              {viewState.warnings.map((w, idx) => (
                <li key={`${w.path}-${idx}`}>
                  {w.path}: {w.reason}
                </li>
              ))}
            </ul>
          )}

          <div className={styles.cardActions}>
            <button
              type="button"
              className={styles.primaryPillButton}
              onClick={() =>
                navigate(
                  viewState.documentId > 0
                    ? `/documents/${viewState.documentId}/edit`
                    : projectDocsUrl,
                  { state: { projectName: projectTitle } }
                )
              }
            >
              Открыть в редакторе
            </button>
            <Link
              to={projectDocsUrl}
              state={{ projectName: projectTitle }}
              className={styles.secondaryPillButton}
            >
              К документам проекта
            </Link>
          </div>
        </div>
      )}
    </div>
  );
};

export default ImportDocumentPage;
