// frontend/src/pages/ProjectsPage/ProjectsPage.tsx
import React, { useEffect, useMemo, useState } from 'react';
import { Link, NavLink, useNavigate } from 'react-router-dom';
import { getProjects, type ProjectItem } from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import styles from './ProjectsPage.module.css';

/**
 * Страница «Проекты» (строго по макетам Figma: «Проекты», «Поиск», «Фильтрация»):
 * - Таблица проектов организации
 * - Живой поиск по названию/адресу
 * - Фильтрация по виду работ и типу объекта
 * - Кнопка «+ Новый проект»
 */
export const ProjectsPage: React.FC = () => {
  const navigate = useNavigate();
  const currentUser = useDashboardUser();
  const isViewer = Boolean(currentUser && currentUser.role === 'Viewer' && !currentUser.isServiceAdmin);
  const [projects, setProjects] = useState<ProjectItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  // Фильтры
  const [searchQuery, setSearchQuery] = useState('');
  const [workTypeFilter, setWorkTypeFilter] = useState('all');
  const [responsibleFilter, setResponsibleFilter] = useState('all');

  useEffect(() => {
    document.title = 'Проекты | Memorandum';
  }, []);

  // Запрос проектов через API бэкенда с параметром поиска ?q=...
  useEffect(() => {
    let isMounted = true;
    const timeoutId = setTimeout(() => {
      getProjects({ q: searchQuery }).then(({ items, error }) => {
        if (isMounted) {
          setProjects(items);
          setErrorMessage(error || null);
          setLoading(false);
        }
      });
    }, 120);

    return () => {
      isMounted = false;
      clearTimeout(timeoutId);
    };
  }, [searchQuery]);

  // Динамические опции ответственных из загруженных проектов
  const responsibleOptions = useMemo(() => {
    const unique = new Set<string>();
    projects.forEach((p) => {
      if (p.responsibleName && p.responsibleName !== 'Не назначен') {
        unique.add(p.responsibleName);
      }
    });
    return Array.from(unique).sort((a, b) => a.localeCompare(b, 'ru'));
  }, [projects]);

  // Фильтрация по виду работ и ответственному
  const filteredProjects = useMemo(() => {
    return projects.filter((p) => {
      if (workTypeFilter !== 'all' && p.workType !== workTypeFilter) return false;
      if (responsibleFilter !== 'all' && p.responsibleName !== responsibleFilter) return false;
      return true;
    });
  }, [projects, workTypeFilter, responsibleFilter]);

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
      <div className={styles.toolbar}>
        {/* Поиск */}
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
            type="text"
            className={styles.searchInput}
            placeholder="Поиск..."
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>

        {/* Выпадающий список «Вид работ» */}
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

        {/* Выпадающий список «Ответственный» */}
        <select
          className={styles.select}
          value={responsibleFilter}
          onChange={(e) => setResponsibleFilter(e.target.value)}
          aria-label="Фильтр по ответственному"
        >
          <option value="all">Ответственный</option>
          {responsibleOptions.map((name) => (
            <option key={name} value={name}>
              {name}
            </option>
          ))}
        </select>
      </div>

      {/* Таблица проектов */}
      <div className={styles.tableContainer}>
        <table className={styles.table}>
          <thead>
            <tr className={styles.tableHeadRow}>
              <th className={styles.th}>Проект</th>
              <th className={styles.th}>Объект</th>
              <th className={styles.th}>Вид работ</th>
              <th className={styles.th}>Ответственный</th>
              <th className={styles.th}>Создан</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={5} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>Загрузка проектов...</div>
                </td>
              </tr>
            ) : filteredProjects.length === 0 ? (
              <tr>
                <td colSpan={5} className={styles.emptyState}>
                  <div className={styles.emptyStateInner}>
                    {errorMessage || 'Проекты не найдены. Попробуйте изменить параметры поиска или фильтрации.'}
                  </div>
                </td>
              </tr>
            ) : (
              filteredProjects.map((project) => (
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
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
};

export default ProjectsPage;