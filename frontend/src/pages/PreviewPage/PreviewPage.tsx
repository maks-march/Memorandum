// frontend/src/pages/PreviewPage/PreviewPage.tsx
//
// Предпросмотр документа (/documents/:id/preview): сервер отдаёт HTML,
// собранный официальным XSL из комплекта версии схемы, — мы его не рисуем сами,
// а показываем в изолированном iframe, чтобы стили отчёта не текли в интерфейс.

import React, { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  downloadXml,
  getDocumentDetails,
  getDocumentPreviewHtml,
  type DocumentDetails,
} from '@/api';
import {
  Button,
  EmptyState,
  ErrorAlert,
  InfoAlert,
  LoadingSkeleton,
  StatusBadge,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './PreviewPage.module.css';



export const PreviewPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const documentId = Number(id);

  const [details, setDetails] = useState<DocumentDetails | null>(null);
  const [html, setHtml] = useState<string | null>(null);

  const [loading, setLoading] = useState(true);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [downloading, setDownloading] = useState(false);
  const [downloadFailure, setDownloadFailure] = useState<string | null>(null);

  const handleDownload = async () => {
    setDownloading(true);
    setDownloadFailure(null);

    const response = await downloadXml(documentId, 'zapiska.xml');

    setDownloading(false);
    if (!response.ok) setDownloadFailure(response.error);
  };

  const load = useCallback(async () => {
    setLoading(true);
    setFailure(null);

    // Сначала карточка: нужны заголовок и статус, а 404 должен всплыть сразу.
    const card = await getDocumentDetails(documentId);

    if (!card.ok) {
      setFailure(toFailure(card));
      setDetails(null);
      setHtml(null);
      setLoading(false);
      return;
    }

    setDetails(card.data);

    const preview = await getDocumentPreviewHtml(documentId);

    if (preview.ok) setHtml(preview.data);
    else setFailure(toFailure(preview));

    setLoading(false);
  }, [documentId]);

  useEffect(() => {
    void load();
  }, [load]);

  const openInTab = () => {
    if (!html) return;

    // Просмотр в новой вкладке: тот же HTML, но без обвязки приложения.
    const blob = new Blob([html], { type: 'text/html;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    window.open(url, '_blank', 'noopener,noreferrer');
    // Ссылку освобождаем с задержкой: новая вкладка успевает её открыть.
    window.setTimeout(() => URL.revokeObjectURL(url), 60000);
  };

  if (loading) {
    return (
      <div className={styles.container}>
        <LoadingSkeleton blocks={2} />
      </div>
    );
  }

  const document = details?.document;

  return (
    <div className={styles.container}>
      <nav aria-label="Навигационная цепочка" className={styles.breadcrumb}>
        <Link to="/documents" className={styles.breadcrumbLink}>
          Документы
        </Link>
        <span aria-hidden="true">/</span>
        <Link to={`/documents/${documentId}`} className={styles.breadcrumbLink}>
          {document?.title ?? `Документ ${documentId}`}
        </Link>
        <span aria-hidden="true">/</span>
        <span>Предпросмотр</span>
      </nav>

      <div className={styles.headerRow}>
        <div>
          <h1 className={styles.title}>Предварительный просмотр</h1>
          <div className={styles.metaRow}>
            {document && <StatusBadge status={document.status} />}
            {document && (
              <span className={ui.fieldHint}>
                Схема {document.schemaCode} · HTML по официальному XSL версии схемы
              </span>
            )}
          </div>
        </div>

        <div className={styles.actions}>
          <Button
            variant="primary"
            onClick={() => void handleDownload()}
            disabled={downloading || !document?.status}
          >
            {downloading ? 'Скачиваем…' : 'Скачать XML'}
          </Button>
        </div>
      </div>

      {downloadFailure && <ErrorAlert message={downloadFailure} />}

      {failure && !html && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'notFound'
              ? 'Документ не найден или принадлежит другой организации.'
              : 'Предпросмотр строится из готового артефакта XML. Проверьте документ и сформируйте выгрузку на вкладке «XML».'
          }
          actionLabel={failure.action === 'notFound' ? undefined : 'Перейти к документу'}
          onAction={failure.action === 'notFound' ? undefined : () => navigate(`/documents/${documentId}`)}
        />
      )}

      {failure && html && (
        <InfoAlert message={failure.message} hint="Показан предыдущий успешный предпросмотр." />
      )}

      {!html && !failure && (
        <EmptyState
          title="Предпросмотр недоступен"
          hint="Для этой версии схемы нет XSL-шаблона или документ ещё не проходил выгрузку."
        />
      )}

      {html && (
        <div className={styles.frameWrap}>
          <iframe
            className={styles.frame}
            title={`Предпросмотр документа «${document?.title ?? documentId}»`}
            // sandbox без allow-same-origin: отчёт не получит доступ к сессии
            // и не сможет обратиться к API, даже если в XSL окажется скрипт.
            sandbox="allow-popups"
            srcDoc={html}
          />
        </div>
      )}

      {html && (
        <div className={styles.frameFooter}>
          <Button variant="ghost" onClick={() => void load()}>
            Обновить
          </Button>
          <Button variant="ghost" onClick={openInTab}>
            Открыть в новой вкладке
          </Button>
          <Button variant="ghost" onClick={() => navigate(`/documents/${documentId}`)}>
            Назад к документу
          </Button>
        </div>
      )}

      <InfoAlert
        message="Предпросмотр — не официальный документ"
        hint="Он показывает, как данные лягут в машиночитаемую форму. Юридическую силу имеет файл XML, выгруженный после успешной проверки."
      />
    </div>
  );
};

export default PreviewPage;
