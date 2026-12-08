import { useEffect, useState } from 'react';
import { getProjectById } from '@/api';

/**
 * Форматирование даты изменения по макету Figma:
 * сегодня -> «Сегодня, HH:MM», в остальные дни -> «DD.MM.YYYY».
 */
export function formatDocumentDate(isoDate: string): string {
  const date = new Date(isoDate);
  if (Number.isNaN(date.getTime())) return '—';

  const now = new Date();
  const isSameDay =
    date.getFullYear() === now.getFullYear() &&
    date.getMonth() === now.getMonth() &&
    date.getDate() === now.getDate();

  if (isSameDay) {
    const hours = String(date.getHours()).padStart(2, '0');
    const minutes = String(date.getMinutes()).padStart(2, '0');
    return `Сегодня, ${hours}:${minutes}`;
  }

  const day = String(date.getDate()).padStart(2, '0');
  const month = String(date.getMonth() + 1).padStart(2, '0');
  return `${day}.${month}.${date.getFullYear()}`;
}

/** Полная дата и время: для карточки, версий и истории проверок. */
export function formatDateTime(isoDate: string): string {
  const date = new Date(isoDate);
  if (Number.isNaN(date.getTime())) return '—';

  return date.toLocaleString('ru-RU', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

/**
 * Название проекта для хлебных крошек («Проекты / Название»):
 * берётся переданное имя, иначе GET /api/v1/projects/{id}.
 */
export function useProjectTitle(projectId: number | undefined, initialName?: string): string {
  const [projectTitle, setProjectTitle] = useState<string>(
    initialName || (projectId ? `Проект №${projectId}` : '')
  );

  useEffect(() => {
    if (initialName) {
      setProjectTitle(initialName);
    }
  }, [initialName]);

  useEffect(() => {
    if (!projectId || Number.isNaN(projectId)) return;

    let isMounted = true;
    getProjectById(projectId).then((res) => {
      if (isMounted && res.ok && res.data.name) {
        setProjectTitle(res.data.name);
      }
    });

    return () => {
      isMounted = false;
    };
  }, [projectId]);

  return projectTitle;
}
