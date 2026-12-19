import { lazy, Suspense } from 'react';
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

function DocumentRootRedirect() {
  const { id } = useParams<{ id: string }>();
  return <Navigate to={id ? `/documents/${id}/edit` : '/documents'} replace />;
}

export default function App() {
  return (
    <BrowserRouter>
      <Suspense fallback={null}>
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
            <Route path="/documents/:id/edit" element={<DocumentEditorPage />} />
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
    </BrowserRouter>
  );
}
