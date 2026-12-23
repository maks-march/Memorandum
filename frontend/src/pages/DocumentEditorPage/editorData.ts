import type { FormField, FormSection } from '@/api';

export type SectionValues = Record<string, unknown>;

export interface FieldGroupBucket {
  groupName: string | null;
  fields: FormField[];
}

export function parseSectionJson(dataJson: string | null | undefined): SectionValues {
  if (!dataJson) return {};
  try {
    const parsed = JSON.parse(dataJson) as unknown;
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      return parsed as SectionValues;
    }
    return {};
  } catch {
    return {};
  }
}

/**
 * Ключ для сохранения в Section.dataJson: снимает префикс раздела
 * (`explanatorynote.` или `ExplanatoryNote/`), чтобы совпадать с DocumentFields на сервере.
 */
export function storageFieldKey(sectionCode: string, fieldId: string): string {
  const lowerSection = sectionCode.toLowerCase();
  const lowerField = fieldId.toLowerCase();

  if (lowerField.startsWith(`${lowerSection}.`)) {
    return fieldId.slice(sectionCode.length + 1);
  }
  if (lowerField.startsWith(`${lowerSection}/`)) {
    return fieldId.slice(sectionCode.length + 1);
  }
  const slashIdx = fieldId.lastIndexOf('/');
  if (slashIdx >= 0 && slashIdx < fieldId.length - 1) {
    return fieldId.slice(slashIdx + 1);
  }
  return fieldId;
}

function tryNestedPath(data: SectionValues, path: string): { found: boolean; value: unknown } {
  const segments = path.split('.');
  let current: unknown = data;

  for (const seg of segments) {
    if (current && typeof current === 'object' && !Array.isArray(current)) {
      const rec = current as Record<string, unknown>;
      if (!(seg in rec)) return { found: false, value: undefined };
      current = rec[seg];
      continue;
    }
    return { found: false, value: undefined };
  }
  return { found: true, value: current };
}

export function readFieldValue(
  values: SectionValues,
  sectionCode: string,
  fieldId: string
): unknown {
  const candidates = new Set<string>([
    storageFieldKey(sectionCode, fieldId),
    fieldId,
  ]);

  const dotIdx = fieldId.lastIndexOf('.');
  if (dotIdx > 0 && dotIdx < fieldId.length - 1) {
    candidates.add(fieldId.slice(dotIdx + 1));
  }

  for (const key of candidates) {
    if (key in values) return values[key];
    if (key.includes('.')) {
      const nested = tryNestedPath(values, key);
      if (nested.found) return nested.value;
    }
  }
  return undefined;
}

function setNestedValue(
  source: SectionValues,
  segments: string[],
  nextValue: unknown
): SectionValues {
  const [head, ...rest] = segments;
  if (!head) return source;
  if (rest.length === 0) {
    const next: SectionValues = { ...source };
    if (nextValue === undefined) {
      delete next[head];
    } else {
      next[head] = nextValue;
    }
    return next;
  }

  const existing = source[head];
  const childObj: SectionValues =
    existing && typeof existing === 'object' && !Array.isArray(existing)
      ? (existing as SectionValues)
      : {};
  const updatedChild = setNestedValue(childObj, rest, nextValue);
  const next: SectionValues = { ...source };
  if (Object.keys(updatedChild).length === 0) {
    delete next[head];
  } else {
    next[head] = updatedChild;
  }
  return next;
}

export function writeFieldValue(
  values: SectionValues,
  sectionCode: string,
  fieldId: string,
  nextValue: unknown
): SectionValues {
  const key = storageFieldKey(sectionCode, fieldId);
  let next: SectionValues = { ...values };

  // Удаляем устаревшие плоские и вложенные дубликаты (в т.ч. после XML-импорта),
  // чтобы отредактированное значение не перекрывалось старым ключом.
  if (fieldId !== key) {
    if (fieldId in next) {
      delete next[fieldId];
    }
    if (fieldId.includes('.')) {
      next = setNestedValue(next, fieldId.split('.'), undefined);
    }
  }
  if (key.includes('.') && key in next) {
    delete next[key];
  }

  const isEmpty =
    nextValue === '' ||
    nextValue === null ||
    nextValue === undefined ||
    (Array.isArray(nextValue) && nextValue.length === 0);

  // Серверный DocumentFields.TryGet разбивает путь по '.', поэтому вложенные ключи
  // (например ObjectInfo.ObjectName) пишем как вложенные объекты JSON.
  if (key.includes('.')) {
    next = setNestedValue(next, key.split('.'), isEmpty ? undefined : nextValue);
  } else if (isEmpty) {
    delete next[key];
  } else {
    next[key] = nextValue;
  }

  return next;
}

export function isValueFilled(value: unknown): boolean {
  if (value === null || value === undefined) return false;
  if (typeof value === 'string') return value.trim().length > 0;
  if (typeof value === 'boolean') return true;
  if (typeof value === 'number') return !Number.isNaN(value);
  if (Array.isArray(value)) return value.length > 0;
  if (typeof value === 'object') return Object.keys(value as Record<string, unknown>).length > 0;
  return false;
}

export function isSectionComplete(section: FormSection, values: SectionValues): boolean {
  if (section.fields.length === 0) return false;
  const requiredFields = section.fields.filter((f) => f.required);
  if (requiredFields.length > 0) {
    return requiredFields.every((f) =>
      isValueFilled(readFieldValue(values, section.code, f.fieldId))
    );
  }
  return section.fields.some((f) =>
    isValueFilled(readFieldValue(values, section.code, f.fieldId))
  );
}

export function groupSectionFields(fields: FormField[]): FieldGroupBucket[] {
  const buckets: FieldGroupBucket[] = [];
  const byName = new Map<string | null, FieldGroupBucket>();

  const sorted = [...fields].sort((a, b) => a.sortOrder - b.sortOrder);
  for (const field of sorted) {
    const groupName = field.group?.trim() || null;
    let bucket = byName.get(groupName);
    if (!bucket) {
      bucket = { groupName, fields: [] };
      byName.set(groupName, bucket);
      buckets.push(bucket);
    }
    bucket.fields.push(field);
  }
  return buckets;
}

export function isAttachmentField(field: FormField): boolean {
  if (field.format?.toLowerCase() === 'file') return true;
  const haystack = `${field.fieldId} ${field.xmlPath} ${field.label}`.toLowerCase();
  return (
    haystack.includes('filename') ||
    haystack.includes('attachment') ||
    haystack.includes('файл документа') ||
    haystack.includes('файл фрагмента')
  );
}
