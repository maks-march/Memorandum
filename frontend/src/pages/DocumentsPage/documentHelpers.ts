import { useEffect, useState } from 'react';
import { getProjectById, type DocumentStatus } from '@/api';

export const STATUS_LABELS: Record<DocumentStatus, string> = {
  draft: 'Черновик',
  verified: 'Проверен',
  has_errors: 'С ошибками',
  archived: 'Архивирован',
};

export const STATUS_SORT_ORDER: Record<DocumentStatus, number> = {
  has_errors: 0,
  draft: 1,
  verified: 2,
  archived: 3,
};

/**
 * Форматирование даты изменения документа по макету Figma:
 * сегодня -> «Сегодня, HH:MM», в остальные дни -> «DD.MM.YYYY».
 */
export function formatDocumentDate(isoDate: string): string {
  const date = new Date(isoDate);
  if (isNaN(date.getTime())) return '—';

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

/**
 * Загрузка названия и архивности проекта для хлебных крошек («Проекты / Название»)
 * и read-only блокировки документов в архивном проекте.
 */
export function useProjectInfo(
  projectId: number | undefined,
  initialName?: string
): { name: string; isArchived: boolean } {
  const [name, setName] = useState<string>(
    initialName || (projectId ? `Проект #${projectId}` : '')
  );
  const [isArchived, setIsArchived] = useState(false);

  useEffect(() => {
    if (initialName) {
      setName(initialName);
    }
  }, [initialName]);

  useEffect(() => {
    if (!projectId || !Number.isInteger(projectId) || projectId <= 0) {
      setIsArchived(false);
      return;
    }

    let isMounted = true;
    getProjectById(projectId).then((res) => {
      if (!isMounted) return;
      if (res.ok) {
        if (res.data.name) setName(res.data.name);
        setIsArchived(Boolean(res.data.isArchived));
      }
    });

    return () => {
      isMounted = false;
    };
  }, [projectId]);

  return { name, isArchived };
}

export function useProjectTitle(projectId: number | undefined, initialName?: string): string {
  return useProjectInfo(projectId, initialName).name;
}
