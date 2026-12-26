import React, { useEffect, useId, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  getDocumentKinds,
  uploadAdminSchemaVersion,
  type DocumentKindItem,
} from '@/api';
import styles from './NewSchemaPage.module.css';

const DEFAULT_KIND: DocumentKindItem = {
  code: 'explanatory-note',
  title: 'Пояснительная записка',
};
const CUSTOM_KIND_VALUE = '__custom__';

function currentLocalIsoDate(): string {
  const now = new Date();
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, '0');
  const d = String(now.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export const NewSchemaPage: React.FC = () => {
  const navigate = useNavigate();
  const todayIso = currentLocalIsoDate();

  const [code, setCode] = useState('');
  const [kinds, setKinds] = useState<DocumentKindItem[]>([DEFAULT_KIND]);
  const [selectedKind, setSelectedKind] = useState<string>(DEFAULT_KIND.code);
  const [customKind, setCustomKind] = useState('');
  const [customKindTitle, setCustomKindTitle] = useState('');
  const [effectiveFrom, setEffectiveFrom] = useState(todayIso);
  const [effectiveTo, setEffectiveTo] = useState('');
  const [isPublic, setIsPublic] = useState(true);
  const [isDefault, setIsDefault] = useState(false);
  const [rootSection, setRootSection] = useState('');
  const [showRootInput, setShowRootInput] = useState(false);

  const [file, setFile] = useState<File | null>(null);
  const [isDragOver, setIsDragOver] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const dragDepthRef = useRef(0);
  const codeId = useId();
  const kindId = useId();
  const customKindId = useId();
  const customKindTitleId = useId();
  const effFromId = useId();
  const effToId = useId();
  const rootId = useId();

  useEffect(() => {
    document.title = 'Добавление XML-схемы | Memorandum';
    let active = true;
    getDocumentKinds().then((res) => {
      if (!active || !res.ok || res.data.length === 0) return;
      const merged = res.data.some((k) => k.code === DEFAULT_KIND.code)
        ? res.data
        : [DEFAULT_KIND, ...res.data];
      setKinds(merged);
    });
    return () => {
      active = false;
    };
  }, []);

  const acceptFile = (picked: File | null) => {
    if (!picked) return;
    setError(null);
    if (!picked.name.toLowerCase().endsWith('.xsd')) {
      setError('Поддерживаются только файлы схем в формате .xsd');
      return;
    }
    setFile(picked);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (!code.trim()) {
      setError('Укажите номер версии схемы (например, 01.08)');
      return;
    }
    if (!effectiveFrom) {
      setError('Укажите дату начала действия');
      return;
    }
    if (effectiveTo && effectiveTo < effectiveFrom) {
      setError('Дата окончания действия не может быть раньше даты начала действия');
      return;
    }
    if (selectedKind === CUSTOM_KIND_VALUE && !customKind.trim()) {
      setError('Укажите код вида документа (латиницей, например, estimate-note)');
      return;
    }
    if (!file) {
      setError('Выберите XSD-файл схемы');
      return;
    }

    const resolvedKind =
      selectedKind === CUSTOM_KIND_VALUE ? customKind.trim() : selectedKind;
    const resolvedKindTitle =
      selectedKind === CUSTOM_KIND_VALUE
        ? customKindTitle.trim() || undefined
        : kinds.find((k) => k.code === selectedKind)?.title;

    setSubmitting(true);
    const res = await uploadAdminSchemaVersion({
      xsd: file,
      code: code.trim(),
      title: `Редакция ${code.trim()}`,
      effectiveFrom,
      effectiveTo: effectiveTo || undefined,
      isPublic,
      isDefault,
      kind: resolvedKind,
      kindTitle: resolvedKindTitle,
      rootSection: rootSection.trim() || undefined,
    });
    setSubmitting(false);

    if (!res.ok) {
      if (res.code === 'SCHEMA_MULTIPLE_ROOTS') {
        setShowRootInput(true);
      }
      setError(res.error);
      return;
    }

    navigate('/admin?tab=schemas');
  };

  return (
    <div className={styles.container}>
      <h1 className={styles.title}>Добавление XML-схемы</h1>

      <div className={styles.card}>
        <form onSubmit={handleSubmit} className={styles.form} noValidate>
          {error && (
            <div role="alert" className={styles.errorBanner}>
              {error}
            </div>
          )}

          <div className={styles.dateGrid}>
            <div className={styles.field}>
              <label htmlFor={codeId} className={styles.label}>
                Номер версии
              </label>
              <input
                id={codeId}
                type="text"
                className={styles.input}
                placeholder="01.08"
                value={code}
                onChange={(e) => setCode(e.target.value)}
              />
            </div>

            <div className={styles.field}>
              <label htmlFor={kindId} className={styles.label}>
                Вид документа
              </label>
              <select
                id={kindId}
                className={styles.select}
                value={selectedKind}
                onChange={(e) => setSelectedKind(e.target.value)}
              >
                {kinds.map((k) => (
                  <option key={k.code} value={k.code}>
                    {k.title}
                  </option>
                ))}
                <option value={CUSTOM_KIND_VALUE}>Другой вид документа...</option>
              </select>
            </div>
          </div>

          {selectedKind === CUSTOM_KIND_VALUE && (
            <div className={styles.dateGrid}>
              <div className={styles.field}>
                <label htmlFor={customKindId} className={styles.label}>
                  Код вида (латиницей)
                </label>
                <input
                  id={customKindId}
                  type="text"
                  className={styles.input}
                  placeholder="estimate-note"
                  value={customKind}
                  onChange={(e) => setCustomKind(e.target.value)}
                />
              </div>

              <div className={styles.field}>
                <label htmlFor={customKindTitleId} className={styles.label}>
                  Название вида документа
                </label>
                <input
                  id={customKindTitleId}
                  type="text"
                  className={styles.input}
                  placeholder="Пояснительная записка к смете"
                  value={customKindTitle}
                  onChange={(e) => setCustomKindTitle(e.target.value)}
                />
              </div>
            </div>
          )}

          <div className={styles.dateGrid}>
            <div className={styles.field}>
              <label htmlFor={effFromId} className={styles.label}>
                Дата начала действия
              </label>
              <input
                id={effFromId}
                type="date"
                className={styles.input}
                value={effectiveFrom}
                onChange={(e) => setEffectiveFrom(e.target.value)}
              />
            </div>

            <div className={styles.field}>
              <label htmlFor={effToId} className={styles.label}>
                Дата окончания действия (необязательно)
              </label>
              <input
                id={effToId}
                type="date"
                className={styles.input}
                value={effectiveTo}
                onChange={(e) => setEffectiveTo(e.target.value)}
              />
            </div>
          </div>

          <div className={styles.visibilityRow}>
            <span className={styles.label}>Доступность:</span>
            <div className={styles.segmented} role="radiogroup" aria-label="Доступность схемы">
              <button
                type="button"
                role="radio"
                aria-checked={!isPublic}
                className={`${styles.segButton} ${!isPublic ? styles.segButtonActive : ''}`}
                onClick={() => setIsPublic(false)}
              >
                Приватно
              </button>
              <button
                type="button"
                role="radio"
                aria-checked={isPublic}
                className={`${styles.segButton} ${isPublic ? styles.segButtonActive : ''}`}
                onClick={() => setIsPublic(true)}
              >
                Для всех пользователей
              </button>
            </div>

            <label className={styles.checkboxLabel}>
              <input
                type="checkbox"
                checked={isDefault}
                onChange={(e) => setIsDefault(e.target.checked)}
              />
              <span>Назначить версией по умолчанию</span>
            </label>
          </div>

          {showRootInput && (
            <div className={styles.field}>
              <label htmlFor={rootId} className={styles.label}>
                Корневой элемент схемы (rootSection)
              </label>
              <input
                id={rootId}
                type="text"
                className={styles.input}
                placeholder="Например, ExplanatoryNote"
                value={rootSection}
                onChange={(e) => setRootSection(e.target.value)}
              />
            </div>
          )}

          {/* Зона перетаскивания XSD (Figma Page 15) */}
          <div
            className={`${styles.dropZone} ${isDragOver ? styles.dropZoneActive : ''}`}
            onDragEnter={(e) => {
              e.preventDefault();
              dragDepthRef.current += 1;
              setIsDragOver(true);
            }}
            onDragOver={(e) => {
              e.preventDefault();
              setIsDragOver(true);
            }}
            onDragLeave={() => {
              dragDepthRef.current = Math.max(0, dragDepthRef.current - 1);
              if (dragDepthRef.current === 0) setIsDragOver(false);
            }}
            onDrop={(e) => {
              e.preventDefault();
              dragDepthRef.current = 0;
              setIsDragOver(false);
              acceptFile(e.dataTransfer.files?.[0] ?? null);
            }}
          >
            <input
              ref={fileInputRef}
              type="file"
              accept=".xsd"
              aria-label="Выберите XSD-файл схемы"
              className={styles.hiddenInput}
              onChange={(e) => {
                acceptFile(e.target.files?.[0] ?? null);
                e.target.value = '';
              }}
            />

            <p className={styles.dropTitle}>
              {file
                ? `Выбран файл: ${file.name} (${(file.size / 1024).toFixed(1)} КБ)`
                : 'Выберите XSD-файл на компьютере или перетащите в это окно'}
            </p>

            <button
              type="button"
              className={styles.primaryPillButton}
              onClick={() => fileInputRef.current?.click()}
            >
              {file ? 'Выбрать другой файл' : 'Выбрать файл'}
            </button>
          </div>

          <div className={styles.footerActions}>
            <Link to="/admin?tab=schemas" className={styles.secondaryPillButton}>
              Отмена
            </Link>
            <button
              type="submit"
              className={styles.primaryPillButton}
              disabled={submitting}
            >
              {submitting ? 'Сохранение...' : 'Сохранить'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

export default NewSchemaPage;
