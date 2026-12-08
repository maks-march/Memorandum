// frontend/src/pages/DocumentPage/DocumentPage.tsx
//
// Карточка документа (/documents/:id): всё одной загрузкой GET /documents/{id}.
// Вкладки: «Разделы», «Участники», «Версии», «Проверка», «XML» (выключена,
// пока canDownloadXml = false). Редактирование сведений — срез 2,
// версии — срез 4, участники — срез 3.

import React, { useCallback, useEffect, useMemo, useState } from 'react';
import clsx from 'clsx';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  OBJECT_KIND_LABELS,
  WORK_TYPE_LABELS,
  archiveDocument,
  deleteDocument,
  getDocumentDetails,
  unarchiveDocument,
  DOCUMENT_STATUS_LABELS,
  PARTICIPANT_KIND_LABELS,
  type DocumentDetails,
  type DocumentSection,
  type DocumentParticipant,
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
import { SectionPanel } from './SectionPanel';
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

export const DocumentPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const documentId = Number(id);

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [actionFailure, setActionFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [tab, setTab] = useState<TabCode>('details');
  const [openSection, setOpenSection] = useState<DocumentSection | null>(null);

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

  const applySection = (section: DocumentSection) => {
    setDetails((prev) =>
      prev
        ? {
            ...prev,
            sections: prev.sections.map((item) => (item.code === section.code ? section : item)),
          }
        : prev
    );
    setOpenSection(null);
    setNotice('Раздел сохранён');
    // Прогресс и статус документа меняет сервер — перечитываем карточку.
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

  const sectionsWithProgress = useMemo(() => {
    if (!details) return [];

    return details.sections.map((section) => ({
      section,
      progress: details.completion.sections.find((item) => item.code === section.code),
    }));
  }, [details]);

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

      {/* Блок «Объект» */}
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
        <div className={ui.card}>
          <div className={ui.cardHeader}>
            <h2 className={ui.cardTitle}>Разделы документа</h2>
          </div>

          {sectionsWithProgress.length === 0 ? (
            <EmptyState title="Разделов нет" hint="Схема этой версии не описывает разделы." />
          ) : (
            <ul className={styles.sectionList}>
              {sectionsWithProgress.map(({ section, progress }) => (
                <li key={section.code}>
                  <button type="button" className={styles.sectionRow} onClick={() => setOpenSection(section)}>
                    <span className={styles.sectionRowTitle}>{section.title}</span>
                    <span className={styles.sectionRowCode}>
                      {progress ? `${progress.filled} / ${progress.total}` : ''}
                    </span>
                    <span
                      className={clsx(
                        styles.sectionRowState,
                        section.filled ? styles.sectionRowFilled : styles.sectionRowEmpty
                      )}
                    >
                      {section.filled ? 'Заполнен' : 'Не заполнен'}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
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

      {tab === 'checks' && <ChecksTab documentId={meta.id} />}

      {tab === 'xml' && (
        <div className={ui.card}>
          <EmptyState
            title="Выгрузка XML недоступна"
            hint={
              canDownloadXml
                ? 'Выгрузка появится в следующем обновлении.'
                : 'Кнопка станет доступна после проверки документа без ошибок.'
            }
          />
        </div>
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

      {openSection && (
        <SectionPanel
          documentId={meta.id}
          section={openSection}
          readOnly={isArchived}
          onClose={() => setOpenSection(null)}
          onSaved={applySection}
        />
      )}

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
