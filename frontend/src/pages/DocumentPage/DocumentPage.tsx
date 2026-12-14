// frontend/src/pages/DocumentPage/DocumentPage.tsx
//
// Карточка документа (/documents/:id): всё одной загрузкой GET /documents/{id}.
// Вкладки: «Сведения», «Разделы», «Участники», «Версии», «Проверка», «XML».
//
// Три правила экрана:
// 1. Разделы заполняются формой по манифесту схемы (EditorTab), а не JSON-ом.
// 2. Результат проверки живёт здесь: он подсвечивает поля и открывает XML.
// 3. Вкладка «XML» выключена, пока документ не проверен без ошибок, — и это
//    состояние приходит с сервера (canDownloadXml), а не считается на клиенте.

import React, { useCallback, useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  getDocumentDetails,
  validateDocument,
  OBJECT_KIND_LABELS,
  WORK_TYPE_LABELS,
  archiveDocument,
  deleteDocument,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  documentKindLabel,
  DEFAULT_DOCUMENT_KIND,
  PARTICIPANT_KIND_LABELS,
  type DocumentDetails,
  type DocumentParticipant,
  type ValidationResult,
  type XmlArtifact,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  LoadingSkeleton,
  StatusBadge,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { ObjectEditForm } from './ObjectEditForm';
import { ParticipantsTab } from './ParticipantsTab';
import { VersionsTab } from './VersionsTab';
import { ChecksTab } from './ChecksTab';
import { EditorTab } from './EditorTab';
import { XmlTab } from './XmlTab';
import styles from './DocumentPage.module.css';

type TabCode = 'details' | 'sections' | 'participants' | 'versions' | 'checks' | 'xml';

const TABS: { code: TabCode; label: string }[] = [
  { code: 'details', label: 'Сведения' },
  { code: 'sections', label: 'Разделы' },
  { code: 'participants', label: 'Участники' },
  { code: 'versions', label: 'Версии' },
  { code: 'checks', label: 'Проверка' },
  { code: 'xml', label: 'XML' },
];

/** Вкладка из адреса: ссылки на проверку и XML приходят с других экранов. */
function initialTab(): TabCode {
  const requested = new URLSearchParams(window.location.search).get('tab');
  return TABS.some((item) => item.code === requested) ? (requested as TabCode) : 'details';
}

export const DocumentPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const documentId = Number(id);

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [actionFailure, setActionFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  // Вкладку можно открыть ссылкой: /documents/12?tab=checks
  const [tab, setTab] = useState<TabCode>(() => initialTab());
  const [validation, setValidation] = useState<ValidationResult | null>(null);
  const [checking, setChecking] = useState(false);
  const [checkFailure, setCheckFailure] = useState<Failure | null>(null);
  const [focus, setFocus] = useState<{ section: string | null; fieldId: string | null }>({
    section: null,
    fieldId: null,
  });

  const [busy, setBusy] = useState(false);
  const [confirmArchive, setConfirmArchive] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);

  const isValidId = Number.isInteger(documentId) && documentId > 0;

  const load = useCallback(async () => {
    if (!isValidId) {
      setLoading(false);
      setFailure({ message: 'Документ не найден', action: 'notFound' });
      return;
    }

    const result = await getDocumentDetails(documentId);

    if (!result.ok) {
      setFailure(toFailure(result));
      setDetails(null);
    } else {
      setFailure(null);
      setDetails(result.data);
      document.title = `${result.data.document.title} | Memorandum`;
    }

    setLoading(false);
  }, [documentId, isValidId]);

  useEffect(() => {
    setLoading(true);
    void load();
  }, [load]);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  /** Вкладки, которым достаточно карточки, получают новые данные сразу. */
  const applyDetails = (next: DocumentDetails) => {
    setDetails(next);
    setActionFailure(null);
  };

  const applyParticipants = (participants: DocumentParticipant[]) => {
    setDetails((prev) => (prev ? { ...prev, participants } : prev));
  };

  /**
   * Запуск проверки. Кнопка есть и в редакторе, и на вкладке проверки —
   * обе зовут этот обработчик, чтобы не расходиться в поведении.
   */
  const runCheck = async () => {
    if (!details) return;

    setChecking(true);
    setCheckFailure(null);

    const response = await validateDocument(details.document.id);

    setChecking(false);

    if (!response.ok) {
      setCheckFailure(toFailure(response));
      return;
    }

    applyValidation(response.data);
  };

  /**
   * Результат проверки: замечания раскладываются по полям для подсветки,
   * успешная проверка открывает вкладку «XML».
   */
  const applyValidation = (result: ValidationResult) => {
    setValidation(result);

    if (result.ok) setNotice('Проверка пройдена — XML доступен на вкладке «XML»');
    // canDownloadXml и статус документа считает сервер — перечитываем карточку.
    void load();
  };

  /**
   * Раздел проверен после автосохранения: замечания этого раздела заменяют
   * прежние, чужие разделы не трогаются — полную проверку не запускаем.
   */
  const applySectionCheck = useCallback((section: string, result: ValidationResult) => {
    setValidation((prev) => {
      // Проверка раздела не видит остальные разделы: общий `ok` и счётчики
      // оставляем прежние, подменяем только замечания проверенного раздела.
      const kept = (prev?.issues ?? []).filter((issue) => issue.section !== section);
      const issues = [...kept, ...result.issues];
      const sectionErrors = result.errorCount;
      const sectionWarnings = result.warningCount;

      if (!prev) {
        return { ...result, issues };
      }

      return {
        ...prev,
        issues,
        errorCount: prev.errorCount,
        warningCount: prev.warningCount,
        sectionErrors: { ...prev.sectionErrors, [section]: sectionErrors },
        sectionWarnings: { ...prev.sectionWarnings, [section]: sectionWarnings },
      };
    });
  }, []);

  /** Ошибки полей для редактора: «section::fieldId» → текст замечания. */
  const fieldErrors = useMemo(() => {
    const map: Record<string, string> = {};

    for (const issue of validation?.issues ?? []) {
      if (issue.severity !== 'error' || !issue.section || !issue.fieldId) continue;
      map[`${issue.section}::${issue.fieldId}`] = issue.message;
    }

    return map;
  }, [validation]);

  /** Переход из таблицы замечаний к полю: открываем редактор и прокручиваем к разделу. */
  const openField = (section: string | null, fieldId: string | null) => {
    setTab('sections');
    setFocus({ section, fieldId });

    // Сброс после перехода: иначе повторный клик по тому же полю не сработает.
    window.setTimeout(() => setFocus({ section: null, fieldId: null }), 2000);
  };

  const applyXmlArtifact = (artifact: XmlArtifact) => {
    setNotice(`XML сформирован: ${artifact.fileName}`);
    void load();
  };

  const handleToggleArchive = async () => {
    if (!details) return;

    setBusy(true);
    const isArchived = details.document.status === 'archived';
    const result = isArchived
      ? await unarchiveDocument(details.document.id)
      : await archiveDocument(details.document.id);
    setBusy(false);
    setConfirmArchive(false);

    if (!result.ok) {
      setActionFailure(toFailure(result));
      return;
    }

    setNotice(isArchived ? 'Документ возвращён из архива' : 'Документ отправлен в архив');
    await load();
  };

  const handleDelete = async () => {
    if (!details) return;

    setBusy(true);
    const result = await deleteDocument(details.document.id);
    setBusy(false);
    setConfirmDelete(false);

    if (!result.ok) {
      setActionFailure(toFailure(result));
      return;
    }

    navigate('/documents', { replace: true });
  };

  if (loading) {
    return (
      <div className={styles.container}>
        <LoadingSkeleton blocks={3} />
      </div>
    );
  }

  if (!details) {
    return (
      <div className={styles.container}>
        {failure ? (
          <>
            <ErrorAlert
              message={failure.message}
              actionLabel={failure.action === 'login' ? 'Войти' : undefined}
              onAction={failure.action === 'login' ? () => navigate('/login') : undefined}
            />
            <Button variant="secondary" onClick={() => navigate('/documents')}>
              К списку документов
            </Button>
          </>
        ) : (
          <EmptyState title="Документ не найден" />
        )}
      </div>
    );
  }

  const { document: meta, object, completion, participants, canDownloadXml } = details;
  const isArchived = meta.status === 'archived';
  // Объект капитального строительства — раздел пояснительной записки: остальные
  // виды его не показывают, их поля приходят схемой.
  const isNoteKind = (meta.kind ?? DEFAULT_DOCUMENT_KIND) === DEFAULT_DOCUMENT_KIND;

  return (
    <div className={styles.container}>
      <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
        <Link to="/projects" className={styles.breadcrumbLink}>
          Проекты
        </Link>
        <span aria-hidden="true">/</span>
        <Link
          to={`/projects/${meta.projectId}/documents`}
          state={{ projectName: meta.projectName }}
          className={styles.breadcrumbLink}
        >
          {meta.projectName}
        </Link>
        <span aria-hidden="true">/</span>
        <span>{meta.title}</span>
      </nav>

      <div className={styles.headerRow}>
        <div className={styles.titleBlock}>
          <h1 className={styles.title}>{meta.title}</h1>
          <div className={styles.metaRow}>
            <StatusBadge status={meta.status} />
            <span className={styles.metaItem}>
              <span className={styles.metaLabel}>Вид:</span>
              <span className={styles.metaValue}>
                {meta.kindTitle ?? documentKindLabel(meta.kind)}
              </span>
            </span>
            <span className={styles.metaItem}>
              <span className={styles.metaLabel}>Схема:</span>
              <span className={styles.metaValue}>{meta.schemaCode}</span>
            </span>
            <span className={styles.metaItem}>
              <span className={styles.metaLabel}>Организация:</span>
              <span className={styles.metaValue}>{meta.organizationName}</span>
            </span>
            <span className={styles.metaItem}>
              <span className={styles.metaLabel}>Автор:</span>
              <span className={styles.metaValue}>{meta.author || 'Не указан'}</span>
            </span>
            <span className={styles.metaItem}>
              <span className={styles.metaLabel}>Обновлён:</span>
              <span className={styles.metaValue}>{formatDateTime(meta.updatedAt)}</span>
            </span>
          </div>
        </div>

        <div className={styles.headerActions}>
          <Button variant="secondary" onClick={() => setConfirmArchive(true)} disabled={busy}>
            {isArchived ? 'Из архива' : 'В архив'}
          </Button>
          <Button variant="danger" onClick={() => setConfirmDelete(true)} disabled={busy}>
            Удалить
          </Button>
        </div>
      </div>

      {notice && <SuccessAlert message={notice} />}
      {actionFailure && <ErrorAlert message={actionFailure.message} />}
      {isArchived && (
        <ErrorAlert
          title="Документ в архиве"
          message="Правка, участники и версии недоступны. Верните документ из архива, чтобы продолжить работу."
        />
      )}

      {/* Блок «Объект» — часть пояснительной записки: у другого вида документа
          сведения об объекте приходят полями схемы, и дублировать их не нужно. */}
      {isNoteKind && (
      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Объект капитального строительства</h2>
        </div>

        <div className={styles.objectGrid}>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>Наименование объекта</span>
            <span className={ui.definitionValue}>{object.objectName || '—'}</span>
          </div>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>Вид работ</span>
            <span className={ui.definitionValue}>
              {WORK_TYPE_LABELS[object.workType] ?? object.workType}
            </span>
          </div>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>Тип объекта</span>
            <span className={ui.definitionValue}>
              {OBJECT_KIND_LABELS[object.objectKind] ?? object.objectKind}
            </span>
          </div>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>Адрес (местоположение)</span>
            <span className={ui.definitionValue}>{object.addressText || 'Не указан'}</span>
          </div>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>ОКТМО</span>
            <span className={ui.definitionValue}>
              {object.oktmoCode
                ? `${object.oktmoCode}${object.oktmoName ? ` — ${object.oktmoName}` : ''}`
                : 'Не указан'}
            </span>
          </div>
          <div className={ui.definition}>
            <span className={ui.definitionTerm}>Ответственный</span>
            <span className={ui.definitionValue}>
              {details.responsible?.fullName ?? 'Не назначен'}
            </span>
          </div>
        </div>
      </div>
      )}

      {/* Прогресс */}
      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Прогресс заполнения</h2>
          <span className={styles.progressCount}>
            {completion.filledFields} из {completion.totalFields} полей
          </span>
        </div>

        <div className={styles.progressHeader}>
          <span className={styles.progressPercent}>{completion.percent}%</span>
          <span className={styles.progressCount}>по обязательным полям</span>
        </div>

        <div
          className={styles.progressBar}
          role="progressbar"
          aria-valuenow={completion.percent}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-label="Заполнение документа"
        >
          <div className={styles.progressFill} style={{ width: `${completion.percent}%` }} />
        </div>

        <ul className={styles.sectionProgressList}>
          {completion.sections.map((section) => (
            <li key={section.code} className={styles.sectionProgressItem}>
              <div className={styles.sectionProgressTop}>
                <span className={styles.sectionProgressName}>
                  {details.sections.find((item) => item.code === section.code)?.title ?? section.code}
                </span>
                <span className={styles.sectionProgressNumbers}>
                  {section.filled} / {section.total}
                  {section.required > 0 && (
                    <span className={styles.sectionProgressRequired}>
                      {' '}
                      · обязательных: {section.required}
                    </span>
                  )}
                </span>
              </div>
              <div className={styles.sectionProgressEmpty}>
                <div
                  className={styles.sectionProgressEmptyFill}
                  style={{
                    width: section.total ? `${Math.round((section.filled / section.total) * 100)}%` : '0%',
                  }}
                />
              </div>
            </li>
          ))}
        </ul>
      </div>

      {/* Вкладки */}
      <div className={styles.tabs} role="tablist" aria-label="Части карточки документа">
        {TABS.map((item) => {
          const disabled = item.code === 'xml' && !canDownloadXml;

          return (
            <button
              key={item.code}
              type="button"
              role="tab"
              aria-selected={tab === item.code}
              className={clsx(styles.tab, tab === item.code && styles.tabActive)}
              disabled={disabled}
              title={
                disabled
                  ? 'Выгрузка появится после проверки документа без ошибок'
                  : undefined
              }
              onClick={() => setTab(item.code)}
            >
              {item.label}
              {item.code === 'participants' && participants.length > 0 && (
                <span className={styles.tabBadge}>{participants.length}</span>
              )}
            </button>
          );
        })}
      </div>

      {tab === 'details' && (
        <ObjectEditForm details={details} readOnly={isArchived} onSaved={applyDetails} />
      )}

      {tab === 'sections' && (
        <EditorTab
          details={details}
          readOnly={isArchived}
          fieldErrors={fieldErrors}
          focusSection={focus.section}
          focusField={focus.fieldId}
          onRunCheck={() => void runCheck()}
          checking={checking}
          onSectionChecked={applySectionCheck}
        />
      )}

      {tab === 'participants' && (
        <ParticipantsTab
          documentId={meta.id}
          participants={participants}
          readOnly={isArchived}
          onChanged={applyParticipants}
        />
      )}

      {tab === 'versions' && (
        <VersionsTab documentId={meta.id} readOnly={isArchived} onRestored={applyDetails} />
      )}

      {tab === 'checks' && (
        <ChecksTab
          documentId={meta.id}
          canWrite={!isArchived}
          canDownloadXml={canDownloadXml}
          result={validation}
          running={checking}
          failure={checkFailure}
          onRun={() => void runCheck()}
          onOpenField={openField}
        />
      )}

      {tab === 'xml' && (
        <XmlTab details={details} canWrite={!isArchived} onGenerated={applyXmlArtifact} />
      )}

      <p className={styles.countdown}>
        Статус: {DOCUMENT_STATUS_LABELS[meta.status]} · участники:{' '}
        {participants.length === 0
          ? 'не указаны (вкладка «Участники»)'
          : participants
              .slice(0, 4)
              .map((participant) => PARTICIPANT_KIND_LABELS[participant.kind] ?? participant.kind)
              .join(', ') + (participants.length > 4 ? '…' : '')}
      </p>

      <ConfirmDialog
        open={confirmArchive}
        title={isArchived ? 'Вернуть документ из архива?' : 'Отправить документ в архив?'}
        text={
          isArchived
            ? 'Документ вернётся в работу: станет доступна правка разделов, участников и версий.'
            : 'Архивный документ нельзя править. Прежний статус запомнится и вернётся при восстановлении.'
        }
        confirmLabel={isArchived ? 'Из архива' : 'В архив'}
        busy={busy}
        onConfirm={() => void handleToggleArchive()}
        onCancel={() => setConfirmArchive(false)}
      />

      <ConfirmDialog
        open={confirmDelete}
        title="Удалить документ?"
        text={`«${meta.title}» исчезнет из списков и откроется только после восстановления администратором. Действие нельзя отменить из интерфейса.`}
        confirmLabel="Удалить"
        variant="danger"
        busy={busy}
        onConfirm={() => void handleDelete()}
        onCancel={() => setConfirmDelete(false)}
      />
    </div>
  );
};

export default DocumentPage;
