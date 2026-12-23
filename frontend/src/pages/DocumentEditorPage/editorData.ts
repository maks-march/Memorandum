import type { FormField, FormSection } from '@/api';

export type SectionValues = Record<string, unknown>;

export interface FieldGroupBucket {
  groupName: string | null;
  fields: FormField[];
}

export interface FieldGroupNode {
  /** Стабильный ключ пути в дереве (например, "ObjectDescription.NonIndustrialObject.Address"). */
  pathKey: string;
  /** Исходное имя сегмента из схемы (для поиска по XML-имени). */
  rawName: string;
  /** Отображаемый заголовок узла на русском (или человекочитаемое имя сегмента). */
  title: string;
  /** Поля, принадлежащие непосредственно этому узлу. */
  fields: FormField[];
  /** Дочерние подблоки в порядке объявления в схеме. */
  children: FieldGroupNode[];
  /** Общее число полей в узле и всех его подблоках. */
  totalFieldsCount: number;
}

export interface SectionFieldTree {
  rootFields: FormField[];
  groups: FieldGroupNode[];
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

const HIERARCHICAL_GROUP_RE = /^[A-Za-z0-9_@:-]+(\.[A-Za-z0-9_@:-]+)+$/;

const KNOWN_XML_GROUP_TITLES: Record<string, string> = {
  meta: 'Метаданные',
  soft: 'Программный комплекс',
  file: 'Файл',
  objectdescription: 'Описание объекта',
  nonindustrialobject: 'Непроизводственный объект',
  industrialobject: 'Производственный объект',
  linearobject: 'Линейный объект',
  constructiondates: 'Сроки строительства',
  address: 'Адрес',
  objectaddress: 'Адрес части объекта',
  coordinates: 'Координаты',
  pricezone: 'Ценовая зона',
  functions: 'Функциональное назначение',
  objectfunctions: 'Функциональное назначение части',
  functionsfeatures: 'Особенности функционального назначения',
  maintei: 'Основные ТЭП',
  additionaltei: 'Дополнительные ТЭП',
  objectparts: 'Части объекта',
  objectpart: 'Часть объекта',
  peoplepermanentstay: 'Постоянное пребывание людей',
  resources: 'Ресурсы',
  resource: 'Ресурс',
  projectdocumentationcontent: 'Состав проектной документации',
  projectdocument: 'Документ проектной документации',
  dependencies: 'Связанные документы',
  summarydata: 'Сводные данные',
  basicpricelevel: 'Базисный уровень цен',
  currentpricelevel: 'Текущий уровень цен',
  curentpricelevel: 'Текущий уровень цен',
  explanatorynoteestimate: 'Пояснительная записка к смете',
  financesource: 'Источники финансирования',
  budgetsource: 'Бюджетное финансирование',
  privatesource: 'Внебюджетное финансирование',
  statecustomersource: 'Средства заказчика / юрлиц',
  owner: 'Правообладатель',
  organization: 'Российская организация',
  foreignorganization: 'Иностранная организация',
  person: 'Физическое лицо',
  sro: 'СРО',
  costsummary: 'Сводка сметной стоимости',
  total: 'Всего',
  constructionworks: 'Строительно-монтажные работы (СМР)',
  designandsurveyworks: 'Проектно-изыскательские работы (ПИР)',
  equipment: 'Оборудование',
  othercosts: 'Прочие затраты',
  vat: 'НДС',
  legal: 'Сметные нормативы',
  main: 'Основные нормативы',
  indexes: 'Индексы изменения стоимости',
  metodology: 'Методики',
  methodology: 'Методики',
  overheads: 'Накладные расходы',
  profits: 'Сметная прибыль',
  other: 'Прочие нормативы',
  date: 'Дата',
  coefficients: 'Коэффициенты',
  coefficient: 'Коэффициент',
  values: 'Значения',
  value: 'Значение',
  signatures: 'Подписи',
  composefio: 'Составил (ФИО)',
  verifyfio: 'Проверил (ФИО)',
  designernote: 'Примечание разработчика',
  table: 'Таблица',
  titlerow: 'Строка заголовка',
  row: 'Строка',
  cell: 'Ячейка',
  text: 'Текст',
  developer: 'Застройщик',
  customer: 'Технический заказчик',
  contractor: 'Подрядчик',
  author: 'Разработчик',
};

/** Переводит XML-имя сегмента пути группы в понятный русский заголовок (или читаемый CamelCase). */
export function humanizeGroupSegment(segment: string): string {
  const trimmed = segment.trim();
  if (!trimmed) return trimmed;
  const known = KNOWN_XML_GROUP_TITLES[trimmed.toLowerCase()];
  if (known) return known;
  // Если уже есть пробелы или кириллица — оставляем как есть
  if (/[\s\u0400-\u04FF]/.test(trimmed)) return trimmed;
  return trimmed
    .replace(/[_-]+/g, ' ')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .trim();
}

function resolveGroupSegments(sectionCode: string, rawGroup: string | null | undefined): string[] {
  const trimmed = rawGroup?.trim();
  if (!trimmed) return [];

  const lowerSection = sectionCode.trim().toLowerCase();
  if (lowerSection && trimmed.toLowerCase() === lowerSection) {
    return [];
  }

  if (HIERARCHICAL_GROUP_RE.test(trimmed)) {
    const parts = trimmed.split('.').filter(Boolean);
    if (parts.length > 0 && lowerSection && parts[0].toLowerCase() === lowerSection) {
      return parts.slice(1);
    }
    return parts;
  }

  return [trimmed];
}

function finalizeNodeCounts(node: FieldGroupNode): number {
  let total = node.fields.length;
  for (const child of node.children) {
    total += finalizeNodeCounts(child);
  }
  node.totalFieldsCount = total;
  return total;
}

/**
 * Строит иерархическое дерево блоков и подблоков раздела по путям `field.group`.
 * - Иерархические пути вида `Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates`
 *   раскладываются во вложенные подблоки со снятием корневого префикса раздела (`Construction`).
 * - Обычные текстовые названия групп с пробелами остаются плоскими блоками верхнего уровня.
 */
export function buildSectionGroupTree(
  sectionCode: string,
  fields: FormField[]
): SectionFieldTree {
  const rootFields: FormField[] = [];
  const groups: FieldGroupNode[] = [];
  const rootMap = new Map<string, FieldGroupNode>();
  const childMaps = new WeakMap<FieldGroupNode, Map<string, FieldGroupNode>>();

  const sorted = [...fields].sort((a, b) => a.sortOrder - b.sortOrder);

  for (const field of sorted) {
    const segments = resolveGroupSegments(sectionCode, field.group);
    if (segments.length === 0) {
      rootFields.push(field);
      continue;
    }

    let currentMap = rootMap;
    let currentList = groups;
    let currentNode: FieldGroupNode | null = null;
    let pathAcc = '';

    for (const seg of segments) {
      pathAcc = pathAcc ? `${pathAcc}.${seg}` : seg;
      let existing = currentMap.get(seg);
      if (!existing) {
        existing = {
          pathKey: pathAcc,
          rawName: seg,
          title: humanizeGroupSegment(seg),
          fields: [],
          children: [],
          totalFieldsCount: 0,
        };
        currentMap.set(seg, existing);
        currentList.push(existing);
        childMaps.set(existing, new Map<string, FieldGroupNode>());
      }
      currentNode = existing;
      currentMap = childMaps.get(existing)!;
      currentList = existing.children;
    }

    if (currentNode) {
      currentNode.fields.push(field);
    }
  }

  for (const node of groups) {
    finalizeNodeCounts(node);
  }

  return { rootFields, groups };
}

export function collectSubtreeFields(node: FieldGroupNode): FormField[] {
  const out: FormField[] = [...node.fields];
  for (const child of node.children) {
    out.push(...collectSubtreeFields(child));
  }
  return out;
}

export function countGroupNodeFilled(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues
): number {
  let count = 0;
  for (const field of node.fields) {
    if (isValueFilled(readFieldValue(values, sectionCode, field.fieldId))) {
      count += 1;
    }
  }
  for (const child of node.children) {
    count += countGroupNodeFilled(child, sectionCode, values);
  }
  return count;
}

export function isGroupNodeComplete(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues
): boolean {
  const all = collectSubtreeFields(node);
  if (all.length === 0) return false;
  const required = all.filter((f) => f.required);
  if (required.length > 0) {
    return required.every((f) => isValueFilled(readFieldValue(values, sectionCode, f.fieldId)));
  }
  return all.some((f) => isValueFilled(readFieldValue(values, sectionCode, f.fieldId)));
}

export function groupNodeHasErrors(
  node: FieldGroupNode,
  sectionCodeLower: string,
  fieldErrors: Record<string, string>
): boolean {
  for (const field of node.fields) {
    if (fieldErrors[`${sectionCodeLower}::${field.fieldId.toLowerCase()}`]) {
      return true;
    }
  }
  return node.children.some((child) =>
    groupNodeHasErrors(child, sectionCodeLower, fieldErrors)
  );
}

export function findFieldGroupAncestorKeys(
  nodes: FieldGroupNode[],
  fieldId: string
): string[] {
  const targetLower = fieldId.toLowerCase();
  for (const node of nodes) {
    if (node.fields.some((f) => f.fieldId.toLowerCase() === targetLower)) {
      return [node.pathKey];
    }
    const nested = findFieldGroupAncestorKeys(node.children, fieldId);
    if (nested.length > 0) {
      return [node.pathKey, ...nested];
    }
  }
  return [];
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
