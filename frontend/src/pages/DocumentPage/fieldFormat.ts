// frontend/src/pages/DocumentPage/fieldFormat.ts
//
// Мелкие признаки формата поля манифеста. Вынесены из компонентов, чтобы
// не нарушать правило `react-refresh/only-export-components`.

import type { FormField } from '@/api';

/** Поле заполняется вложением: сервер помечает такие поля `format = "file"`. */
export function isFileField(field: FormField): boolean {
  return String(field.format ?? '').toLowerCase() === 'file';
}
