// frontend/src/pages/DocumentPage/ChecksTab.tsx
//
// «Проверка документа» — макеты 5 и 6. Два состояния:
//   успех   — зелёный текст «Ошибок не обнаружено!» и кнопки «Скачать XML»,
//             «Предварительный просмотр»;
//   ошибки  — красный счётчик и таблица «Раздел / Поле / Ошибка / Действие»
//             с кнопкой «Перейти» к полю.
//
// Запуск проверки живёт в карточке (DocumentPage): ту же кнопку «Проверить»
// показывает редактор, и результат нужен сразу двум вкладкам — он подсвечивает
// поля и открывает выгрузку XML.

import React, { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import {
  CHECK_CODE_LABELS,
  CHECK_CONTOUR_LABELS,
  downloadXml,
  type CheckContour,
  type ValidationIssue,
  type ValidationResult,
} from '@/api';
import { Button, EmptyState, ErrorAlert, InfoAlert, LoadingSkeleton } from '@/components/ui/Ui';
import ui from '@/components/ui/ui.module.css';
import { formatDateTime } from '../DocumentsPage/documentHelpers';
import type { Failure } from '@/lib/errors';
import styles from './DocumentPage.module.css';

/** Подсказки для схемы ПЗ: у другого вида документа разделы приходят из манифеста. */
const SECTION_TITLE_HINTS: Record<string, string> = {
  root: 'Корневой элемент',
  object: 'Общие сведения об объекте',
  participants: 'Сведения об участниках подготовки проектной документации',
  specialists: 'Сведения о лицах, подписавших документацию',
  basis: 'Исходные данные и документы',
  tep: 'Основные технико-экономические показатели',
  composition: 'Состав проектной документации',
  normatives: 'Применяемые нормативные документы',
  surveys: 'Отчёты по инженерным изысканиям',
  climate: 'Климатическая и инженерно-геологическая характеристика',
  extra: 'Дополнительные сведения и разделы',
};

/** Подпись раздела: русское название из манифеста или код как есть. */
function sectionTitle(key: string, result: ValidationResult | null): string {
  return (
    result?.sections?.find((section) => section.code === key)?.title ??
    SECTION_TITLE_HINTS[key] ??
    CHECK_CONTOUR_LABELS[key as CheckContour] ??
    key
  );
}

type ChecksTabProps = {
  documentId: number;
  canWrite: boolean;
  canDownloadXml: boolean;
  result: ValidationResult | null;
  running: boolean;
  failure: Failure | null;
  onRun: () => void;
  onOpenField: (section: string | null, fieldId: string | null) => void;
};

export const ChecksTab: React.FC<ChecksTabProps> = ({
  documentId,
  canWrite,
  canDownloadXml,
  result,
  running,
  failure,
  onRun,
  onOpenField,
}) => {
  const navigate = useNavigate();
  const [notice, setNotice] = useState<string | null>(null);
  const [downloadFailure, setDownloadFailure] = useState<string | null>(null);
  const [downloading, setDownloading] = useState(false);

  useEffect(() => {
    if (!notice) return;
    const timeoutId = setTimeout(() => setNotice(null), 4000);
    return () => clearTimeout(timeoutId);
  }, [notice]);

  const handleDownload = async () => {
    setDownloading(true);
    setDownloadFailure(null);

    // Имя — запасное: сервер отдаёт своё (`ПЗ-{схема}-{id}-{хеш}.xml`) в заголовке.
    const response = await downloadXml(
      documentId,
      result?.schemaCode ? `ПЗ-${result.schemaCode}.xml` : 'документ.xml'
    );

    setDownloading(false);
    if (!response.ok) setDownloadFailure(response.error);
    else setNotice(`Файл ${response.data.fileName} сохранён`);
  };

  const issues = result?.issues ?? [];
  const errors = issues.filter((issue) => issue.severity === 'error');
  const warnings = issues.filter((issue) => issue.severity !== 'error');

  // Группировка по разделу: строка «Раздел» показывается один раз на группу.
  const grouped = new Map<string, ValidationIssue[]>();
  for (const issue of issues) {
    const key = issue.section || issue.contour || 'other';
    const list = grouped.get(key);
    if (list) list.push(issue);
    else grouped.set(key, [issue]);
  }

  return (
    <div className={styles.checkTab}>
      <div className={styles.checkHeader}>
        <h2 className={styles.checkTitle}>Проверка документа</h2>
        <Button
          variant="primary"
          onClick={onRun}
          disabled={!canWrite || running}
          title={!canWrite ? 'Документ в архиве: проверка недоступна' : undefined}
        >
          {running ? 'Проверяем…' : 'Проверить повторно'}
        </Button>
      </div>

      {failure && (
        <ErrorAlert
          message={failure.message}
          hint={
            failure.action === 'login'
              ? 'Войдите заново и повторите проверку.'
              : failure.action === 'notFound'
                ? 'Документ не найден или принадлежит другой организации.'
                : undefined
          }
        />
      )}

      {/* До первой проверки экран ничего не выдумывает: только объяснение. */}
      {!result && !failure && (running ? <LoadingSkeleton blocks={1} /> : (
        <EmptyState
          title="Проверка ещё не запускалась"
          hint="Проверка идёт в три контура: поля, правила домена и схема XSD."
        />
      ))}

      {result && result.ok && (
        <>
          <div className={styles.checkSuccessText}>
            <span className={styles.checkSuccessTitle}>Ошибок не обнаружено!</span>
            <span className={styles.checkSuccessHint}>
              Вы можете скачать XML файл по кнопке ниже.
            </span>
          </div>

          <div className={styles.checkActions}>
            <Button
              variant="primary"
              onClick={() => void handleDownload()}
              disabled={downloading || !canDownloadXml}
            >
              {downloading ? 'Скачиваем…' : 'Скачать XML'}
            </Button>
            <Button
              variant="secondary"
              onClick={() => navigate(`/documents/${documentId}/preview`)}
            >
              Предварительный просмотр
            </Button>
          </div>

          <span className={ui.fieldHint}>
            Проверено {formatDateTime(result.checkedAt)}
            {result.schemaCode ? ` · схема ${result.schemaCode}` : ''}
          </span>
        </>
      )}

      {result && !result.ok && (
        <>
          <div className={styles.checkErrorText}>
            <span className={styles.checkErrorTitle}>
              Обнаружено ошибок: {errors.length}.
            </span>
            <span className={styles.checkErrorHint}>
              Ознакомьтесь с ними в таблице ниже и исправьте, чтобы иметь возможность
              экспортировать XML файл.
            </span>
          </div>

          <div className={styles.checkTableCard}>
            <table className={styles.checkTable}>
              <thead>
                <tr>
                  <th>Раздел</th>
                  <th>Поле</th>
                  <th>Ошибка</th>
                  <th>Действие</th>
                </tr>
              </thead>
              <tbody>
                {[...grouped.entries()].flatMap(([key, list]) =>
                  list.map((issue, index) => {
                    const addressable = Boolean(issue.section && issue.fieldId);
                    const fieldName = issue.fieldId ?? issue.field ?? null;

                    return (
                      <tr key={`${key}-${issue.code}-${issue.xmlPath ?? index}`}>
                        <td className={styles.checkSectionCell}>
                          {index === 0 ? sectionTitle(key, result) : ''}
                        </td>
                        <td>
                          {fieldName ?? issue.xmlPath ?? '—'}
                        </td>
                        <td>{CHECK_CODE_LABELS[issue.code] ?? issue.message}</td>
                        <td>
                          {addressable ? (
                            <button
                              type="button"
                              className={styles.gotoButton}
                              onClick={() => onOpenField(issue.section ?? null, issue.fieldId ?? null)}
                            >
                              Перейти
                            </button>
                          ) : (
                            <span className={ui.fieldHint}>—</span>
                          )}
                        </td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        </>
      )}

      {downloadFailure && <ErrorAlert message={downloadFailure} />}
      {notice && <InfoAlert message={notice} />}

      {warnings.length > 0 && (
        <InfoAlert
          message={`Предупреждений: ${warnings.length}`}
          hint="Они не блокируют выгрузку XML, но стоит посмотреть: обычно это незаполненные необязательные поля."
        />
      )}

      {!canWrite && (
        <InfoAlert
          message="Документ в архиве"
          hint="Верните его из архива, чтобы запускать проверку заново."
        />
      )}
    </div>
  );
};

export default ChecksTab;
