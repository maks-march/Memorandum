// frontend/src/pages/DocumentPage/documentView.ts
//
// Как показывать документ, схема которого не описана списком разделов записки.
//
// Каталог поля из XSD — это либо 10–40 полей у небольшой схемы, либо ~2000 у
// схемы Минстроя. Поэтому вид представления выбирается по объёму каталога:
// карточки (форма, как в макете), список или таблица. Раздел у таких схем один,
// и «десять разделов пояснительной записки» здесь не при чём — название раздела
// берётся из его кода, а не из подсказок ПЗ.

import type { FormField, FormManifest } from '@/api';

/** Порог, после которого форма превращается в список: карточки уже не читаются. */
export const FORM_FIELD_LIMIT = 80;

export type DocumentViewMode = 'form' | 'list' | 'table';

export const VIEW_MODE_LABELS: Record<DocumentViewMode, string> = {
  form: 'Карточки',
  list: 'Список',
  table: 'Таблица',
};

export type ViewCapabilities = {
  /** Сколько полей в каталоге: по нему предлагается представление по умолчанию. */
  total: number;
  /** Есть ли настоящие разделы (не меньше двух): тогда работает оглавление. */
  multiSection: boolean;
};

/** Что можно включить для этого каталога. */
export function viewCapabilities(manifest: FormManifest | null): ViewCapabilities {
  const fields = manifest?.fields ?? [];
  const sections = new Set(fields.map((field) => field.section));
  const declared = manifest?.sections?.length ?? 0;

  return {
    total: fields.length,
    multiSection: sections.size > 1 || declared > 1,
  };
}

/** Представление по умолчанию: маленький каталог — карточки, большой — список. */
export function defaultViewMode(manifest: FormManifest | null): DocumentViewMode {
  const capabilities = viewCapabilities(manifest);

  if (!capabilities.multiSection && capabilities.total > FORM_FIELD_LIMIT) return 'list';

  return 'form';
}

/** Можно ли показать режим для этого каталога. */
export function isViewModeAvailable(mode: DocumentViewMode, manifest: FormManifest | null): boolean {
  const capabilities = viewCapabilities(manifest);

  // Таблица имеет смысл только для одного раздела: у нескольких она повторяет список.
  if (mode === 'table' && capabilities.multiSection) return false;

  // Оглавление и карточки разделов есть только когда разделов несколько.
  if (mode === 'form' && !capabilities.multiSection && capabilities.total > 400) return false;

  return true;
}

/** Группы полей внутри раздела: группа из манифеста, иначе одна общая. */
export function groupFields(fields: FormField[]): [string, FormField[]][] {
  const groups = new Map<string, FormField[]>();

  for (const field of fields) {
    const key = field.group ?? '';
    const list = groups.get(key);

    if (list) list.push(field);
    else groups.set(key, [field]);
  }

  return [...groups.entries()];
}

/** Название раздела: подпись манифеста, иначе код в читаемом виде. */
export function sectionLabel(
  code: string,
  manifest: FormManifest | null,
  titles: Map<string, string>
): string {
  const declared = manifest?.sections?.find((section) => section.code === code)?.title;

  return declared ?? titles.get(code) ?? code;
}

/** Вид поля по-русски: показывается в списке и таблице. */
export const FIELD_KIND_LABELS: Record<string, string> = {
  String: 'Строка',
  Text: 'Текст',
  Number: 'Число',
  Date: 'Дата',
  Boolean: 'Да / нет',
  Reference: 'Справочник',
  Table: 'Таблица',
};

/** Значение для показа: массивы и объекты — коротко, пустое — прочерк. */
export function displayValue(value: unknown): string {
  if (value === undefined || value === null || value === '') return '—';

  if (Array.isArray(value)) {
    return value.length === 0 ? '—' : `${value.length} строк`;
  }

  if (typeof value === 'object') return '—';

  if (typeof value === 'boolean') return value ? 'Да' : 'Нет';

  return String(value);
}
