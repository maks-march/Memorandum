// frontend/src/lib/format.ts
//
// Общие форматтеры для экранов, которым не нужны «Сегодня, HH:MM» из
// documentHelpers (админка, предпросмотр, выгрузка).

/** Дата без времени: 01.07.2026. Пустое или битое значение — прочерк. */
export function formatDate(value: string | null | undefined): string {
  if (!value) return '—';

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';

  return date.toLocaleDateString('ru-RU', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

/** Размер файла в человеческом виде: 12,4 КБ. */
export function formatBytes(size: number): string {
  if (!Number.isFinite(size) || size < 0) return '—';
  if (size < 1024) return `${size} Б`;
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1).replace('.', ',')} КБ`;
  return `${(size / (1024 * 1024)).toFixed(2).replace('.', ',')} МБ`;
}
