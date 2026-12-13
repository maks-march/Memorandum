// frontend/src/pages/DocumentPage/XmlTab.tsx
//
// Вкладка «XML»: артефакт собирается только после успешной проверки.
// Блокировка двойная: canDownloadXml из карточки документа (сервер) и
// собственная проверка перед запросом — чтобы человек не ловил 409.
//
// Артефакт (POST /documents/{id}/xml) неизменяем: правка разделов снова
// делает документ черновиком, и старый файл перестаёт соответствовать данным.

import React, { useCallback, useEffect, useState } from 'react';
import clsx from 'clsx';
import { useNavigate } from 'react-router-dom';
import {
  downloadXml,
  getXmlArtifact,
  saveXmlArtifact,
  type DocumentDetails,
  type XmlArtifact,
} from '@/api';
import {
  Button,
  EmptyState,
  ErrorAlert,
  InfoAlert,
  LoadingSkeleton,
  SuccessAlert,
} from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import { toFailure, type Failure } from '@/lib/errors';
import styles from './DocumentPage.module.css';

type XmlTabProps = {
  details: DocumentDetails;
  canWrite: boolean;
  /** Колбэк после сборки: карточка обновляет canDownloadXml и статус. */
  onGenerated: (artifact: XmlArtifact) => void;
};

export const XmlTab: React.FC<XmlTabProps> = ({ details, canWrite, onGenerated }) => {
  const navigate = useNavigate();
  const documentId = details.document.id;
  const schemaCode = details.document.schemaCode;
  const allowed = details.canDownloadXml;

  const [artifact, setArtifact] = useState<XmlArtifact | null>(null);
  const [loading, setLoading] = useState(allowed);
  const [building, setBuilding] = useState(false);
  const [downloading, setDownloading] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const loadArtifact = useCallback(async () => {
    const response = await getXmlArtifact(documentId);
    if (response.ok) setArtifact(response.data);
    setLoading(false);
  }, [documentId]);

  useEffect(() => {
    if (!allowed) {
      setLoading(false);
      return;
    }

    setLoading(true);
    void loadArtifact();
  }, [allowed, loadArtifact]);

  const build = async () => {
    setBuilding(true);
    setFailure(null);
    setNotice(null);

    const response = await saveXmlArtifact(documentId);

    if (!response.ok) {
      setFailure(toFailure(response));
      setBuilding(false);
      return;
    }

    setArtifact(response.data);
    onGenerated(response.data);
    setNotice(`XML собран: ${response.data.fileName}`);
    setBuilding(false);
  };

  const download = async () => {
    setDownloading(true);
    setFailure(null);

    // Имя берём из артефакта: сервер подписывает файл по коду версии, а не по
    // названию документа. Хеш — чтобы скачался именно проверенный файл.
    const response = await downloadXml(
      documentId,
      artifact?.fileName || `${details.document.title}.xml`,
      artifact?.sha256
    );

    if (!response.ok) setFailure(toFailure(response));
    else setNotice(`Файл ${response.data.fileName} сохранён`);

    setDownloading(false);
  };

  if (loading) return <LoadingSkeleton blocks={2} />;

  // Документ не прошёл проверку: вкладка объясняет, что делать, а не молчит.
  if (!allowed) {
    return (
      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Выгрузка XML</h2>
        </div>

        <InfoAlert
          message="XML доступен только после успешной проверки"
          hint="Проверка должна пройти без ошибок: пока в документе есть замечания, файл не собирается — иначе в ЕЦПЭ уйдёт заведомо неверный комплект."
        />

        <div className={ui.buttonRow}>
          <Button variant="primary" onClick={() => navigate(`/documents/${documentId}?tab=checks`)}>
            Перейти к проверке
          </Button>
        </div>
      </div>
    );
  }

  return (
    <div className={styles.xmlTab}>
      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Выгрузка XML</h2>
          <div className={ui.buttonRow}>
            <Button
              variant={artifact ? 'secondary' : 'primary'}
              onClick={() => void build()}
              disabled={!canWrite || building}
              title={!canWrite ? 'Роль не позволяет собирать XML' : undefined}
            >
              {building ? 'Собираем…' : artifact ? 'Собрать заново' : 'Сформировать XML'}
            </Button>
            <Button
              variant="primary"
              onClick={() => void download()}
              disabled={!artifact || downloading}
            >
              {downloading ? 'Скачиваем…' : 'Скачать XML'}
            </Button>
          </div>
        </div>

        {failure && <ErrorAlert message={failure.message} hint={
          failure.action === 'conflict'
            ? 'Документ изменился или проверка устарела — запустите проверку заново.'
            : undefined
        } />}

        {notice && <SuccessAlert message={notice} />}

        {!canWrite && (
          <InfoAlert
            message="Роль не позволяет собирать XML"
            hint="Готовый файл можно скачать, если он уже сформирован."
          />
        )}

        {!artifact ? (
          <EmptyState
            title="XML ещё не собран"
            hint="Сборка выполняется по каталогу полей версии схемы; файл сохраняется вместе с контрольной суммой. Скачать его можно и со вкладки «Проверка»."
          />
        ) : (
          <>
            <dl className={ui.definition}>
              <dt className={ui.definitionTerm}>Файл</dt>
              <dd className={ui.definitionValue}>{artifact.fileName}</dd>

              <dt className={ui.definitionTerm}>Версия схемы</dt>
              <dd className={ui.definitionValue}>
                {artifact.schemaCode || schemaCode}
                <span className={ui.fieldHint}>
                  {' '}
                  — зафиксирована за документом при создании, менять её нельзя
                </span>
              </dd>

              <dt className={ui.definitionTerm}>Размер</dt>
              <dd className={ui.definitionValue}>{formatBytes(artifact.sizeBytes)}</dd>

              <dt className={ui.definitionTerm}>Собран</dt>
              <dd className={ui.definitionValue}>{formatDateTime(artifact.generatedAt)}</dd>

              <dt className={ui.definitionTerm}>Контрольная сумма</dt>
              <dd className={clsx(ui.definitionValue, styles.xmlHash)}>{artifact.sha256 || '—'}</dd>
            </dl>

            {artifact.content && (
              <details className={styles.xmlPreview}>
                <summary>Показать начало файла</summary>
                <pre className={styles.xmlSource}>{head(artifact.content, 60)}</pre>
              </details>
            )}

            <InfoAlert
              message="Файл собирается сервером"
              hint="Внешние сущности при разборе запрещены (XmlResolver = null, DtdProcessing = Prohibit) — подставить внешний DTD или файл с диска нельзя."
            />
          </>
        )}
      </div>

      <div className={ui.card}>
        <div className={ui.cardHeader}>
          <h2 className={ui.cardTitle}>Что попадёт в файл</h2>
        </div>

        <p className={ui.fieldHint}>
          Файл соответствует схеме {schemaCode} и собирается из разделов документа. Незаполненные
          необязательные поля пропускаются, обязательные — не дадут пройти проверку.
        </p>

        <div className={ui.buttonRow}>
          <Button variant="ghost" onClick={() => navigate(`/documents/${documentId}/preview`)}>
            Предварительный просмотр по XSL
          </Button>
        </div>
      </div>
    </div>
  );
};

/** Первые n строк файла: для проверки «это вообще тот документ». */
function head(content: string, lines: number): string {
  return content.split('\n').slice(0, lines).join('\n');
}

function formatBytes(size: number): string {
  if (size < 1024) return `${size} Б`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} КБ`;
  return `${(size / (1024 * 1024)).toFixed(2)} МБ`;
}

export default XmlTab;
