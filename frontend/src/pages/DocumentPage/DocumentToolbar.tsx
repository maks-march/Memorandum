// frontend/src/pages/DocumentPage/DocumentToolbar.tsx
//
// Панель над полями документа: поиск по каталогу, представление (карточки /
// список / таблица), фильтры и состояние автосохранения.
//
// Панель нужна потому, что каталог поля приходит из XSD и бывает любого размера:
// у схемы Минстроя ~2000 полей, и без поиска по подписи и пути в XML в форме
// ничего не найти. Варианты представления показываются только те, что имеют
// смысл для текущего каталога.

import React from 'react';
import clsx from 'clsx';
import { Button } from '@/components/ui/Ui';
import { formatSavedAt } from '@/lib/errors';
import {
  isViewModeAvailable,
  VIEW_MODE_LABELS,
  type DocumentViewMode,
  type ViewCapabilities,
} from './documentView';
import type { FormManifest } from '@/api';
import styles from './DocumentPage.module.css';

export type SaveState = 'idle' | 'pending' | 'saving' | 'saved' | 'error';

const VIEW_MODES: DocumentViewMode[] = ['form', 'list', 'table'];

const FILTERS: { code: 'all' | 'required' | 'empty'; label: string }[] = [
  { code: 'all', label: 'Все поля' },
  { code: 'required', label: 'Обязательные' },
  { code: 'empty', label: 'Незаполненные' },
];

type DocumentToolbarProps = {
  manifest: FormManifest | null;
  capabilities: ViewCapabilities;
  viewMode: DocumentViewMode;
  onViewMode: (mode: DocumentViewMode) => void;
  query: string;
  onQuery: (value: string) => void;
  filter: 'all' | 'required' | 'empty';
  onFilter: (filter: 'all' | 'required' | 'empty') => void;
  /** Сколько полей осталось после поиска и фильтра. */
  matched: number;
  saveState: SaveState;
  savedAt: Date | null;
  dirty: boolean;
  readOnly: boolean;
  checking?: boolean;
  onSave: () => void;
  onRunCheck?: () => void;
};

export const DocumentToolbar: React.FC<DocumentToolbarProps> = ({
  manifest,
  capabilities,
  viewMode,
  onViewMode,
  query,
  onQuery,
  filter,
  onFilter,
  matched,
  saveState,
  savedAt,
  dirty,
  readOnly,
  checking = false,
  onSave,
  onRunCheck,
}) => {
  const searchable = capabilities.total > 12;

  return (
    <div className={styles.toolbar}>
      <div className={styles.toolbarTop}>
        <div className={styles.toolbarSearch}>
          {searchable && (
            <input
              type="search"
              className={styles.searchInput}
              value={query}
              placeholder={
                capabilities.total > 200
                  ? `Поиск по ${capabilities.total} полям: подпись или путь в XML`
                  : 'Поиск по подписи или пути в XML'
              }
              aria-label="Поиск по полям документа"
              onChange={(event) => onQuery(event.target.value)}
            />
          )}

          <div className={styles.segmented} role="group" aria-label="Представление полей">
            {VIEW_MODES.filter((mode) => isViewModeAvailable(mode, manifest)).map((mode) => (
              <button
                key={mode}
                type="button"
                className={clsx(styles.segment, viewMode === mode && styles.segmentActive)}
                aria-pressed={viewMode === mode}
                onClick={() => onViewMode(mode)}
              >
                {VIEW_MODE_LABELS[mode]}
              </button>
            ))}
          </div>
        </div>

        <div className={styles.toolbarActions}>
          <span
            className={clsx(
              styles.saveState,
              saveState === 'error' && styles.saveStateError,
              saveState === 'saved' && styles.saveStateOk
            )}
            role="status"
          >
            {saveState === 'pending'
              ? 'Есть изменения…'
              : saveState === 'saving'
                ? 'Автосохранение…'
                : saveState === 'error'
                  ? 'Не сохранено'
                  : savedAt
                    ? `Автосохранено ${formatSavedAt(savedAt)}`
                    : 'Изменения сохраняются автоматически'}
          </span>

          <Button variant="secondary" onClick={onSave} disabled={readOnly || !dirty}>
            Сохранить
          </Button>
          {onRunCheck && (
            <Button variant="primary" onClick={onRunCheck} disabled={checking || readOnly}>
              {checking ? 'Проверяем…' : 'Проверить'}
            </Button>
          )}
        </div>
      </div>

      <div className={styles.toolbarFilters}>
        <div className={styles.chips} role="group" aria-label="Фильтр полей">
          {FILTERS.map((item) => (
            <button
              key={item.code}
              type="button"
              className={clsx(styles.chip, filter === item.code && styles.chipActive)}
              aria-pressed={filter === item.code}
              onClick={() => onFilter(item.code)}
            >
              {item.label}
            </button>
          ))}
        </div>

        <span className={styles.matchedCount}>
          {query.trim() || filter !== 'all'
            ? `Найдено: ${matched} из ${capabilities.total}`
            : `Полей в документе: ${capabilities.total}`}
        </span>
      </div>
    </div>
  );
};
