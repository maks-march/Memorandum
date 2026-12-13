// frontend/src/pages/DocumentPage/formData.ts
//
// Значения полей раздела живут в JSON-строке (DocumentSection.dataJson).
// Контракт содержимого нигде не описан, поэтому значение ищется по трём
// написаниям, как это делает DocumentFields в бэкенде:
//   полный путь «tep.area» → короткое имя «area» → вложенный путь «area».

export type SectionData = Record<string, unknown>;

/** Разбор dataJson: мусор и массивы в корне дают пустой объект, а не падение. */
export function parseSection(dataJson: string | null | undefined): SectionData {
  if (!dataJson) return {};

  try {
    const value = JSON.parse(dataJson) as unknown;
    return value && typeof value === 'object' && !Array.isArray(value)
      ? (value as SectionData)
      : {};
  } catch {
    return {};
  }
}

function tryPath(data: SectionData, path: string): { found: boolean; value: unknown } {
  const segments = path.split('.');
  let current: unknown = data;

  for (const segment of segments) {
    if (current && typeof current === 'object' && !Array.isArray(current)) {
      const record = current as Record<string, unknown>;
      if (!(segment in record)) return { found: false, value: undefined };
      current = record[segment];
      continue;
    }
    return { found: false, value: undefined };
  }

  return { found: true, value: current };
}

/** Значение поля по fieldId из манифеста. */
export function getFieldValue(data: SectionData, section: string, fieldId: string): unknown {
  const candidates = new Set<string>([fieldId]);

  const prefix = `${section}.`;
  if (fieldId.startsWith(prefix)) candidates.add(fieldId.slice(prefix.length));

  const dot = fieldId.lastIndexOf('.');
  if (dot > 0 && dot < fieldId.length - 1) {
    candidates.add(fieldId.slice(dot + 1)); // participants.developer.inn → inn
    const nestedStart = fieldId.indexOf('.', section.length + 1);
    if (nestedStart > 0) candidates.add(fieldId.slice(nestedStart + 1)); // → developer.inn
  }

  for (const path of candidates) {
    const { found, value } = tryPath(data, path);
    if (found) return value;
  }

  return undefined;
}

/** Короткий ключ, под которым значение ложится в раздел. */
export function shortKey(section: string, fieldId: string): string {
  const prefix = `${section}.`;
  return fieldId.startsWith(prefix) ? fieldId.slice(prefix.length) : fieldId;
}

/** Новое состояние раздела с изменённым полем. Пустое значение удаляет ключ. */
export function setFieldValue(
  data: SectionData,
  section: string,
  fieldId: string,
  value: unknown
): SectionData {
  const key = shortKey(section, fieldId);
  const next: SectionData = { ...data };

  if (value === undefined || value === null || value === '') {
    delete next[key];
    return next;
  }

  next[key] = value;
  return next;
}

export function asText(value: unknown): string {
  if (value === undefined || value === null) return '';
  if (typeof value === 'string') return value;
  if (typeof value === 'number' || typeof value === 'boolean') return String(value);
  return '';
}

export function asBoolean(value: unknown): boolean {
  return value === true || value === 'true' || value === 1 || value === '1';
}

export function asStringArray(value: unknown): string[] {
  if (Array.isArray(value)) return value.map((item) => String(item));
  if (typeof value === 'string' && value.trim()) {
    return value
      .split(',')
      .map((item) => item.trim())
      .filter(Boolean);
  }
  return [];
}

export function asRows(value: unknown): SectionData[] {
  if (!Array.isArray(value)) return [];
  return value.filter((row): row is SectionData => Boolean(row) && typeof row === 'object');
}

/** Пустое значение: та же логика, что у HasValue в бэкенде. */
export function isFilledValue(value: unknown): boolean {
  if (value === undefined || value === null) return false;
  if (typeof value === 'string') return value.trim().length > 0;
  if (Array.isArray(value)) return value.length > 0;
  if (typeof value === 'object') return Object.keys(value as object).length > 0;
  return true;
}

/** Правило ещё не поддержано сервером: показывается как пояснение, а не как блокировка. */
export function ruleHint(rules: { when: string; message: string }[] | undefined): string | undefined {
  if (!rules || rules.length === 0) return undefined;
  return rules.map((rule) => rule.message).join(' ');
}
