import { Component, lazy, Suspense, type ErrorInfo, type ReactNode } from 'react';
import { BrowserRouter, Routes, Route, Navigate, useParams } from 'react-router-dom';
import { AppLayout } from '@/components/layout/AppLayout/AppLayout';
import { AuthLayout } from '@/components/layout/AuthLayout/AuthLayout';
import { DashboardLayout } from '@/components/layout/DashboardLayout/DashboardLayout';
import { HomePage } from '@/pages/HomePage/HomePage';

const LoginPage = lazy(() => import('@/pages/LoginPage/LoginPage'));
const RegisterPage = lazy(() => import('@/pages/RegisterPage/RegisterPage'));
const ForgotPasswordPage = lazy(() => import('@/pages/ForgotPasswordPage/ForgotPasswordPage'));
const ResetPasswordPage = lazy(() => import('@/pages/ResetPasswordPage/ResetPasswordPage'));
const ProjectsPage = lazy(() => import('@/pages/ProjectsPage/ProjectsPage'));
const NewProjectPage = lazy(() => import('@/pages/NewProjectPage/NewProjectPage'));
const DocumentsPage = lazy(() => import('@/pages/DocumentsPage/DocumentsPage'));
const NewDocumentPage = lazy(() => import('@/pages/NewDocumentPage/NewDocumentPage'));
const ImportDocumentPage = lazy(() => import('@/pages/ImportDocumentPage/ImportDocumentPage'));
const DocumentEditorPage = lazy(() => import('@/pages/DocumentEditorPage/DocumentEditorPage'));
const DocumentCheckPage = lazy(() => import('@/pages/DocumentCheckPage/DocumentCheckPage'));
const DocumentPreviewPage = lazy(() => import('@/pages/DocumentPreviewPage/DocumentPreviewPage'));
const DocumentVersionsPage = lazy(() => import('@/pages/DocumentVersionsPage/DocumentVersionsPage'));
const OrganizationPage = lazy(() => import('@/pages/OrganizationPage/OrganizationPage'));
const AdminPage = lazy(() => import('@/pages/AdminPage/AdminPage'));
const NewSchemaPage = lazy(() => import('@/pages/NewSchemaPage/NewSchemaPage'));

class AppErrorBoundary extends Component<
  { children: ReactNode },
  { hasError: boolean }
> {
  state = { hasError: false };

  static getDerivedStateFromError(): { hasError: boolean } {
    return { hasError: true };
  }

  componentDidCatch(_error: Error, _info: ErrorInfo): void {
    // Предотвращаем падение всего дерева React в белый экран при сбое отдельной страницы.
  }

  render() {
    if (this.state.hasError) {
      return (
        <main className="app-error-boundary" role="alert">
          <div className="app-error-boundary-card">
            <h1 className="app-error-boundary-title">Произошла ошибка интерфейса</h1>
            <p className="app-error-boundary-text">
              Попробуйте обновить страницу. Несохранённые изменения редактора восстановлены в
              резервной копии браузера.
            </p>
            <button
              type="button"
              className="app-error-boundary-button"
              onClick={() => window.location.reload()}
            >
              Обновить страницу
            </button>
          </div>
        </main>
      );
    }
    return this.props.children;
  }
}

function DocumentRootRedirect() {
  const { id } = useParams<{ id: string }>();
  return <Navigate to={id ? `/documents/${id}/edit` : '/documents'} replace />;
}

function KeyedDocumentEditorRoute() {
  const { id } = useParams<{ id: string }>();
  return <DocumentEditorPage key={id ?? 'new'} />;
}

export default function App() {
  return (
    <BrowserRouter>
      <AppErrorBoundary>
        <Suspense
          fallback={
            <div className="app-route-loading" role="status" aria-live="polite">
              Загрузка...
            </div>
          }
        >
          <Routes>
            {/* Главная страница с хейдером по макету Figma */}
            <Route element={<AppLayout />}>
              <Route path="/" element={<HomePage />} />
            </Route>

            {/* Экраны авторизации и восстановления доступа (split-макет без хедера) */}
            <Route element={<AuthLayout />}>
              <Route path="/login" element={<LoginPage />} />
              <Route path="/register" element={<RegisterPage />} />
              <Route path="/forgot-password" element={<ForgotPasswordPage />} />
              <Route path="/reset-password" element={<ResetPasswordPage />} />
              <Route path="/change-password" element={<ResetPasswordPage />} />
              <Route path="/change-password/:userId" element={<ResetPasswordPage />} />
            </Route>

            {/* Рабочая область с левым сайдбаром (макет Figma) */}
            <Route element={<DashboardLayout />}>
              <Route path="/projects" element={<ProjectsPage />} />
              <Route path="/projects/new" element={<NewProjectPage />} />
              <Route path="/documents" element={<DocumentsPage />} />
              <Route path="/projects/:projectId/documents" element={<DocumentsPage />} />
              <Route path="/projects/:projectId/documents/new" element={<NewDocumentPage />} />
              <Route path="/projects/:projectId/documents/import" element={<ImportDocumentPage />} />

              {/* Полный жизненный цикл документа по макетам Figma */}
              <Route path="/documents/:id" element={<DocumentRootRedirect />} />
              <Route path="/documents/:id/edit" element={<KeyedDocumentEditorRoute />} />
              <Route path="/documents/:id/check" element={<DocumentCheckPage />} />
              <Route path="/documents/:id/preview" element={<DocumentPreviewPage />} />
              <Route path="/documents/:id/versions" element={<DocumentVersionsPage />} />

              <Route path="/organization" element={<OrganizationPage />} />
              <Route path="/admin" element={<AdminPage />} />
              <Route path="/admin/schemas/new" element={<NewSchemaPage />} />
            </Route>

            {/* Фоллбек для любых других путей */}
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </Suspense>
      </AppErrorBoundary>
    </BrowserRouter>
  );
}
