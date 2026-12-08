// frontend/src/lib/errors.ts
//
// Одна таблица ошибок на весь интерфейс. Сервер отвечает ProblemDetails;
// api.ts уже переводит его в { error, status, code, traceId, fieldErrors }.
// Экраны не придумывают тексты заново — они берут готовое действие и текст.

import { useCallback, useState } from 'react';
import type { ApiResult } from '@/api';

/** Что делать экрану после неуспеха: увести на вход, показать текст или подсветить поля. */
export type FailureAction = 'login' | 'forbidden' | 'notFound' | 'conflict' | 'fields' | 'server' | 'none';

export type Failure = {
  /** Текст для пользователя: из detail/title сервера или по коду ответа. */
  message: string;
  status?: number;
  code?: string;
  action: FailureAction;
  /** Идентификатор запроса: показывается для 500, чтобы найти его в логах. */
  traceId?: string;
  fieldErrors?: Record<string, string[]>;
};

/** Разбор неуспешного ответа в то, что видит человек. */
export function toFailure(result: Extract<ApiResult<unknown>, { ok: false }>): Failure {
  const { status, code, traceId, fieldErrors, error } = result;

  switch (status) {
    case 401:
      return { message: 'Сессия истекла — нужно войти заново', status, code, action: 'login' };
    case 403:
      return { message: 'Роль не позволяет выполнить это действие', status, code, action: 'forbidden' };
    case 404:
      // Чужой объект отвечает 404 намеренно: существование данных не подтверждаем.
      return { message: error || 'Не найдено', status, code, action: 'notFound' };
    case 409:
    case 412:
    case 422:
      return { message: error, status, code, action: 'conflict' };
    case 400:
      return fieldErrors
        ? { message: error, status, code, action: 'fields', fieldErrors }
        : { message: error, status, code, action: 'none' };
    default:
      return {
        message: status && status >= 500 ? 'Ошибка сервера' : error,
        status,
        code,
        traceId,
        action: status && status >= 500 ? 'server' : 'none',
      };
  }
}

/** Текст ошибки по полю формы; undefined — поле в порядке. */
export function fieldErrorOf(failure: Failure | null, field: string): string | undefined {
  return failure?.fieldErrors?.[field]?.[0];
}

/** Состояние «сохранено в …» для подписи под формой. */
export function formatSavedAt(date: Date): string {
  return date.toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
}

/**
 * Хранилище текущей ошибки экрана. Экраны вызывают fail(result) на неуспехе
 * и clear() перед новой попыткой.
 */
export function useFailure() {
  const [failure, setFailure] = useState<Failure | null>(null);

  const fail = useCallback((result: Extract<ApiResult<unknown>, { ok: false }>) => {
    setFailure(toFailure(result));
  }, []);

  const clear = useCallback(() => setFailure(null), []);

  return { failure, fail, clear, fieldError: (field: string) => fieldErrorOf(failure, field) };
}
