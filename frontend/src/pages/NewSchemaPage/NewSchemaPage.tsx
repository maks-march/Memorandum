import React, { useEffect, useId, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { uploadAdminSchemaVersion } from '@/api';
import styles from './NewSchemaPage.module.css';

export const NewSchemaPage: React.FC = () => {
  const navigate = useNavigate();
  const todayIso = new Date().toISOString().slice(0, 10);

  const [code, setCode] = useState('');
  const [publishedAt, setPublishedAt] = useState(todayIso);
  const [effectiveFrom, setEffectiveFrom] = useState(todayIso);
  const [isPublic, setIsPublic] = useState(false);
  const [rootSection, setRootSection] = useState('');
  const [showRootInput, setShowRootInput] = useState(false);

  const [file, setFile] = useState<File | null>(null);
  const [isDragOver, setIsDragOver] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const codeId = useId();
  const pubDateId = useId();
  const effDateId = useId();
  const rootId = useId();

  useEffect(() => {
    document.title = 'Добавление XML-схемы | Memorandum';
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
    if (!file) {
      setError('Выберите XSD-файл схемы');
      return;
    }

    setSubmitting(true);
    const res = await uploadAdminSchemaVersion({
      xsd: file,
      code: code.trim(),
      title: `Редакция ${code.trim()}`,
      effectiveFrom,
      publishedAt: publishedAt || undefined,
      isPublic,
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

          <div className={styles.dateGrid}>
            <div className={styles.field}>
              <label htmlFor={pubDateId} className={styles.label}>
                Дата публикации
              </label>
              <input
                id={pubDateId}
                type="date"
                className={styles.input}
                value={publishedAt}
                onChange={(e) => setPublishedAt(e.target.value)}
              />
            </div>

            <div className={styles.field}>
              <label htmlFor={effDateId} className={styles.label}>
                Дата начала действия
              </label>
              <input
                id={effDateId}
                type="date"
                className={styles.input}
                value={effectiveFrom}
                onChange={(e) => setEffectiveFrom(e.target.value)}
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
            onDragOver={(e) => {
              e.preventDefault();
              setIsDragOver(true);
            }}
            onDragLeave={() => setIsDragOver(false)}
            onDrop={(e) => {
              e.preventDefault();
              setIsDragOver(false);
              acceptFile(e.dataTransfer.files?.[0] ?? null);
            }}
          >
            <input
              ref={fileInputRef}
              type="file"
              accept=".xsd"
              className={styles.hiddenInput}
              onChange={(e) => {
                acceptFile(e.target.files?.[0] ?? null);
                e.target.value = '';
              }}
            />

            <p className={styles.dropTitle}>
              {file
                ? `Выбран файл: ${file.name} (${(file.size / 1024).toFixed(1)} КБ)`
                : 'Выберите XSD-файлы на компьютере или перетащите в это окно'}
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
