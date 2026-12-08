// frontend/src/components/ui/Ui.tsx
//
// Общие элементы экранов: скелетон загрузки, сообщение об ошибке, пустое
// состояние, поля с подписью и сообщением, кнопки и окно подтверждения.
// Один вид на весь интерфейс — экраны не рисуют свои варианты.

import React, { useEffect, useId } from 'react';
import clsx from 'clsx';
import type { DocumentStatusCode } from '@/api';
import { DOCUMENT_STATUS_LABELS } from '@/api';
import type { Failure } from '@/lib/errors';
import styles from './ui.module.css';

/** Скелетон загрузки: заголовок и несколько блоков. */
export const LoadingSkeleton: React.FC<{ blocks?: number }> = ({ blocks = 3 }) => (
  <div aria-busy="true" aria-live="polite">
    <span className={clsx(styles.skeleton, styles.skeletonTitle)} />
    {Array.from({ length: blocks }, (_, index) => (
      <span key={index} className={clsx(styles.skeleton, styles.skeletonCard)} />
    ))}
    <span className={styles.visuallyHidden}>Загрузка данных</span>
  </div>
);

/** Скелетон строки таблицы. */
export const SkeletonLine: React.FC = () => (
  <span className={clsx(styles.skeleton, styles.skeletonLine)} aria-hidden="true" />
);

type AlertProps = {
  /** Текст ошибки уже переведён в человеческий вид. */
  message: string;
  title?: string;
  hint?: string;
  actionLabel?: string;
  onAction?: () => void;
};

/** Ошибка. role=alert — экранный диктор прочитает сразу. */
export const ErrorAlert: React.FC<AlertProps> = ({ message, title, hint, actionLabel, onAction }) => (
  <div className={clsx(styles.alert, styles.alertError)} role="alert">
    <div>
      {title && <span className={styles.alertTitle}>{title}</span>}
      <span>{message}</span>
      {hint && <span className={styles.alertHint}>{hint}</span>}
    </div>
    {actionLabel && onAction && (
      <button type="button" className={styles.alertAction} onClick={onAction}>
        {actionLabel}
      </button>
    )}
  </div>
);

/** Подтверждение успеха: «Сохранено». */
export const SuccessAlert: React.FC<{ message: string; hint?: string }> = ({ message, hint }) => (
  <div className={clsx(styles.alert, styles.alertSuccess)} role="status">
    <div>
      <span>{message}</span>
      {hint && <span className={styles.alertHint}>{hint}</span>}
    </div>
  </div>
);

/** Пояснение: чего-то ещё нет, но это не ошибка. */
export const InfoAlert: React.FC<{ message: string; hint?: string }> = ({ message, hint }) => (
  <div className={clsx(styles.alert, styles.alertInfo)}>
    <div>
      <span>{message}</span>
      {hint && <span className={styles.alertHint}>{hint}</span>}
    </div>
  </div>
);

/** Пусто: данных нет и это нормально. */
export const EmptyState: React.FC<{ title: string; hint?: string }> = ({ title, hint }) => (
  <div className={styles.emptyState}>
    <span className={styles.emptyTitle}>{title}</span>
    {hint && <span>{hint}</span>}
  </div>
);

/** Бейдж статуса документа. */
export const StatusBadge: React.FC<{ status: DocumentStatusCode }> = ({ status }) => {
  const className =
    status === 'verified'
      ? styles.badgeVerified
      : status === 'has_errors'
        ? styles.badgeHasErrors
        : status === 'archived'
          ? styles.badgeArchived
          : styles.badgeDraft;

  return <span className={clsx(styles.badge, className)}>{DOCUMENT_STATUS_LABELS[status]}</span>;
};

type FieldProps = {
  label: string;
  required?: boolean;
  hint?: string;
  error?: string;
  children: (id: string) => React.ReactNode;
};

/** Поле формы: подпись, элемент с общим id и сообщение об ошибке этого поля. */
export const Field: React.FC<FieldProps> = ({ label, required, hint, error, children }) => {
  const id = useId();

  return (
    <div className={styles.field}>
      <label className={styles.fieldLabel} htmlFor={id}>
        {label}
        {required && <span className={styles.required}>*</span>}
      </label>
      {children(id)}
      {hint && !error && <span className={styles.fieldHint}>{hint}</span>}
      {error && <span className={styles.fieldError}>{error}</span>}
    </div>
  );
};

type ButtonProps = React.ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: 'primary' | 'secondary' | 'danger' | 'ghost';
};

export const Button: React.FC<ButtonProps> = ({ variant = 'primary', className, ...rest }) => (
  <button
    type="button"
    className={clsx(styles.button, styles[variant], className)}
    {...rest}
  />
);

type ConfirmDialogProps = {
  open: boolean;
  title: string;
  text: string;
  confirmLabel: string;
  variant?: 'primary' | 'danger';
  busy?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
};

/** Подтверждение действия: удаление, восстановление версии, архивация. */
export const ConfirmDialog: React.FC<ConfirmDialogProps> = ({
  open,
  title,
  text,
  confirmLabel,
  variant = 'primary',
  busy = false,
  onConfirm,
  onCancel,
}) => {
  useEffect(() => {
    if (!open) return;

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onCancel();
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [open, onCancel]);

  if (!open) return null;

  return (
    <div className={styles.overlay} role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onCancel()}>
      <div className={styles.modal} role="dialog" aria-modal="true" aria-label={title}>
        <h2 className={styles.modalTitle}>{title}</h2>
        <p className={styles.modalText}>{text}</p>
        <div className={styles.modalActions}>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Отмена
          </Button>
          <Button
            variant={variant === 'danger' ? 'danger' : 'primary'}
            onClick={onConfirm}
            disabled={busy}
            autoFocus
          >
            {busy ? 'Выполняется…' : confirmLabel}
          </Button>
        </div>
      </div>
    </div>
  );
};

/**
 * Ошибка экрана с учётом действия: 401 — предложить войти, 500 — показать traceId.
 * Экраны передают сюда failure из useFailure().
 */
export const FailureAlert: React.FC<{
  failure: Failure;
  onLogin: () => void;
  onRetry?: () => void;
}> = ({ failure, onLogin, onRetry }) => {
  if (failure.action === 'login') {
    return (
      <ErrorAlert
        title="Сессия истекла"
        message="Войдите заново, чтобы продолжить работу."
        actionLabel="На страницу входа"
        onAction={onLogin}
      />
    );
  }

  const hint =
    failure.action === 'server'
      ? failure.traceId
        ? `Идентификатор запроса: ${failure.traceId}`
        : 'Повторите запрос позже; если повторяется — сообщите администратору.'
      : undefined;

  return (
    <ErrorAlert
      message={failure.message}
      hint={hint}
      actionLabel={onRetry ? 'Повторить' : undefined}
      onAction={onRetry}
    />
  );
};
