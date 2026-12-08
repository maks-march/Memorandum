// frontend/src/pages/ProjectsPage/ProjectsPage.tsx
//
// «Проекты»: таблица проектов организации, живой поиск, фильтры по виду работ
// и типу объекта, архив, удаление и действия строки. Данные — GET /projects;
// фильтр по архиву и поиск считает сервер, тип объекта — интерфейс.

import React, { useCallback, useEffect, useId, useMemo, useState } from 'react';
import { NavLink, useNavigate } from 'react-router-dom';
import {
  OBJECT_KIND_LABELS,
  WORK_TYPE_LABELS,
  archiveProject,
  deleteProject,
  getProjectDetails,
  getProjects,
  unarchiveProject,
  type ObjectKindCode,
  type ProjectDocumentsCount,
  type ProjectItem,
  type WorkTypeCode,
} from '@/api';
import {
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import { formatDocumentDate } from '../DocumentsPage/documentHelpers';
import styles from './ProjectsPage.module.css';

type ArchivedFilter = 'all' | 'active' | 'archived';

/** Счётчики документов: показываются в карточке выбранного проекта. */
const COUNTER_LABELS: Record<keyof ProjectDocumentsCount, string> = {
  total: 'Всего',
  draft: 'Черновики',
  verified: 'Проверены',
  hasErrors: 'С ошибками',
  archived: 'В архиве',
};

export const ProjectsPage: React.FC = () => {
  const navigate = useNavigate();
  const titleId = useId();
  const searchInputId = useId();

  const [projects, setProjects] = useState<ProjectItem[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);

  const [searchQuery, setSearchQuery] = useState('');
  const [workTypeFilter, setWorkTypeFilter] = useState<'all' | WorkTypeCode>('all');
  const [objectFilter, setObjectFilter] = useState<'all' | ObjectKindCode>('all');
  const [archivedFilter, setArchivedFilter] = useState<ArchivedFilter>('all');

  const [notice, setNotice] = useState<string | null>(null);
  const [actionFailure, setActionFailure] = useState<Failure | null>(null);
  const [busyProjectId, setBusyProjectId] = useState<number | null>(null);

  const [countersFor, setCountersFor] = useState<ProjectItem | null>(null);
  const [counters, setCounters] = useState<ProjectDocumentsCount | null>(null);
  const [countersFailure, setCountersFailure] = useState<Failure | null>(null);

  const [pendingArchive, setPendingArchive] = useState<ProjectItem | null>(null);
  const [pendingDelete, setPendingDelete] = useState<ProjectItem | null>(null);

  const load = useCallback(async () => {
    const result = await getProjects({
      q: searchQuery,
      archived: archivedFilter === 'all' ? undefined : archivedFilter === 'archived',
    });

    if (!result.ok) {
      setProjects([]);
      setTotal(0);
      setFailure(toFailure(result));
    } else {
      setFailure(null);
      setProjects(result.data.items);
      setTotal(result.data.total);
    }

    setLoading(false);
  }, [searchQuery, archivedFilter]);

  useEffect(() => {
    setLoading(true);
    const timeoutId = setTimeout(() => void load(), 150);
    return () => clearTimeout(timeoutId);
  }, [load]);

  useEffect(() => {
    document.title = 'Проекты | Memorandum';
  }, []);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  const visibleProjects = useMemo(() => {
    return projects.filter((project) => {
      if (workTypeFilter !== 'all' && project.workType !== workTypeFilter) return false;
      if (objectFilter !== 'all' && project.objectKind !== objectFilter) return false;
      return true;
    });
  }, [projects, workTypeFilter, objectFilter]);

  const handleToggleArchive = async () => {
    if (!pendingArchive) return;

    const project = pendingArchive;
    setBusyProjectId(project.id);
    const result = project.isArchived
      ? await unarchiveProject(project.id)
      : await archiveProject(project.id);
    setBusyProjectId(null);
    setPendingArchive(null);

    if (!result.ok) {
      setActionFailure(toFailure(result));
      return;
    }

    setNotice(project.isArchived ? 'Проект возвращён из архива' : 'Проект отправлен в архив');
    await load();
  };

  const handleDelete = async () => {
    if (!pendingDelete) return;

    setBusyProjectId(pendingDelete.id);
    const result = await deleteProject(pendingDelete.id);
    setBusyProjectId(null);
    setPendingDelete(null);

    if (!result.ok) {
      setActionFailure(toFailure(result));
      return;
    }

    setNotice('Проект удалён');
    await load();
  };

  const showCounters = async (project: ProjectItem) => {
    setCountersFor(project);
    setCounters(null);
    setCountersFailure(null);

    const result = await getProjectDetails(project.id);

    if (!result.ok) {
      setCountersFailure(toFailure(result));
      return;
    }

    setCounters(result.data.documents);
  };

  return (
    <div className={styles.container}>
      <div className={styles.headerRow}>
        <div>
          <h1 id={titleId} className={styles.title}>
            Проекты
          </h1>
          {!loading && !failure && (
            <p className={styles.subtitleCount}>
              {total === 0 ? 'Нет проектов' : `Всего проектов: ${total}`}
            </p>
          )}
        </div>
        <NavLink to="/projects/new" className={styles.createButton}>
          + Новый проект
        </NavLink>
      </div>

      {notice && <SuccessAlert message={notice} />}
      {actionFailure && (
        <ErrorAlert
          message={actionFailure.message}
          hint={
            actionFailure.code === 'PROJECT_HAS_DOCUMENTS'
              ? 'Проект с документами не удаляется: отправьте его в архив.'
              : undefined
          }
          actionLabel="Закрыть"
          onAction={() => setActionFailure(null)}
        />
      )}
      {failure && (
        <ErrorAlert
          message={failure.message}
          actionLabel={failure.action === 'login' ? 'Войти' : 'Повторить'}
          onAction={() => (failure.action === 'login' ? navigate('/login') : void load())}
        />
      )}

      <div className={styles.toolbar}>
        <div className={styles.searchWrapper}>
          <label htmlFor={searchInputId} className={styles.visuallyHidden}>
            Поиск проектов
          </label>
          <svg
            className={styles.searchIcon}
            viewBox="0 0 20 20"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
          >
            <circle cx="9" cy="9" r="6" />
            <path d="M13.5 13.5L18 18" />
          </svg>
          <input
            id={searchInputId}
            type="text"
            className={styles.searchInput}
            placeholder="Поиск..."
            value={searchQuery}
            onChange={(event) => setSearchQuery(event.target.value)}
          />
        </div>

        <select
          className={styles.select}
          value={workTypeFilter}
          onChange={(event) => setWorkTypeFilter(event.target.value as 'all' | WorkTypeCode)}
          aria-label="Фильтр по виду работ"
        >
          <option value="all">Все виды работ</option>
          {(Object.keys(WORK_TYPE_LABELS) as WorkTypeCode[]).map((code) => (
            <option key={code} value={code}>
              {WORK_TYPE_LABELS[code]}
            </option>
          ))}
        </select>

        <select
          className={styles.select}
          value={objectFilter}
          onChange={(event) => setObjectFilter(event.target.value as 'all' | ObjectKindCode)}
          aria-label="Фильтр по типам объектов"
        >
          <option value="all">Все объекты</option>
          {(Object.keys(OBJECT_KIND_LABELS) as ObjectKindCode[]).map((code) => (
            <option key={code} value={code}>
              {OBJECT_KIND_LABELS[code]}
            </option>
          ))}
        </select>

        <select
          className={styles.select}
          value={archivedFilter}
          onChange={(event) => setArchivedFilter(event.target.value as ArchivedFilter)}
          aria-label="Архив"
        >
          <option value="all">Все проекты</option>
          <option value="active">Только действующие</option>
          <option value="archived">Только архивные</option>
        </select>
      </div>

      {loading ? (
        <LoadingSkeleton blocks={3} />
      ) : visibleProjects.length === 0 && !failure ? (
        <EmptyState
          title="Проекты не найдены"
          hint={
            searchQuery.trim() || workTypeFilter !== 'all' || objectFilter !== 'all' || archivedFilter !== 'all'
              ? 'Под выбранные условия ничего не подходит — измените поиск или фильтры.'
              : 'Создайте первый проект: в нём появятся пояснительные записки.'
          }
        />
      ) : (
        <div className={styles.tableContainer}>
          <table className={styles.table} aria-labelledby={titleId}>
            <thead>
              <tr className={styles.tableHeadRow}>
                <th className={styles.th}>Проект</th>
                <th className={styles.th}>Адрес</th>
                <th className={styles.th}>Вид работ</th>
                <th className={styles.th}>Ответственный</th>
                <th className={styles.th}>Документы</th>
                <th className={styles.th}>Создан</th>
                <th className={styles.th} aria-label="Действия" />
              </tr>
            </thead>
            <tbody>
              {visibleProjects.map((project) => (
                <tr key={project.id} className={styles.tableBodyRow}>
                  <td className={styles.td}>
                    <button
                      type="button"
                      className={styles.projectLink}
                      onClick={() =>
                        navigate(`/projects/${project.id}/documents`, {
                          state: { projectName: project.name },
                        })
                      }
                    >
                      {project.name}
                    </button>
                    {project.isArchived && <span className={styles.projectMeta}> · архив</span>}
                    {project.code && <span className={styles.projectMeta}> · {project.code}</span>}
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectAddress}>{project.addressText || 'Не указан'}</span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectWorkType}>
                      {WORK_TYPE_LABELS[project.workType] ?? project.workType}
                    </span>
                    <span className={styles.projectMeta}>
                      {' '}
                      · {OBJECT_KIND_LABELS[project.objectKind] ?? project.objectKind}
                    </span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectResponsible}>
                      {project.responsible?.fullName ?? 'Не назначен'}
                    </span>
                  </td>
                  <td className={styles.td}>
                    <button
                      type="button"
                      className={styles.counterButton}
                      onClick={() => void showCounters(project)}
                    >
                      {project.documentsCount}
                    </button>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectMeta}>{formatDocumentDate(project.createdAt)}</span>
                  </td>
                  <td className={styles.tdActions}>
                    <div className={styles.rowActions}>
                      <Button
                        variant="ghost"
                        onClick={() =>
                          navigate(`/projects/${project.id}/documents`, {
                            state: { projectName: project.name },
                          })
                        }
                      >
                        Документы
                      </Button>
                      <Button
                        variant="ghost"
                        disabled={busyProjectId === project.id}
                        onClick={() => setPendingArchive(project)}
                      >
                        {project.isArchived ? 'Из архива' : 'В архив'}
                      </Button>
                      <Button
                        variant="ghost"
                        disabled={busyProjectId === project.id}
                        onClick={() => setPendingDelete(project)}
                      >
                        Удалить
                      </Button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {countersFor && (
        <div className={ui.card} style={{ marginTop: 20 }}>
          <div className={ui.cardHeader}>
            <h2 className={ui.cardTitle}>Документы проекта «{countersFor.name}»</h2>
            <Button variant="ghost" onClick={() => setCountersFor(null)}>
              Закрыть
            </Button>
          </div>

          {countersFailure && <ErrorAlert message={countersFailure.message} />}
          {!counters && !countersFailure && <LoadingSkeleton blocks={1} />}
          {counters && (
            <div className={ui.grid3}>
              {(Object.keys(COUNTER_LABELS) as (keyof ProjectDocumentsCount)[]).map((key) => (
                <div key={key} className={ui.definition}>
                  <span className={ui.definitionTerm}>{COUNTER_LABELS[key]}</span>
                  <span className={ui.definitionValue}>{counters[key]}</span>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      <ConfirmDialog
        open={pendingArchive !== null}
        title={pendingArchive?.isArchived ? 'Вернуть проект из архива?' : 'Отправить проект в архив?'}
        text={
          pendingArchive?.isArchived
            ? 'Проект снова станет доступен для работы: документы вернутся в список действующих.'
            : 'Документы архивного проекта останутся на месте. Новые документы в архивный проект не создаются.'
        }
        confirmLabel={pendingArchive?.isArchived ? 'Из архива' : 'В архив'}
        busy={busyProjectId !== null}
        onConfirm={() => void handleToggleArchive()}
        onCancel={() => setPendingArchive(null)}
      />

      <ConfirmDialog
        open={pendingDelete !== null}
        title="Удалить проект?"
        text={`«${pendingDelete?.name ?? ''}» будет удалён вместе с участниками. Если в проекте есть документы, сервер откажет: отправьте проект в архив.`}
        confirmLabel="Удалить"
        variant="danger"
        busy={busyProjectId !== null}
        onConfirm={() => void handleDelete()}
        onCancel={() => setPendingDelete(null)}
      />
    </div>
  );
};

export default ProjectsPage;
