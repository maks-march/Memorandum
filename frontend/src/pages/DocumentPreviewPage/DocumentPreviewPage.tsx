import React, { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import {
  generateAndDownloadXml,
  getDocumentDetails,
  getDocumentPreviewHtml,
  type DocumentDetails,
} from '@/api';
import { useDashboardUser } from '@/components/layout/DashboardLayout/DashboardLayout';
import styles from './DocumentPreviewPage.module.css';

function localizeFallbackPreviewHtml(rawHtml: string): string {
  // Локализуем только fallback-шаблон (XSLT Минстроя уже на русском, его не трогаем, чтобы не портить пользовательский текст)
  if (!/статус\s+(has_errors|verified|draft|archived)/i.test(rawHtml)) {
    return rawHtml;
  }
  return rawHtml
    .replace(/статус\s+has_errors/gi, 'статус: с ошибками')
    .replace(/статус\s+verified/gi, 'статус: проверен')
    .replace(/статус\s+draft/gi, 'статус: черновик')
    .replace(/статус\s+archived/gi, 'статус: архивирован')
    .replace(/>Construction</g, '>Строительство<')
    .replace(/>Reconstruction</g, '>Реконструкция<')
    .replace(/>MajorRepair</g, '>Капитальный ремонт<')
    .replace(/>CapitalRepair</g, '>Капитальный ремонт<')
    .replace(/>Demolition</g, '>Снос<')
    .replace(/>NonIndustrial</g, '>Непроизводственный<')
    .replace(/>Industrial</g, '>Производственный<')
    .replace(/>Linear</g, '>Линейный<')
    .replace(/>Customer</g, '>Застройщик / Заказчик<')
    .replace(/>Designer</g, '>Генеральный проектировщик<')
    .replace(/>Gip</g, '>ГИП<')
    .replace(/>Gap</g, '>ГАП<')
    .replace(/>Nrs</g, '>Специалист НРС<')
    .replace(/>Surveyor</g, '>Инженерные изыскания<')
    .replace(/>Contractor</g, '>Подрядчик<')
    .replace(/>Organization</g, '>Юридическое лицо<')
    .replace(/>Entrepreneur</g, '>ИП<')
    .replace(/>Individual</g, '>Физическое лицо<')
    .replace(/>Foreign</g, '>Иностранная организация<');
}

export const DocumentPreviewPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const user = useDashboardUser();
  const documentId = Number(id);
  const isViewer = Boolean(user && user.role !== 'OrgAdmin' && user.role !== 'Editor');

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [html, setHtml] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [downloading, setDownloading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    document.title = 'Предпросмотр документа | Memorandum';
  }, []);

  useEffect(() => {
    let active = true;
    if (!Number.isInteger(documentId) || documentId <= 0) {
      setError('Некорректный идентификатор документа');
      setLoading(false);
      return;
    }

    (async () => {
      setLoading(true);
      setError(null);

      const detailsRes = await getDocumentDetails(documentId);
      if (!active) return;

      if (!detailsRes.ok) {
        setError(detailsRes.error);
        setLoading(false);
        return;
      }

      setDetails(detailsRes.data);

      const previewRes = await getDocumentPreviewHtml(documentId);
      if (!active) return;

      if (previewRes.ok) {
        setHtml(localizeFallbackPreviewHtml(previewRes.data));
      } else {
        setError(previewRes.error);
      }
      setLoading(false);
    })();

    return () => {
      active = false;
    };
  }, [documentId]);

  const handleDownloadXml = async () => {
    if (!details) return;
    setDownloading(true);
    setError(null);
    const safeName = `${details.document.title || 'zapiska'}.xml`.replace(/[\\/:*?"<>|]+/g, '_');
    const res = await generateAndDownloadXml(documentId, safeName, {
      skipBuild: isViewer || Boolean(details.projectIsArchived),
    });
    setDownloading(false);
    if (!res.ok) {
      setError(res.error);
    }
  };

  const doc = details?.document;
  const projectDocsUrl = doc ? `/projects/${doc.projectId}/documents` : '/documents';

  return (
    <div className={styles.container}>
      <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
        <Link to="/projects" className={styles.breadcrumbLink}>
          Проекты
        </Link>
        <span aria-hidden="true">/</span>
        <Link
          to={projectDocsUrl}
          state={doc ? { projectName: doc.projectName } : undefined}
          className={styles.breadcrumbLink}
        >
          {doc?.projectName || (loading ? 'Загрузка...' : 'Проект')}
        </Link>
        <span aria-hidden="true">/</span>
        <Link to={`/documents/${documentId}/edit`} className={styles.breadcrumbLink}>
          {doc?.title || (loading ? '...' : `Документ #${documentId}`)}
        </Link>
      </nav>

      <div className={styles.headerRow}>
        <h1 className={styles.title}>Предпросмотр документа</h1>
        <button
          type="button"
          className={styles.primaryPillButton}
          onClick={() => void handleDownloadXml()}
          disabled={loading || downloading || !details?.canDownloadXml}
          title={
            details && !details.canDownloadXml
              ? 'Скачивание XML доступно после успешной проверки документа без ошибок'
              : undefined
          }
        >
          {downloading ? 'Подготовка...' : 'Скачать XML'}
        </button>
      </div>

      {error && (
        <div role="alert" className={styles.errorBanner}>
          {error}
        </div>
      )}

      <div className={styles.previewSheet}>
        {loading ? (
          <div className={styles.placeholder}>Формирование предпросмотра...</div>
        ) : html ? (
          <iframe
            title={`Предпросмотр: ${doc?.title || 'документ'}`}
            className={styles.iframe}
            sandbox=""
            srcDoc={html}
          />
        ) : (
          <div className={styles.placeholder}>
            Предпросмотр недоступен. Заполните поля документа в редакторе и попробуйте снова.
          </div>
        )}
      </div>
    </div>
  );
};

export default DocumentPreviewPage;
