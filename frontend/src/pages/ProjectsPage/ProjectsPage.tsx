// frontend/src/pages/ProjectsPage/ProjectsPage.tsx
import React, { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { Link, NavLink, useNavigate } from 'react-router-dom';
import {
  archiveProject,
  deleteProject,
  getOrganizationMembers,
  getProjects,
  OBJECT_KIND_LABELS,
  unarchiveProject,
  updateProject,
  WORK_TYPE_LABELS,
  type OrganizationMember,
  type ProjectItem,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import styles from './ProjectsPage.module.css';

const WORK_TYPE_CODE_MAP: Record<string, string> = {
  Строительство: 'Construction',
  Реконструкция: 'Reconstruction',
  'Капитальный ремонт': 'MajorRepair',
  Снос: 'Demolition',
};

const EDIT_WORK_TYPES = ['Construction', 'Reconstruction', 'MajorRepair', 'Demolition'] as const;
const EDIT_OBJECT_KINDS = ['NonIndustrial', 'Industrial', 'Linear'] as const;

/**
 * Страница «Проекты» (по макетам Figma и ТЗ п. 5.2):
 * - Таблица проектов организации с серверным поиском, фильтрами (вид работ, ответственный, архив) и пагинацией
 * - Создание, редактирование, архивация/восстановление и удаление (OrgAdmin) проектов
 */
export const ProjectsPage: React.FC = () => {
  const navigate = useNavigate();
  const currentUser = useDashboardUser();
  const isViewer = Boolean(
    currentUser && currentUser.role !== 'OrgAdmin' && currentUser.role !== 'Editor'
  );
  const isOrgAdmin = currentUser?.role === 'OrgAdmin';

  const [projects, setProjects] = useState<ProjectItem[]>([]);
  const [members, setMembers] = useState<OrganizationMember[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const pageSize = 20;
  const [loading, setLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  // Фильтры
  const [searchQuery, setSearchQuery] = useState('');
  const [workTypeFilter, setWorkTypeFilter] = useState('all');
  const [responsibleFilter, setResponsibleFilter] = useState('all');
  const [archiveFilter, setArchiveFilter] = useState<'active' | 'archived' | 'all'>('active');

  // Редактирование и удаление проекта (ТЗ п. 5.2)
  const [editingProject, setEditingProject] = useState<ProjectItem | null>(null);
  const [editName, setEditName] = useState('');
  const [editObjectName, setEditObjectName] = useState('');
  const [editAddress, setEditAddress] = useState('');
  const [editWorkType, setEditWorkType] = useState('Construction');
  const [editObjectKind, setEditObjectKind] = useState('NonIndustrial');
  const [editResponsibleId, setEditResponsibleId] = useState('');
  const [editError, setEditError] = useState<string | null>(null);
  const [savingEdit, setSavingEdit] = useState(false);

  const [pendingDeleteProject, setPendingDeleteProject] = useState<ProjectItem | null>(null);
  const [deletingProject, setDeletingProject] = useState(false);

  const editDialogRef = useRef<HTMLDialogElement | null>(null);
  const deleteDialogRef = useRef<HTMLDialogElement | null>(null);
  const fetchReqIdRef = useRef(0);
  const formId = useId();

  useEffect(() => {
    document.title = 'Проекты | Memorandum';
  }, []);

  useEffect(() => {
    let active = true;
    getOrganizationMembers().then((res) => {
      if (active && res.ok) {
        setMembers(res.data.filter((m) => m.isActive));
      }
    });
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    setPage(1);
  }, [searchQuery, workTypeFilter, responsibleFilter, archiveFilter]);

  const fetchProjects = useCallback(async () => {
    const reqId = ++fetchReqIdRef.current;
    setLoading(true);
    const responsibleIdNum =
      responsibleFilter !== 'all' && /^\d+$/.test(responsibleFilter)
        ? Number(responsibleFilter)
        : undefined;
    const { items, total: totalCount, error } = await getProjects({
      q: searchQuery,
      workType: workTypeFilter !== 'all' ? WORK_TYPE_CODE_MAP[workTypeFilter] : undefined,
      responsibleId: responsibleIdNum,
      archived: archiveFilter === 'all' ? undefined : archiveFilter === 'archived',
      page,
      pageSize,
    });
    if (fetchReqIdRef.current !== reqId) return;
    setProjects(items);
    setTotal(totalCount);
    setErrorMessage(error || null);
    setLoading(false);
  }, [searchQuery, workTypeFilter, responsibleFilter, archiveFilter, page]);

  useEffect(() => {
    const timeoutId = setTimeout(() => {
      void fetchProjects();
    }, 120);

    return () => {
      clearTimeout(timeoutId);
    };
  }, [fetchProjects]);

  useEffect(() => {
    const dialog = editDialogRef.current;
    if (!dialog) return;
    if (editingProject && !dialog.open) {
      dialog.showModal();
    } else if (!editingProject && dialog.open) {
      dialog.close();
    }
  }, [editingProject]);

  useEffect(() => {
    const dialog = deleteDialogRef.current;
    if (!dialog) return;
    if (pendingDeleteProject && !dialog.open) {
      dialog.showModal();
    } else if (!pendingDeleteProject && dialog.open) {
      dialog.close();
    }
  }, [pendingDeleteProject]);

  const responsibleOptions = useMemo(() => {
    const byId = new Map<number, string>();
    members.forEach((m) => byId.set(m.userId, m.fullName));
    projects.forEach((p) => {
      if (p.responsibleUserId && p.responsibleName && p.responsibleName !== 'Не назначен') {
        if (!byId.has(p.responsibleUserId)) byId.set(p.responsibleUserId, p.responsibleName);
      }
    });
    return Array.from(byId.entries())
      .map(([id, fullName]) => ({ id, fullName }))
      .sort((a, b) => a.fullName.localeCompare(b.fullName, 'ru'));
  }, [members, projects]);

  const openEditDialog = (project: ProjectItem) => {
    setActionError(null);
    setEditError(null);
    setEditingProject(project);
    setEditName(project.name);
    setEditObjectName(project.objectName);
    setEditAddress(project.addressText === 'Не указан' ? '' : project.addressText);
    setEditWorkType(project.workTypeCode || WORK_TYPE_CODE_MAP[project.workType] || 'Construction');
    setEditObjectKind(project.objectKind || 'NonIndustrial');
    setEditResponsibleId(project.responsibleUserId ? String(project.responsibleUserId) : '');
  };

  const handleSaveEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingProject || savingEdit) return;
    if (!editName.trim() || !editObjectName.trim()) {
      setEditError('Заполните название проекта и наименование объекта.');
      return;
    }

    setSavingEdit(true);
    setEditError(null);
    const res = await updateProject(editingProject.id, {
      name: editName.trim(),
      objectName: editObjectName.trim(),
      addressText: editAddress.trim(),
      workType: editWorkType,
      objectKind: editObjectKind,
      responsibleUserId: editResponsibleId ? Number(editResponsibleId) : null,
    });
    setSavingEdit(false);

    if (!res.ok) {
      setEditError(res.error);
      return;
    }

    setEditingProject(null);
    await fetchProjects();
  };

  const handleToggleArchive = async (project: ProjectItem) => {
    setActionError(null);
    const res = project.isArchived
      ? await unarchiveProject(project.id)
      : await archiveProject(project.id);
    if (!res.ok) {
      setActionError(res.error);
      return;
    }
    await fetchProjects();
  };

  const handleConfirmDelete = async () => {
    if (!pendingDeleteProject || deletingProject) return;
    setDeletingProject(true);
    setActionError(null);
    const res = await deleteProject(pendingDeleteProject.id);
    setDeletingProject(false);
    setPendingDeleteProject(null);
    if (!res.ok) {
      setActionError(res.error);
      return;
    }
    if (projects.length <= 1 && page > 1) {
      setPage((prev) => Math.max(1, prev - 1));
    } else {
      await fetchProjects();
    }
  };

  const colCount = isViewer ? 5 : 6;

  return (
    <div className={styles.container}>
      {/* Заголовок и кнопка создания */}
      <div className={styles.headerRow}>
        <h1 className={styles.title}>Проекты</h1>
        {!isViewer && (
          <NavLink to="/projects/new" className={styles.createButton}>
            Новый проект
          </NavLink>
        )}
      </div>

      {/* Панель фильтров: поиск + выпадающие списки (макет Figma) */}
      <search className={styles.toolbar} aria-label="Поиск и фильтрация проектов">
        <div className={styles.searchWrapper}>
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
            type="search"
            className={styles.searchInput}
            placeholder="Поиск..."
            aria-label="Поиск проектов по названию или объекту"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
            autoCorrect="off"
            autoCapitalize="none"
            spellCheck={false}
          />
        </div>

        <select
          className={styles.select}
          value={workTypeFilter}
          onChange={(e) => setWorkTypeFilter(e.target.value)}
          aria-label="Фильтр по виду работ"
        >
          <option value="all">Вид работ</option>
          <option value="Строительство">Строительство</option>
          <option value="Реконструкция">Реконструкция</option>
          <option value="Капитальный ремонт">Капитальный ремонт</option>
          <option value="Снос">Снос</option>
        </select>

        <select
          className={styles.select}
          value={responsibleFilter}
          onChange={(e) => setResponsibleFilter(e.target.value)}
          aria-label="Фильтр по ответственному"
        >
          <option value="all">Ответственный</option>
          {responsibleOptions.map((item) => (
            <option key={item.id} value={String(item.id)}>
              {item.fullName}
            </option>
          ))}
        </select>

        <select
          className={styles.select}
          value={archiveFilter}
          onChange={(e) => setArchiveFilter(e.target.value as 'active' | 'archived' | 'all')}
          aria-label="Фильтр архивных проектов"
        >
          <option value="active">Активные</option>
          <option value="archived">Архивные</option>
          <option value="all">Все проекты</option>
        </select>
      </search>

      {actionError && (
        <div role="alert" className={styles.actionError}>
          {actionError}
        </div>
      )}

      {/* Таблица проектов */}
      <div className={styles.tableContainer}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th scope="col" className={styles.th}>Проект</th>
              <th scope="col" className={styles.th}>Объект</th>
              <th scope="col" className={styles.th}>Вид работ</th>
              <th scope="col" className={styles.th}>Ответственный</th>
              <th scope="col" className={styles.th}>Создан</th>
              {!isViewer && (
                <th scope="col" className={styles.thActions}>
                  <span className={styles.visuallyHidden}>Действия</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={colCount} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>Загрузка проектов...</div>
                </td>
              </tr>
            ) : projects.length === 0 ? (
              <tr>
                <td colSpan={colCount} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>
                    {errorMessage || 'Проекты не найдены. Попробуйте изменить параметры поиска или фильтрации.'}
                  </div>
                </td>
              </tr>
            ) : (
              projects.map((project) => (
                <tr
                  key={project.id}
                  className={`${styles.tableBodyRow} ${styles.clickableRow}`}
                  onClick={() =>
                    navigate(`/projects/${project.id}/documents`, {
                      state: { projectName: project.name },
                    })
                  }
                >
                  <td className={styles.td}>
                    <Link
                      to={`/projects/${project.id}/documents`}
                      state={{ projectName: project.name }}
                      className={styles.projectLink}
                      onClick={(e) => e.stopPropagation()}
                    >
                      {project.name}
                    </Link>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectAddress}>{project.objectName}</span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectWorkType}>{project.workType}</span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectResponsible}>{project.responsibleName}</span>
                  </td>
                  <td className={styles.td}>
                    <span className={styles.projectDate}>{project.createdAt}</span>
                  </td>
                  {!isViewer && (
                    <td
                      className={styles.tdActions}
                      onClick={(e) => e.stopPropagation()}
                    >
                      <div className={styles.rowActions}>
                        {!project.isArchived && (
                          <button
                            type="button"
                            className={styles.rowActionButton}
                            onClick={() => openEditDialog(project)}
                          >
                            Изменить
                          </button>
                        )}
                        <button
                          type="button"
                          className={styles.rowActionButton}
                          onClick={() => void handleToggleArchive(project)}
                        >
                          {project.isArchived ? 'Восстановить' : 'В архив'}
                        </button>
                        {isOrgAdmin && (project.documentsCount ?? 0) === 0 && (
                          <button
                            type="button"
                            className={`${styles.rowActionButton} ${styles.rowActionDanger}`}
                            onClick={() => setPendingDeleteProject(project)}
                          >
                            Удалить
                          </button>
                        )}
                      </div>
                    </td>
                  )}
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>

      {total > pageSize && (
        <nav className={styles.paginationRow} aria-label="Страницы списка проектов">
          <span className={styles.paginationInfo}>
            Страница {page} из {Math.max(1, Math.ceil(total / pageSize))} · всего {total}
          </span>
          <div className={styles.paginationControls}>
            <button
              type="button"
              className={styles.paginationButton}
              disabled={page <= 1 || loading}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
            >
              Назад
            </button>
            <button
              type="button"
              className={styles.paginationButton}
              disabled={page >= Math.ceil(total / pageSize) || loading}
              onClick={() => setPage((p) => p + 1)}
            >
              Далее
            </button>
          </div>
        </nav>
      )}

      {/* Модальное окно редактирования проекта (ТЗ п. 5.2) */}
      <dialog
        ref={editDialogRef}
        className={styles.modalDialog}
        aria-labelledby={`${formId}-edit-title`}
        onClose={() => {
          if (!savingEdit) setEditingProject(null);
        }}
      >
        <h2 id={`${formId}-edit-title`} className={styles.dialogTitle}>
          Редактирование проекта
        </h2>
        {editError && (
          <div role="alert" className={styles.actionError}>
            {editError}
          </div>
        )}
        <form onSubmit={handleSaveEdit} className={styles.dialogForm}>
          <div className={styles.dialogField}>
            <label htmlFor={`${formId}-name`} className={styles.dialogLabel}>
              Название проекта *
            </label>
            <input
              id={`${formId}-name`}
              type="text"
              required
              maxLength={200}
              className={styles.dialogInput}
              value={editName}
              onChange={(e) => setEditName(e.target.value)}
            />
          </div>

          <div className={styles.dialogField}>
            <label htmlFor={`${formId}-obj`} className={styles.dialogLabel}>
              Наименование объекта *
            </label>
            <input
              id={`${formId}-obj`}
              type="text"
              required
              maxLength={300}
              className={styles.dialogInput}
              value={editObjectName}
              onChange={(e) => setEditObjectName(e.target.value)}
            />
          </div>

          <div className={styles.dialogField}>
            <label htmlFor={`${formId}-addr`} className={styles.dialogLabel}>
              Адрес объекта
            </label>
            <input
              id={`${formId}-addr`}
              type="text"
              maxLength={400}
              className={styles.dialogInput}
              value={editAddress}
              onChange={(e) => setEditAddress(e.target.value)}
            />
          </div>

          <div className={styles.dialogFieldRow}>
            <div className={styles.dialogField}>
              <label htmlFor={`${formId}-wt`} className={styles.dialogLabel}>
                Вид работ
              </label>
              <select
                id={`${formId}-wt`}
                className={styles.select}
                value={editWorkType}
                onChange={(e) => setEditWorkType(e.target.value)}
              >
                {EDIT_WORK_TYPES.map((code) => (
                  <option key={code} value={code}>
                    {WORK_TYPE_LABELS[code]}
                  </option>
                ))}
              </select>
            </div>

            <div className={styles.dialogField}>
              <label htmlFor={`${formId}-ok`} className={styles.dialogLabel}>
                Тип объекта
              </label>
              <select
                id={`${formId}-ok`}
                className={styles.select}
                value={editObjectKind}
                onChange={(e) => setEditObjectKind(e.target.value)}
              >
                {EDIT_OBJECT_KINDS.map((code) => (
                  <option key={code} value={code}>
                    {OBJECT_KIND_LABELS[code]}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <div className={styles.dialogField}>
            <label htmlFor={`${formId}-resp`} className={styles.dialogLabel}>
              Ответственный
            </label>
            <select
              id={`${formId}-resp`}
              className={styles.select}
              value={editResponsibleId}
              onChange={(e) => setEditResponsibleId(e.target.value)}
            >
              <option value="">Не назначен</option>
              {responsibleOptions.map((m) => (
                <option key={m.id} value={String(m.id)}>
                  {m.fullName}
                </option>
              ))}
            </select>
          </div>

          <div className={styles.dialogActions}>
            <button
              type="button"
              className={styles.paginationButton}
              disabled={savingEdit}
              onClick={() => setEditingProject(null)}
            >
              Отмена
            </button>
            <button
              type="submit"
              className={styles.createButton}
              disabled={savingEdit}
            >
              {savingEdit ? 'Сохранение...' : 'Сохранить'}
            </button>
          </div>
        </form>
      </dialog>

      {/* Модальное окно подтверждения удаления пустого проекта (OrgAdmin) */}
      <dialog
        ref={deleteDialogRef}
        className={styles.modalDialog}
        aria-labelledby={`${formId}-del-title`}
        onClose={() => {
          if (!deletingProject) setPendingDeleteProject(null);
        }}
      >
        <h2 id={`${formId}-del-title`} className={styles.dialogTitle}>
          Удалить проект?
        </h2>
        <p className={styles.dialogText}>
          Проект «{pendingDeleteProject?.name}» будет удалён без возможности восстановления.
        </p>
        <div className={styles.dialogActions}>
          <button
            type="button"
            autoFocus
            className={styles.paginationButton}
            disabled={deletingProject}
            onClick={() => setPendingDeleteProject(null)}
          >
            Отмена
          </button>
          <button
            type="button"
            className={`${styles.paginationButton} ${styles.rowActionDanger}`}
            disabled={deletingProject}
            onClick={() => void handleConfirmDelete()}
          >
            {deletingProject ? 'Удаление...' : 'Удалить'}
          </button>
        </div>
      </dialog>
    </div>
  );
};

export default ProjectsPage;
