// frontend/src/components/layout/DashboardLayout/DashboardLayout.tsx
import React, { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import {
  clearCachedCsrfToken,
  clearCurrentUserCache,
  formatUserRoleLabel,
  getCurrentUser,
  logoutUser,
  setUnauthorizedHandler,
  updateCurrentUserProfile,
  type UserProfile,
} from '@/api';
import styles from './DashboardLayout.module.css';

const DashboardRefreshContext = createContext<() => Promise<void>>(async () => {});

/** Текущий авторизованный пользователь из контекста DashboardLayout без лишних запросов /me. */
export function useDashboardUser(): UserProfile | null {
  return useOutletContext<UserProfile | null>();
}

/** Принудительно обновить профиль пользователя (например, после переименования организации). */
export function useDashboardUserRefresh(): () => Promise<void> {
  return useContext(DashboardRefreshContext);
}

/**
 * Основной макет приложения с левым сайдбаром (1440px по Figma):
 * - Сайдбар слева: логотип `< Memorandum >`, меню «Проекты», «Документы», «Организация», «Администрирование»
 * - Декоративный шеврон `>` в фоне сайдбара строго по макету
 * - Профиль пользователя в подвале
 * - Адаптивная поддержка всех экранов (десктоп, планшет, мобильные)
 */
export const DashboardLayout: React.FC = () => {
  const [user, setUser] = useState<UserProfile | null>(null);
  const [authChecked, setAuthChecked] = useState(false);
  const [isLoggingOut, setIsLoggingOut] = useState(false);
  const [isMobileNavOpen, setIsMobileNavOpen] = useState(false);
  const [isMobileViewport, setIsMobileViewport] = useState(() =>
    typeof window !== 'undefined' && typeof window.matchMedia === 'function'
      ? window.matchMedia('(max-width: 900px)').matches
      : false
  );
  const [profileDialogOpen, setProfileDialogOpen] = useState(false);
  const [profileFullName, setProfileFullName] = useState('');
  const [profilePhone, setProfilePhone] = useState('');
  const [profileSaving, setProfileSaving] = useState(false);
  const [profileError, setProfileError] = useState<string | null>(null);
  const profileDialogRef = useRef<HTMLDialogElement | null>(null);
  const navigate = useNavigate();
  const { pathname, search } = useLocation();
  const locationRef = useRef(`${pathname}${search}`);
  locationRef.current = `${pathname}${search}`;

  const refreshUser = useCallback(async () => {
    const fresh = await getCurrentUser(true);
    if (fresh) setUser(fresh);
  }, []);

  useEffect(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    const mq = window.matchMedia('(max-width: 900px)');
    const handleChange = (e: MediaQueryListEvent) => setIsMobileViewport(e.matches);
    setIsMobileViewport(mq.matches);
    mq.addEventListener('change', handleChange);
    return () => mq.removeEventListener('change', handleChange);
  }, []);

  useEffect(() => {
    const dialog = profileDialogRef.current;
    if (!dialog) return;
    if (profileDialogOpen && !dialog.open) {
      dialog.showModal();
    } else if (!profileDialogOpen && dialog.open) {
      dialog.close();
    }
  }, [profileDialogOpen]);

  const openProfileDialog = () => {
    if (!user) return;
    setProfileFullName(user.fullName);
    setProfilePhone(user.phone ?? '');
    setProfileError(null);
    setProfileDialogOpen(true);
  };

  const handleProfileSave = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = profileFullName.trim();
    if (!trimmedName) {
      setProfileError('Укажите ФИО');
      return;
    }
    setProfileError(null);
    setProfileSaving(true);
    const res = await updateCurrentUserProfile({
      fullName: trimmedName,
      phone: profilePhone.trim() || null,
    });
    setProfileSaving(false);
    if (!res.ok) {
      setProfileError(res.error);
      return;
    }
    setUser(res.data);
    setProfileDialogOpen(false);
  };

  const isDocumentsRoute =
    pathname.startsWith('/documents') || /^\/projects\/[^/]+\/documents/.test(pathname);
  const isProjectsRoute = pathname.startsWith('/projects') && !isDocumentsRoute;
  const isAdminRoute = pathname.startsWith('/admin');
  const canSeeAdmin = Boolean(user?.isServiceAdmin);

  useEffect(() => {
    let redirected = false;
    setUnauthorizedHandler(() => {
      if (redirected) return;
      redirected = true;
      clearCurrentUserCache();
      clearCachedCsrfToken();
      navigate('/login', {
        replace: true,
        state: {
          from: locationRef.current,
          notice: 'Сессия истекла. Войдите снова.',
        },
      });
    });
    return () => {
      setUnauthorizedHandler(null);
    };
  }, [navigate]);

  useEffect(() => {
    let isMounted = true;
    getCurrentUser(true).then((u) => {
      if (!isMounted) return;
      if (!u) {
        navigate('/login', { replace: true, state: { from: locationRef.current } });
        return;
      }
      setUser(u);
      setAuthChecked(true);
    });
    return () => {
      isMounted = false;
    };
  }, [navigate]);

  // Защита маршрутов /admin* от пользователей без прав ServiceAdmin
  useEffect(() => {
    if (authChecked && user && isAdminRoute && !user.isServiceAdmin) {
      navigate('/projects', { replace: true });
    }
  }, [authChecked, isAdminRoute, navigate, user]);

  // Закрывать мобильную шторку при переходе по ссылке
  useEffect(() => {
    setIsMobileNavOpen(false);
  }, [pathname]);

  // Закрывать по кнопке Escape
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setIsMobileNavOpen(false);
    };
    if (isMobileNavOpen) {
      window.addEventListener('keydown', handleKeyDown);
    }
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isMobileNavOpen]);

  const handleLogout = async (e: React.MouseEvent) => {
    e.preventDefault();
    if (isLoggingOut) return;
    setIsLoggingOut(true);
    await logoutUser();
    setIsLoggingOut(false);
    navigate('/login', { replace: true });
  };

  if (!authChecked) return null;
  if (isAdminRoute && !canSeeAdmin) {
    return (
      <main role="alert" className={styles.accessDenied}>
        <div className={styles.accessDeniedCard}>
          <h1 className={styles.accessDeniedTitle}>Недостаточно прав</h1>
          <p className={styles.accessDeniedText}>
            Администрирование доступно только администратору сервиса.
          </p>
          <NavLink to="/projects" className={styles.accessDeniedLink}>
            Вернуться к проектам
          </NavLink>
        </div>
      </main>
    );
  }

  return (
    <div className={styles.layout}>
      {/* Мобильная верхняя панель (активна только на экранах <= 900px) */}
      <header className={styles.mobileHeader}>
        <button
          type="button"
          className={styles.hamburgerButton}
          onClick={() => setIsMobileNavOpen(!isMobileNavOpen)}
          aria-label={isMobileNavOpen ? 'Закрыть меню навигации' : 'Открыть меню навигации'}
          aria-expanded={isMobileNavOpen}
        >
          <svg
            width="22"
            height="22"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            strokeLinecap="round"
            strokeLinejoin="round"
            aria-hidden="true"
          >
            <line x1="3" y1="6" x2="21" y2="6" />
            <line x1="3" y1="12" x2="21" y2="12" />
            <line x1="3" y1="18" x2="21" y2="18" />
          </svg>
        </button>

        <NavLink
          to="/projects"
          className={styles.mobileLogo}
          onClick={() => setIsMobileNavOpen(false)}
        >
          <svg
            className={styles.logoBracketIcon}
            width="8"
            height="15"
            viewBox="0 0 10 18"
            fill="none"
            aria-hidden="true"
          >
            <path
              d="M8 2L2 9L8 16"
              stroke="#1C1C1E"
              strokeWidth="2.75"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
          <span className={styles.logoText}>Memorandum</span>
          <svg
            className={styles.logoBracketIcon}
            width="8"
            height="15"
            viewBox="0 0 10 18"
            fill="none"
            aria-hidden="true"
          >
            <path
              d="M2 2L8 9L2 16"
              stroke="#1C1C1E"
              strokeWidth="2.75"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
        </NavLink>

        <span className={styles.mobileUser}>{user ? user.fullName.split(' ')[0] : ''}</span>
      </header>

      {/* Затемнение фона при открытой мобильной шторке */}
      {isMobileNavOpen && (
        <div
          className={styles.mobileBackdrop}
          onClick={() => setIsMobileNavOpen(false)}
          aria-hidden="true"
        />
      )}

      {/* Левый сайдбар (десктопная панель / мобильная шторка) */}
      <aside
        className={`${styles.sidebar} ${isMobileNavOpen ? styles.sidebarOpen : ''}`}
        aria-label="Основная навигация"
        inert={isMobileViewport && !isMobileNavOpen ? true : undefined}
      >
        {/* Фоновый геометрический шеврон `>` строго по макету Figma */}
        <svg
          className={styles.chevronBg}
          viewBox="0 0 260 610"
          fill="none"
          xmlns="http://www.w3.org/2000/svg"
          aria-hidden="true"
        >
          <polygon
            points="0,10 260,270 260,350 0,610 0,430 120,310 0,190"
            fill="#ECECEE"
          />
        </svg>

        <div className={styles.sidebarHeader}>
          <NavLink
            to="/projects"
            className={styles.logo}
            onClick={() => setIsMobileNavOpen(false)}
          >
            <svg
              className={styles.logoBracketIcon}
              width="10"
              height="18"
              viewBox="0 0 10 18"
              fill="none"
              aria-hidden="true"
            >
              <path
                d="M8 2L2 9L8 16"
                stroke="#1C1C1E"
                strokeWidth="2.75"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
            </svg>
            <span className={styles.logoTextGroup}>
              <span className={styles.logoText}>Memorandum</span>
              {isAdminRoute && <span className={styles.logoSubtext}>admin</span>}
            </span>
            <svg
              className={styles.logoBracketIcon}
              width="10"
              height="18"
              viewBox="0 0 10 18"
              fill="none"
              aria-hidden="true"
            >
              <path
                d="M2 2L8 9L2 16"
                stroke="#1C1C1E"
                strokeWidth="2.75"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
            </svg>
          </NavLink>

          {/* Кнопка закрытия внутри шторки на мобильных экранах */}
          <button
            type="button"
            className={styles.closeDrawerButton}
            onClick={() => setIsMobileNavOpen(false)}
            aria-label="Закрыть меню"
          >
            <svg
              width="20"
              height="20"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <line x1="18" y1="6" x2="6" y2="18" />
              <line x1="6" y1="6" x2="18" y2="18" />
            </svg>
          </button>
        </div>

        {/* Навигационное меню */}
        <nav className={styles.nav} aria-label="Основное меню">
          <NavLink
            to="/projects"
            className={() =>
              `${styles.navItem} ${isProjectsRoute ? styles.navItemActive : ''}`
            }
            onClick={() => setIsMobileNavOpen(false)}
          >
            Проекты
          </NavLink>

          <NavLink
            to="/documents"
            className={() =>
              `${styles.navItem} ${isDocumentsRoute ? styles.navItemActive : ''}`
            }
            onClick={() => setIsMobileNavOpen(false)}
          >
            Документы
          </NavLink>

          <NavLink
            to="/organization"
            className={({ isActive }) =>
              `${styles.navItem} ${isActive ? styles.navItemActive : ''}`
            }
            onClick={() => setIsMobileNavOpen(false)}
          >
            Организация
          </NavLink>

          {canSeeAdmin && (
            <NavLink
              to="/admin"
              className={() =>
                `${styles.navItem} ${isAdminRoute ? styles.navItemActive : ''}`
              }
              onClick={() => setIsMobileNavOpen(false)}
            >
              Администрирование
            </NavLink>
          )}
        </nav>

        {/* Подвал сайдбара: «ФИО - Роль» и кнопка «Выйти» */}
        <div className={styles.sidebarFooter}>
          <button
            type="button"
            className={styles.userProfileButton}
            title={user?.email ? `${user.email} — открыть профиль` : 'Открыть профиль'}
            onClick={openProfileDialog}
          >
            {user ? `${user.fullName} - ${formatUserRoleLabel(user)}` : 'Пользователь'}
          </button>
          <button
            type="button"
            onClick={handleLogout}
            disabled={isLoggingOut}
            className={styles.logoutButton}
          >
            Выйти
          </button>
        </div>
      </aside>

      {/* Основная область контента */}
      <main className={styles.main}>
        <DashboardRefreshContext.Provider value={refreshUser}>
          <Outlet context={user} />
        </DashboardRefreshContext.Provider>
      </main>

      {/* Модальное окно редактирования профиля (PATCH /api/v1/me) */}
      <dialog
        ref={profileDialogRef}
        className={styles.profileDialog}
        aria-labelledby="user-profile-dialog-title"
        onClose={() => {
          if (!profileSaving) setProfileDialogOpen(false);
        }}
      >
        <form onSubmit={handleProfileSave} className={styles.profileForm} noValidate>
          <h2 id="user-profile-dialog-title" className={styles.profileDialogTitle}>
            Профиль пользователя
          </h2>
          {user?.email && <p className={styles.profileDialogEmail}>{user.email}</p>}

          {profileError && (
            <div role="alert" className={styles.profileError}>
              {profileError}
            </div>
          )}

          <div className={styles.profileField}>
            <label htmlFor="profile-fullname" className={styles.profileLabel}>
              ФИО
            </label>
            <input
              id="profile-fullname"
              type="text"
              autoComplete="name"
              className={styles.profileInput}
              value={profileFullName}
              onChange={(e) => setProfileFullName(e.target.value)}
              disabled={profileSaving}
            />
          </div>

          <div className={styles.profileField}>
            <label htmlFor="profile-phone" className={styles.profileLabel}>
              Телефон
            </label>
            <input
              id="profile-phone"
              type="tel"
              autoComplete="tel"
              className={styles.profileInput}
              placeholder="+7 (999) 123-45-67"
              value={profilePhone}
              onChange={(e) => setProfilePhone(e.target.value)}
              disabled={profileSaving}
            />
          </div>

          <div className={styles.profileActions}>
            <button
              type="button"
              className={styles.profileSecondaryButton}
              disabled={profileSaving}
              onClick={() => setProfileDialogOpen(false)}
            >
              Отмена
            </button>
            <button
              type="submit"
              className={styles.profilePrimaryButton}
              disabled={profileSaving}
            >
              {profileSaving ? 'Сохранение...' : 'Сохранить'}
            </button>
          </div>
        </form>
      </dialog>
    </div>
  );
};

export default DashboardLayout;