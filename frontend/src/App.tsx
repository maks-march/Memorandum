import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { AppLayout } from '@/components/layout/AppLayout/AppLayout';
import { AuthLayout } from '@/components/layout/AuthLayout/AuthLayout';
import { DashboardLayout } from '@/components/layout/DashboardLayout/DashboardLayout';
import { HomePage } from '@/pages/HomePage/HomePage';
import { LoginPage } from '@/pages/LoginPage/LoginPage';
import { RegisterPage } from '@/pages/RegisterPage/RegisterPage';
import { ForgotPasswordPage } from '@/pages/ForgotPasswordPage/ForgotPasswordPage';
import { ResetPasswordPage } from '@/pages/ResetPasswordPage/ResetPasswordPage';
import { ProjectsPage } from '@/pages/ProjectsPage/ProjectsPage';
import { NewProjectPage } from '@/pages/NewProjectPage/NewProjectPage';
import { DocumentsPage } from '@/pages/DocumentsPage/DocumentsPage';
import { NewDocumentPage } from '@/pages/NewDocumentPage/NewDocumentPage';
import { DocumentPage } from '@/pages/DocumentPage/DocumentPage';
import { PreviewPage } from '@/pages/PreviewPage/PreviewPage';
import { ImportDocumentPage } from '@/pages/ImportDocumentPage/ImportDocumentPage';
import { OrganizationPage } from '@/pages/OrganizationPage/OrganizationPage';
import { AdminPage } from '@/pages/AdminPage/AdminPage';
import { AdminSchemasPage } from '@/pages/AdminSchemasPage/AdminSchemasPage';

export default function App() {
  return (
    <BrowserRouter>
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
        </Route>

        {/* Раздел проектов и документов с левым сайдбаром (макет Figma) */}
        <Route element={<DashboardLayout />}>
          <Route path="/projects" element={<ProjectsPage />} />
          <Route path="/projects/new" element={<NewProjectPage />} />
          <Route path="/documents" element={<DocumentsPage />} />
          <Route path="/documents/:id" element={<DocumentPage />} />
          {/* Предпросмотр — отдельный экран: отчёт открывается без обвязки карточки */}
          <Route path="/documents/:id/preview" element={<PreviewPage />} />
          <Route path="/projects/:projectId/documents" element={<DocumentsPage />} />
          <Route path="/projects/:projectId/documents/new" element={<NewDocumentPage />} />
          <Route path="/projects/:projectId/documents/import" element={<ImportDocumentPage />} />
          <Route path="/organization" element={<OrganizationPage />} />
          <Route path="/admin" element={<AdminPage />} />
          <Route path="/admin/schemas" element={<AdminSchemasPage />} />
          <Route path="/admin/schemas/new" element={<AdminSchemasPage />} />
          {/* Прямые адреса разделов админки: вкладка открывается через ?tab= */}
          <Route path="/admin/users" element={<Navigate to="/admin?tab=users" replace />} />
        </Route>

        {/* Фоллбек для любых других путей */}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
