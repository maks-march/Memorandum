import type {
  FormChoiceBranchSpec,
  FormChoiceGroupSpec,
  FormField,
  FormManifest,
  FormSection,
} from '@/api';

export type SectionValues = Record<string, unknown>;

export interface FieldGroupBucket {
  groupName: string | null;
  fields: FormField[];
}

export interface FieldGroupNode {
  /** Стабильный ключ пути в дереве (например, "ObjectDescription.NonIndustrialObject.Address"). */
  pathKey: string;
  /** Путь в JSON-структуре раздела без виртуальных обёрток (например, "ObjectDescription.NonIndustrialObject.MainTEI"). */
  storagePath: string;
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
  /** Повторяемый блок (maxOccurs > 1 в XSD): поддерживает добавление/удаление элементов (+ / −). */
  repeatable: boolean;
  /** Обязателен ли хотя бы один элемент (для повторяемого блока). */
  minItems: number;
  /** Виртуальный контейнер для визуального объединения (не создаёт уровень в JSON). */
  virtualGroup?: boolean;
}

export interface SectionFieldTree {
  rootFields: FormField[];
  groups: FieldGroupNode[];
}

export interface GroupTreeOptions {
  repeatablePaths?: readonly string[] | null;
  activeObjectBranch?: string | null;
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null;
}

export type ObjectBranchName = 'NonIndustrialObject' | 'IndustrialObject' | 'LinearObject';

export function objectKindToBranch(objectKind: string | null | undefined): ObjectBranchName {
  switch ((objectKind ?? '').toLowerCase()) {
    case 'industrial':
      return 'IndustrialObject';
    case 'linear':
      return 'LinearObject';
    default:
      return 'NonIndustrialObject';
  }
}

export function branchToObjectKind(branch: ObjectBranchName): 'NonIndustrial' | 'Industrial' | 'Linear' {
  switch (branch) {
    case 'IndustrialObject':
      return 'Industrial';
    case 'LinearObject':
      return 'Linear';
    default:
      return 'NonIndustrial';
  }
}

export function parseObjectKindBranch(elementName: string | null | undefined): 'NonIndustrial' | 'Industrial' | 'Linear' | null {
  switch ((elementName ?? '').trim().toLowerCase()) {
    case 'industrialobject':
      return 'Industrial';
    case 'linearobject':
      return 'Linear';
    case 'nonindustrialobject':
      return 'NonIndustrial';
    default:
      return null;
  }
}

/** Определяет, что xs:choice соответствует выбору доменного типа объекта (ObjectKind). */
export function isObjectKindChoiceSpec(spec: FormChoiceGroupSpec): boolean {
  return (
    !spec.repeatable &&
    spec.branches.length >= 2 &&
    spec.branches.every(
      (branch) => branch.elements.length === 1 && parseObjectKindBranch(branch.elements[0]) !== null
    )
  );
}

/** Ищет спецификацию одиночного xs:choice для узла дерева по его storagePath. */
export function findChoiceSpecForNode(
  sectionCode: string,
  storagePath: string,
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): FormChoiceGroupSpec | null {
  if (!choiceSpecs || choiceSpecs.length === 0 || !storagePath) return null;
  const lowerSec = sectionCode.trim().toLowerCase();
  const target = storagePath.trim().toLowerCase();

  for (const spec of choiceSpecs) {
    if (spec.repeatable) continue;
    const segs = spec.parentPath.split('/').filter(Boolean);
    if (segs.length === 0) continue;
    const stripped = lowerSec && segs[0].toLowerCase() === lowerSec ? segs.slice(1) : segs;
    const dotPath = stripped.join('.').toLowerCase();
    const fullDotPath = segs.join('.').toLowerCase();
    if (dotPath === target || fullDotPath === target) {
      return spec;
    }
  }
  return null;
}

/** Возвращает короткую подпись ветки xs:choice: из XSD-документации или словаря сегментов. */
export function formatChoiceBranchLabel(branch: FormChoiceBranchSpec): string {
  if (branch.elements.length === 1) {
    const known = KNOWN_XML_GROUP_TITLES[branch.elements[0].toLowerCase()];
    if (known) return known;
  }
  const raw = branch.label?.trim();
  if (raw) return raw;
  return branch.elements.map((el) => humanizeGroupSegment(el)).join(' / ');
}

/** Полная подсказка по элементам ветки xs:choice (для атрибута title). */
export function formatChoiceBranchTooltip(branch: FormChoiceBranchSpec): string {
  const parts = branch.elements.map((el) => humanizeGroupSegment(el));
  if (parts.length > 1) return parts.join(', ');
  return branch.label?.trim() || parts[0] || '';
}

/** Вычисляет активную ветку одиночного xs:choice по заполненным данным JSON-контейнера. */
export function resolveActiveChoiceBranchId(
  spec: FormChoiceGroupSpec,
  containerValues: SectionValues,
  nodeStoragePath: string,
  baseStoragePath: string
): string {
  const relParent = relativeStoragePath(nodeStoragePath, baseStoragePath);
  const parentObjRaw = relParent ? tryNestedPath(containerValues, relParent).value : containerValues;
  const parentObj =
    parentObjRaw && typeof parentObjRaw === 'object' && !Array.isArray(parentObjRaw)
      ? (parentObjRaw as SectionValues)
      : {};

  for (const branch of spec.branches) {
    const hasData = branch.elements.some((el) => {
      const hit = getPropertyIgnoreCase(parentObj, el);
      return hit.found && isValueFilled(hit.value);
    });
    if (hasData) return branch.id;
  }

  return spec.branches[0]?.id ?? '';
}

/** Очищает все JSON-ключи указанных дочерних элементов внутри узла choice. */
export function clearChoiceBranchElements(
  containerValues: SectionValues,
  nodeStoragePath: string,
  baseStoragePath: string,
  elements: readonly string[]
): SectionValues {
  const relParent = relativeStoragePath(nodeStoragePath, baseStoragePath);
  let next = containerValues;
  for (const el of elements) {
    const relKey = relParent ? `${relParent}.${el}` : el;
    next = writeRelativeValue(next, relKey, undefined);
  }
  return next;
}

export function parseSectionJson(
  dataJson: string | null | undefined,
  sectionCode?: string
): SectionValues {
  if (!dataJson) return {};
  try {
    const parsed = JSON.parse(dataJson) as unknown;
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      const rec = parsed as SectionValues;
      if (sectionCode) {
        const keys = Object.keys(rec);
        if (keys.length === 1 && keys[0].toLowerCase() === sectionCode.toLowerCase()) {
          const inner = rec[keys[0]];
          if (inner && typeof inner === 'object' && !Array.isArray(inner)) {
            return inner as SectionValues;
          }
        }
      }
      return rec;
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

function getPropertyIgnoreCase(obj: Record<string, unknown>, key: string): { found: boolean; value: unknown; actualKey: string } {
  if (key in obj) return { found: true, value: obj[key], actualKey: key };
  const lower = key.toLowerCase();
  for (const k of Object.keys(obj)) {
    if (k.toLowerCase() === lower) {
      return { found: true, value: obj[k], actualKey: k };
    }
  }
  return { found: false, value: undefined, actualKey: key };
}

function tryNestedPath(data: SectionValues, path: string): { found: boolean; value: unknown } {
  const segments = path.split('.');
  let current: unknown = data;

  for (const seg of segments) {
    if (Array.isArray(current)) {
      if (current.length === 0) return { found: false, value: undefined };
      current = current[0];
    }
    if (current && typeof current === 'object' && !Array.isArray(current)) {
      const hit = getPropertyIgnoreCase(current as Record<string, unknown>, seg);
      if (!hit.found) return { found: false, value: undefined };
      current = hit.value;
      continue;
    }
    return { found: false, value: undefined };
  }
  return { found: true, value: current };
}

/**
 * При усечении fieldId до 100 символов на бэкенде («~N», например ObjectAddress.Territo~101)
 * восстанавливает полный канонический путь из xmlPath, чтобы сохранение, валидация и импорт XML совпадали.
 */
export function canonicalFieldPath(field: Pick<FormField, 'fieldId' | 'xmlPath'>): string {
  if (field.fieldId.includes('~') && field.xmlPath) {
    const segs = field.xmlPath.split('/').filter(Boolean);
    if (segs.length > 0) return segs.join('.');
  }
  return field.fieldId;
}

export function readFieldValue(
  values: SectionValues,
  sectionCode: string,
  fieldId: string
): unknown {
  const key = storageFieldKey(sectionCode, fieldId);
  const candidates = new Set<string>([key, fieldId]);

  const dotIdx = fieldId.lastIndexOf('.');
  if (dotIdx > 0 && dotIdx < fieldId.length - 1 && !key.includes('.')) {
    candidates.add(fieldId.slice(dotIdx + 1));
  }

  for (const candidate of candidates) {
    if (candidate in values) return values[candidate];
    if (candidate.includes('.')) {
      const nested = tryNestedPath(values, candidate);
      if (nested.found) return nested.value;
    }
  }
  return undefined;
}

function collectNestedValues(current: unknown, segments: string[], index: number, out: unknown[]): void {
  if (index >= segments.length) {
    if (Array.isArray(current)) {
      for (const item of current) {
        if (isValueFilled(item)) out.push(item);
      }
    } else if (isValueFilled(current)) {
      out.push(current);
    }
    return;
  }
  if (Array.isArray(current)) {
    for (const item of current) {
      collectNestedValues(item, segments, index, out);
    }
    return;
  }
  if (current && typeof current === 'object') {
    const hit = getPropertyIgnoreCase(current as Record<string, unknown>, segments[index]);
    if (hit.found) {
      collectNestedValues(hit.value, segments, index + 1, out);
    }
  }
}

export function readAllFieldValues(
  values: SectionValues,
  sectionCode: string,
  fieldId: string
): unknown[] {
  const key = storageFieldKey(sectionCode, fieldId);
  const out: unknown[] = [];
  if (key.includes('.')) {
    collectNestedValues(values, key.split('.'), 0, out);
    if (out.length > 0) return out;
  }
  const single = readFieldValue(values, sectionCode, fieldId);
  if (!isValueFilled(single)) return [];
  return Array.isArray(single) ? single.filter(isValueFilled) : [single];
}

function setNestedValue(
  source: SectionValues,
  segments: string[],
  nextValue: unknown
): SectionValues {
  const [head, ...rest] = segments;
  if (!head) return source;
  const hit = getPropertyIgnoreCase(source, head);
  const targetKey = hit.found ? hit.actualKey : head;

  if (rest.length === 0) {
    const next: SectionValues = { ...source };
    if (nextValue === undefined) {
      delete next[targetKey];
    } else {
      next[targetKey] = nextValue;
    }
    return next;
  }

  const existing = hit.found ? hit.value : undefined;
  // Не затираем массив объектов при точечной записи по вложенному пути
  if (Array.isArray(existing)) {
    return source;
  }
  const childObj: SectionValues =
    existing && typeof existing === 'object' ? (existing as SectionValues) : {};
  const updatedChild = setNestedValue(childObj, rest, nextValue);
  const next: SectionValues = { ...source };
  if (Object.keys(updatedChild).length === 0) {
    delete next[targetKey];
  } else {
    next[targetKey] = updatedChild;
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

  if (key.includes('.')) {
    next = setNestedValue(next, key.split('.'), isEmpty ? undefined : nextValue);
  } else if (isEmpty) {
    delete next[key];
  } else {
    next[key] = nextValue;
  }

  return next;
}

/** Читает относительный путь внутри одного элемента повторяемого блока. */
export function readRelativeValue(item: SectionValues, relPath: string): unknown {
  if (!relPath) return undefined;
  if (relPath in item) return item[relPath];
  if (relPath.includes('.')) {
    const nested = tryNestedPath(item, relPath);
    if (nested.found) return nested.value;
  }
  const hit = getPropertyIgnoreCase(item, relPath);
  return hit.found ? hit.value : undefined;
}

/** Записывает относительный путь внутри одного элемента повторяемого блока. */
export function writeRelativeValue(
  item: SectionValues,
  relPath: string,
  nextValue: unknown
): SectionValues {
  const isEmpty =
    nextValue === '' ||
    nextValue === null ||
    nextValue === undefined ||
    (Array.isArray(nextValue) && nextValue.length === 0);

  if (relPath.includes('.')) {
    return setNestedValue(item, relPath.split('.'), isEmpty ? undefined : nextValue);
  }
  const next: SectionValues = { ...item };
  if (isEmpty) {
    delete next[relPath];
  } else {
    next[relPath] = nextValue;
  }
  return next;
}

/** Возвращает массив элементов для повторяемого контейнера по относительному пути (поддерживает и одиночный объект, и массив). */
export function readContainerItems(container: SectionValues, relPath: string): SectionValues[] {
  const raw = relPath ? tryNestedPath(container, relPath).value : container;
  if (Array.isArray(raw)) {
    return raw.map((entry) =>
      entry && typeof entry === 'object' && !Array.isArray(entry)
        ? (entry as SectionValues)
        : {}
    );
  }
  if (raw && typeof raw === 'object') {
    const obj = raw as SectionValues;
    return Object.keys(obj).length > 0 ? [obj] : [];
  }
  return [];
}

/** Записывает массив элементов повторяемого контейнера по относительному пути. */
export function writeContainerItems(
  container: SectionValues,
  relPath: string,
  items: SectionValues[]
): SectionValues {
  const nextVal = items.length === 0 ? undefined : items;
  if (!relPath) return container;
  if (relPath.includes('.')) {
    return setNestedValue(container, relPath.split('.'), nextVal);
  }
  const next: SectionValues = { ...container };
  if (nextVal === undefined) {
    delete next[relPath];
  } else {
    next[relPath] = nextVal;
  }
  return next;
}

/** Вычисляет относительный путь поля относительно указанного префикса контейнера. */
export function relativePathFrom(
  sectionCode: string,
  fieldId: string,
  baseStoragePath: string
): string {
  const key = storageFieldKey(sectionCode, fieldId);
  if (!baseStoragePath) return key;
  const prefix = `${baseStoragePath}.`;
  if (key.toLowerCase().startsWith(prefix.toLowerCase())) {
    return key.slice(prefix.length);
  }
  return key;
}

export function relativeStoragePath(fullStoragePath: string, baseStoragePath: string): string {
  if (!baseStoragePath) return fullStoragePath;
  if (fullStoragePath.toLowerCase() === baseStoragePath.toLowerCase()) return '';
  const prefix = `${baseStoragePath}.`;
  if (fullStoragePath.toLowerCase().startsWith(prefix.toLowerCase())) {
    return fullStoragePath.slice(prefix.length);
  }
  return fullStoragePath;
}

export function isValueFilled(value: unknown): boolean {
  if (value === null || value === undefined) return false;
  if (typeof value === 'string') return value.trim().length > 0;
  if (typeof value === 'boolean') return true;
  if (typeof value === 'number') return !Number.isNaN(value);
  if (Array.isArray(value)) return value.some((v) => isValueFilled(v));
  if (typeof value === 'object') {
    return Object.values(value as Record<string, unknown>).some((v) => isValueFilled(v));
  }
  return false;
}

export function isSectionComplete(
  section: FormSection,
  values: SectionValues,
  activeObjectBranch?: string | null,
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): boolean {
  const visibleFields = filterFieldsByObjectBranch(section.fields, activeObjectBranch, choiceSpecs);
  if (visibleFields.length === 0) return false;
  const requiredFields = visibleFields.filter((f) => f.required);
  if (requiredFields.length > 0) {
    return requiredFields.every((f) =>
      isValueFilled(readFieldValue(values, section.code, canonicalFieldPath(f)))
    );
  }
  return visibleFields.some((f) =>
    isValueFilled(readFieldValue(values, section.code, canonicalFieldPath(f)))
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
  technicaleconomicindicators: 'Технико-экономические показатели (ТЭП)',
  maintei: 'Основные ТЭП',
  additionaltei: 'Дополнительные ТЭП',
  objectparts: 'Части объекта',
  objectpart: 'Часть объекта',
  firedangercategory: 'Категория пожарной опасности',
  peoplepermanentstay: 'Постоянное пребывание людей',
  responsibilitylevel: 'Уровень ответственности',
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

/**
 * Универсально отфильтровывает поля неактивных веток xs:choice, синхронизированных с доменным типом объекта (ObjectKind).
 * При наличии choiceSpecs опирается на спецификацию XSD, без хардкода имён веток.
 */
export function filterFieldsByObjectBranch(
  fields: FormField[],
  activeObjectBranch?: string | null,
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): FormField[] {
  if (!activeObjectBranch) return fields;
  const activeLower = activeObjectBranch.toLowerCase();

  const objectKindSpecs = (choiceSpecs ?? []).filter(isObjectKindChoiceSpec);
  if (objectKindSpecs.length > 0) {
    return fields.filter((field) => {
      const xp = (field.xmlPath ?? '').trim();
      if (!xp) return true;
      const normXp = `/${xp.replace(/^\/+|\/+$/g, '')}`.toLowerCase();
      for (const spec of objectKindSpecs) {
        const parentPrefix = `/${spec.parentPath.replace(/^\/+|\/+$/g, '')}/`.toLowerCase();
        if (!normXp.startsWith(parentPrefix)) continue;
        const remainder = normXp.slice(parentPrefix.length);
        const childSeg = remainder.split('/')[0];
        const belongsToChoice = spec.branches.some((b) =>
          b.elements.some((el) => el.toLowerCase() === childSeg)
        );
        if (belongsToChoice) {
          return childSeg === activeLower;
        }
      }
      return true;
    });
  }

  return fields.filter((field) => {
    const segs = field.xmlPath
      ? field.xmlPath.split('/').filter(Boolean)
      : field.fieldId.split('.').filter(Boolean);
    for (const seg of segs) {
      if (parseObjectKindBranch(seg) !== null) {
        return seg.toLowerCase() === activeLower;
      }
    }
    return true;
  });
}

/** Переводит XML-имя сегмента пути группы в понятный русский заголовок (или читаемый CamelCase). */
export function humanizeGroupSegment(segment: string): string {
  const trimmed = segment.trim();
  if (!trimmed) return trimmed;
  const known = KNOWN_XML_GROUP_TITLES[trimmed.toLowerCase()];
  if (known) return known;
  if (/[\s\u0400-\u04FF]/.test(trimmed)) return trimmed;
  return trimmed
    .replace(/[_-]+/g, ' ')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .trim();
}

/** Нормализует XPath, убирая числовые индексы [1] (например /Construction[1]/DesignerNote[1] -> /Construction/DesignerNote). */
export function normalizeXmlPath(xmlPath: string | null | undefined): string {
  if (!xmlPath) return '';
  const segs = xmlPath
    .split('/')
    .map((seg) => {
      const trimmed = seg.trim();
      const idx = trimmed.indexOf('[');
      return idx >= 0 ? trimmed.slice(0, idx) : trimmed;
    })
    .filter(Boolean);
  return segs.length > 0 ? `/${segs.join('/')}` : '';
}

/** Преобразует XPath контейнера/узла в понятное русское название для таблицы ошибок. */
export function humanizeXmlPath(xmlPath: string | null | undefined): string {
  const normalized = normalizeXmlPath(xmlPath);
  if (!normalized) return '';
  const segs = normalized.split('/').filter(Boolean);
  if (segs.length === 0) return '';
  const meaningful = segs.length > 1 ? segs.slice(1) : segs;
  const labels = meaningful.map((seg) => humanizeGroupSegment(seg.replace(/^@/, '')));
  if (labels.length === 1) return labels[0];
  return labels.slice(-2).join(' → ');
}

function resolveGroupSegments(
  sectionCode: string,
  field: Pick<FormField, 'fieldId' | 'group' | 'xmlPath'>
): string[] {
  const lowerSection = sectionCode.trim().toLowerCase();
  const trimmed = field.group?.trim() ?? '';

  // Для глубоких XSD-путей (>100 символов, где group/fieldId усекаются на сервере)
  // восстанавливаем полную иерархию из xmlPath (до 500 символов).
  const xmlSegs = (field.xmlPath ?? '').split('/').filter(Boolean);
  if (xmlSegs.length >= 2) {
    const xmlParentSegs = xmlSegs.slice(0, -1);
    const xmlMatchesSection =
      lowerSection.length > 0 && xmlParentSegs[0]?.toLowerCase() === lowerSection;
    const isTruncatedGroup = trimmed.length >= 96 || field.fieldId.includes('~');
    const isHierarchicalGroup = trimmed.length > 0 && HIERARCHICAL_GROUP_RE.test(trimmed);

    if (xmlMatchesSection && (isTruncatedGroup || (isHierarchicalGroup && xmlParentSegs.length > trimmed.split('.').length))) {
      return xmlParentSegs.slice(1);
    }
  }

  if (!trimmed) return [];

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

/** Группирует рядом стоящие MainTEI и AdditionalTEI в общий визуальный блок «Технико-экономические показатели (ТЭП)». */
function wrapSiblingTeiBlocks(nodes: FieldGroupNode[]): FieldGroupNode[] {
  const result: FieldGroupNode[] = [];
  for (let i = 0; i < nodes.length; i++) {
    const node = nodes[i];
    node.children = wrapSiblingTeiBlocks(node.children);

    if (
      node.rawName.toLowerCase() === 'maintei' &&
      i + 1 < nodes.length &&
      nodes[i + 1].rawName.toLowerCase() === 'additionaltei'
    ) {
      const nextNode = nodes[i + 1];
      nextNode.children = wrapSiblingTeiBlocks(nextNode.children);
      const parentPrefix = node.pathKey.includes('.')
        ? node.pathKey.slice(0, node.pathKey.lastIndexOf('.'))
        : '';
      const wrapperPathKey = parentPrefix
        ? `${parentPrefix}.__TEI__`
        : '__TEI__';

      result.push({
        pathKey: wrapperPathKey,
        storagePath: parentPrefix,
        rawName: 'TechnicalEconomicIndicators',
        title: 'Технико-экономические показатели (ТЭП)',
        fields: [],
        children: [node, nextNode],
        totalFieldsCount: node.totalFieldsCount + nextNode.totalFieldsCount,
        repeatable: false,
        minItems: 0,
        virtualGroup: true,
      });
      i++;
      continue;
    }

    result.push(node);
  }
  return result;
}

function buildRepeatableLookup(
  sectionCode: string,
  repeatablePaths?: readonly string[] | null
): Set<string> {
  const set = new Set<string>();
  if (!repeatablePaths) return set;

  const lowerSec = sectionCode.trim().toLowerCase();
  for (const raw of repeatablePaths) {
    const segs = raw.split('/').filter(Boolean);
    if (segs.length === 0) continue;
    const stripped =
      lowerSec && segs[0].toLowerCase() === lowerSec ? segs.slice(1) : segs;
    if (stripped.length > 0) {
      set.add(stripped.join('.').toLowerCase());
    }
    set.add(segs.join('.').toLowerCase());
  }
  return set;
}

/**
 * Строит иерархическое дерево блоков и подблоков раздела по путям `field.group`.
 * Поддерживает фильтрацию ветки ObjectDescription и маркировку повторяемых блоков из XSD.
 */
export function buildSectionGroupTree(
  sectionCode: string,
  fields: FormField[],
  options?: GroupTreeOptions
): SectionFieldTree {
  const rootFields: FormField[] = [];
  let groups: FieldGroupNode[] = [];
  const rootMap = new Map<string, FieldGroupNode>();
  const childMaps = new WeakMap<FieldGroupNode, Map<string, FieldGroupNode>>();
  const repeatableSet = buildRepeatableLookup(sectionCode, options?.repeatablePaths);

  const filtered = filterFieldsByObjectBranch(
    fields,
    options?.activeObjectBranch,
    options?.choiceSpecs
  );
  const sorted = [...filtered].sort((a, b) => a.sortOrder - b.sortOrder);

  for (const field of sorted) {
    const segments = resolveGroupSegments(sectionCode, field);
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
        const isRepeatable = repeatableSet.has(pathAcc.toLowerCase());
        existing = {
          pathKey: pathAcc,
          storagePath: pathAcc,
          rawName: seg,
          title: humanizeGroupSegment(seg),
          fields: [],
          children: [],
          totalFieldsCount: 0,
          repeatable: isRepeatable,
          minItems: 0,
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
      if (currentNode.repeatable && field.required) {
        currentNode.minItems = 1;
      }
    }
  }

  groups = wrapSiblingTeiBlocks(groups);

  for (const node of groups) {
    finalizeNodeCounts(node);
  }

  return { rootFields, groups };
}

export function isFieldRepeatableLeaf(
  field: FormField,
  repeatablePaths?: readonly string[] | null
): boolean {
  if (!repeatablePaths || !field.xmlPath) return false;
  const normalized = field.xmlPath.trim().toLowerCase();
  return repeatablePaths.some((p) => p.trim().toLowerCase() === normalized);
}

export function collectSubtreeFields(node: FieldGroupNode): FormField[] {
  const out: FormField[] = [...node.fields];
  for (const child of node.children) {
    out.push(...collectSubtreeFields(child));
  }
  return out;
}

function filterNodeActiveChoice(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues,
  baseStoragePath: string,
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): { fields: FormField[]; children: FieldGroupNode[] } {
  if (!choiceSpecs || choiceSpecs.length === 0 || node.virtualGroup) {
    return { fields: node.fields, children: node.children };
  }
  const spec = findChoiceSpecForNode(sectionCode, node.storagePath, choiceSpecs);
  if (!spec || spec.repeatable || spec.branches.length <= 1 || isObjectKindChoiceSpec(spec)) {
    return { fields: node.fields, children: node.children };
  }

  const activeId = resolveActiveChoiceBranchId(spec, values, node.storagePath, baseStoragePath);
  const activeBranch = spec.branches.find((b) => b.id === activeId) ?? spec.branches[0];
  if (!activeBranch) return { fields: node.fields, children: node.children };

  const allChoiceElements = new Set(
    spec.branches.flatMap((b) => b.elements.map((el) => el.toLowerCase()))
  );
  const activeElements = new Set(activeBranch.elements.map((el) => el.toLowerCase()));

  const fields = node.fields.filter((f) => {
    const rel = relativePathFrom(sectionCode, canonicalFieldPath(f), node.storagePath);
    const first = rel.split('.')[0]?.toLowerCase() ?? '';
    return !allChoiceElements.has(first) || activeElements.has(first);
  });
  const children = node.children.filter((child) => {
    const rawLower = child.rawName.toLowerCase();
    return !allChoiceElements.has(rawLower) || activeElements.has(rawLower);
  });

  return { fields, children };
}

export function countGroupNodeTotal(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues,
  baseStoragePath = '',
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): number {
  if (node.repeatable) {
    const rel = relativeStoragePath(node.storagePath, baseStoragePath);
    const items = readContainerItems(values, rel);
    const sample = items[0] ?? {};
    const { fields, children } = filterNodeActiveChoice(node, sectionCode, sample, node.storagePath, choiceSpecs);
    let total = fields.length;
    for (const child of children) {
      total += countGroupNodeTotal(child, sectionCode, sample, node.storagePath, choiceSpecs);
    }
    return total;
  }

  const { fields, children } = filterNodeActiveChoice(node, sectionCode, values, baseStoragePath, choiceSpecs);
  let total = fields.length;
  for (const child of children) {
    total += countGroupNodeTotal(child, sectionCode, values, baseStoragePath, choiceSpecs);
  }
  return total;
}

export function countGroupNodeFilled(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues,
  baseStoragePath = '',
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): number {
  if (node.repeatable) {
    const rel = relativeStoragePath(node.storagePath, baseStoragePath);
    const items = readContainerItems(values, rel);
    if (items.length === 0) return 0;
    const first = items[0];
    const { fields, children } = filterNodeActiveChoice(node, sectionCode, first, node.storagePath, choiceSpecs);
    let count = 0;
    for (const field of fields) {
      const fRel = relativePathFrom(sectionCode, canonicalFieldPath(field), node.storagePath);
      if (isValueFilled(readRelativeValue(first, fRel))) count += 1;
    }
    for (const child of children) {
      count += countGroupNodeFilled(child, sectionCode, first, node.storagePath, choiceSpecs);
    }
    return count;
  }

  const { fields, children } = filterNodeActiveChoice(node, sectionCode, values, baseStoragePath, choiceSpecs);
  let count = 0;
  for (const field of fields) {
    const fPath = canonicalFieldPath(field);
    const val = baseStoragePath
      ? readRelativeValue(values, relativePathFrom(sectionCode, fPath, baseStoragePath))
      : readFieldValue(values, sectionCode, fPath);
    if (isValueFilled(val)) {
      count += 1;
    }
  }
  for (const child of children) {
    count += countGroupNodeFilled(child, sectionCode, values, baseStoragePath, choiceSpecs);
  }
  return count;
}

export function isGroupNodeComplete(
  node: FieldGroupNode,
  sectionCode: string,
  values: SectionValues,
  baseStoragePath = '',
  hasErrors = false,
  choiceSpecs?: readonly FormChoiceGroupSpec[] | null
): boolean {
  if (hasErrors) return false;
  const all = collectSubtreeFields(node);
  if (all.length === 0) return false;

  if (node.repeatable) {
    const rel = relativeStoragePath(node.storagePath, baseStoragePath);
    const items = readContainerItems(values, rel);
    if (items.length === 0) return false;
    return items.every((item) => {
      const { fields, children } = filterNodeActiveChoice(node, sectionCode, item, node.storagePath, choiceSpecs);
      const reqFields = fields.filter((f) => f.required);
      const directOk = reqFields.every((f) =>
        isValueFilled(readRelativeValue(item, relativePathFrom(sectionCode, canonicalFieldPath(f), node.storagePath)))
      );
      if (!directOk) return false;
      const reqChildren = children.filter((c) => collectSubtreeFields(c).some((f) => f.required));
      if (reqChildren.length > 0) {
        return reqChildren.every((c) =>
          isGroupNodeComplete(c, sectionCode, item, node.storagePath, false, choiceSpecs)
        );
      }
      return reqFields.length > 0 || isValueFilled(item);
    });
  }

  const { fields, children } = filterNodeActiveChoice(node, sectionCode, values, baseStoragePath, choiceSpecs);
  const activeAll: FormField[] = [...fields];
  for (const child of children) {
    activeAll.push(...collectSubtreeFields(child));
  }
  if (activeAll.length === 0) return false;

  const required = fields.filter((f) => f.required);
  const reqChildren = children.filter((c) => collectSubtreeFields(c).some((f) => f.required));
  if (required.length > 0 || reqChildren.length > 0) {
    const directOk = required.every((f) => {
      const fPath = canonicalFieldPath(f);
      const val = baseStoragePath
        ? readRelativeValue(values, relativePathFrom(sectionCode, fPath, baseStoragePath))
        : readFieldValue(values, sectionCode, fPath);
      return isValueFilled(val);
    });
    if (!directOk) return false;
    return reqChildren.every((c) =>
      isGroupNodeComplete(c, sectionCode, values, baseStoragePath, false, choiceSpecs)
    );
  }

  // Для опциональных парных блоков (Coordinates, PriceZone): засчитываем только если заполнены все поля блока.
  const rawLower = node.rawName.toLowerCase();
  if (rawLower === 'coordinates' || rawLower === 'pricezone') {
    return activeAll.every((f) => {
      const fPath = canonicalFieldPath(f);
      const val = baseStoragePath
        ? readRelativeValue(values, relativePathFrom(sectionCode, fPath, baseStoragePath))
        : readFieldValue(values, sectionCode, fPath);
      return isValueFilled(val);
    });
  }

  return activeAll.some((f) => {
    const fPath = canonicalFieldPath(f);
    const val = baseStoragePath
      ? readRelativeValue(values, relativePathFrom(sectionCode, fPath, baseStoragePath))
      : readFieldValue(values, sectionCode, fPath);
    return isValueFilled(val);
  });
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

/**
 * Находит цепочку pathKey групп по XPath ошибки (например /Construction[1]/DesignerNote[1]),
 * чтобы кнопка «Перейти» открывала и скроллила нужный контейнер даже без leaf fieldId.
 */
export function findGroupAncestorKeysByXmlPath(
  nodes: FieldGroupNode[],
  sectionCode: string,
  xmlPath: string
): string[] {
  const normalized = normalizeXmlPath(xmlPath);
  if (!normalized) return [];

  const segs = normalized.split('/').filter(Boolean);
  const lowerSec = sectionCode.trim().toLowerCase();
  const withoutSec = lowerSec && segs[0]?.toLowerCase() === lowerSec ? segs.slice(1) : segs;
  const targetDot = withoutSec.join('.').toLowerCase();
  const fullDot = segs.join('.').toLowerCase();
  const lastSeg = (withoutSec[withoutSec.length - 1] ?? segs[segs.length - 1] ?? '').toLowerCase();

  const search = (list: FieldGroupNode[]): string[] => {
    for (const node of list) {
      const storageLower = node.storagePath.toLowerCase();
      const keyLower = node.pathKey.toLowerCase();
      const exactMatch =
        !node.virtualGroup &&
        (storageLower === targetDot ||
          storageLower === fullDot ||
          keyLower === targetDot ||
          keyLower === fullDot);
      if (exactMatch) {
        return [node.pathKey];
      }

      const nested = search(node.children);
      if (nested.length > 0) {
        return [node.pathKey, ...nested];
      }

      // Если XPath указывает глубже в поддерево этого узла (например на дочернее поле/атрибут)
      if (
        !node.virtualGroup &&
        storageLower &&
        (targetDot.startsWith(`${storageLower}.`) || fullDot.startsWith(`${storageLower}.`))
      ) {
        return [node.pathKey];
      }
    }
    return [];
  };

  const direct = search(nodes);
  if (direct.length > 0) return direct;

  // Фолбэк по последнему сегменту пути (например DesignerNote)
  const searchByLeaf = (list: FieldGroupNode[]): string[] => {
    for (const node of list) {
      if (!node.virtualGroup && node.rawName.toLowerCase() === lastSeg) {
        return [node.pathKey];
      }
      const nested = searchByLeaf(node.children);
      if (nested.length > 0) {
        return [node.pathKey, ...nested];
      }
    }
    return [];
  };

  return lastSeg ? searchByLeaf(nodes) : [];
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

export function isSchemaVersionField(field: FormField): boolean {
  const leaf = field.fieldId.split('.').pop()?.toLowerCase() ?? '';
  return (
    leaf === 'version' &&
    (field.label.toLowerCase().includes('версии схемы') ||
      (field.xmlPath ?? '').toLowerCase().endsWith('/meta/file/version'))
  );
}

export function isGuidField(field: FormField): boolean {
  const leaf = field.fieldId.split('.').pop()?.toLowerCase() ?? '';
  return leaf === 'guid' || leaf === 'dependsonguid';
}

function toNumericBounds(field: FormField): { min: number | null; max: number | null } {
  let min = field.min ?? null;
  let max = field.max ?? null;
  const leaf = canonicalFieldPath(field).split('.').pop()?.toLowerCase() ?? '';
  switch (leaf) {
    case 'latitude':
      min = min ?? -90;
      max = max ?? 90;
      break;
    case 'longitude':
      min = min ?? -180;
      max = max ?? 180;
      break;
    case 'sourceratio':
      min = min ?? 0;
      max = max ?? 100;
      break;
    case 'month':
      min = min ?? 1;
      max = max ?? 12;
      break;
    case 'day':
      min = min ?? 1;
      max = max ?? 31;
      break;
    case 'year':
      min = min ?? 1900;
      max = max ?? 2100;
      break;
  }
  return { min, max };
}

function isValidEmailValue(raw: string): boolean {
  const trimmed = raw.trim();
  if (trimmed.length < 5 || /\s/.test(trimmed)) return false;
  const at = trimmed.indexOf('@');
  if (at <= 0 || at !== trimmed.lastIndexOf('@') || at === trimmed.length - 1) return false;
  const domain = trimmed.slice(at + 1);
  const dot = domain.lastIndexOf('.');
  return dot > 0 && dot < domain.length - 1;
}

function findPatternForField(
  field: FormField,
  patterns?: Record<string, string> | null
): string | null {
  if (!patterns || !field.xmlPath) return null;
  if (field.xmlPath in patterns) return patterns[field.xmlPath];
  const lower = field.xmlPath.toLowerCase();
  for (const [k, v] of Object.entries(patterns)) {
    if (k.toLowerCase() === lower) return v;
  }
  return null;
}

function matchesXsdPatternClient(value: string, pattern: string): boolean {
  if (pattern === '(\\s*[^\\s]\\s*)+') return true;
  try {
    return new RegExp(`^(?:${pattern})$`).test(value);
  } catch {
    return true;
  }
}

/**
 * Мгновенная клиентская проверка сроков строительства, числовых границ, XSD-шаблонов pattern,
 * формата email, частично заполненных парных блоков (Coordinates, PriceZone) и взаимоисключений xs:choice.
 */
export function computeClientFieldErrors(
  sections: FormSection[],
  sectionData: Record<string, SectionValues>,
  activeObjectBranch?: string | null,
  manifest?: FormManifest | null
): Record<string, string> {
  const errors: Record<string, string> = {};
  const choiceSpecs = manifest?.choiceSpecs ?? null;
  const patterns = manifest?.patterns ?? null;

  for (const section of sections) {
    const secKey = section.code.toLowerCase();
    const values = sectionData[secKey] ?? {};
    const visibleFields = filterFieldsByObjectBranch(section.fields, activeObjectBranch, choiceSpecs);

    // 1. Числовые диапазоны, email и регулярные ограничения xs:pattern из XSD (проверяем ВСЕ элементы повторяемых массивов)
    for (const field of visibleFields) {
      const rawItems = readAllFieldValues(values, section.code, canonicalFieldPath(field));
      if (rawItems.length === 0) continue;

      const errKey = `${secKey}::${field.fieldId.toLowerCase()}`;

      if (field.kind === 'Number' && !isSchemaVersionField(field)) {
        const { min, max } = toNumericBounds(field);
        if (min !== null || max !== null) {
          for (const item of rawItems) {
            const num = typeof item === 'number' ? item : Number(String(item).replace(/\s+/g, '').replace(',', '.'));
            if (!Number.isFinite(num)) continue;
            if ((min !== null && num < min) || (max !== null && num > max)) {
              errors[errKey] = `Значение должно быть в диапазоне от ${min ?? '—'} до ${max ?? '—'}.`;
              break;
            }
          }
        }
      }

      if (!errors[errKey] && field.format?.toLowerCase() === 'email') {
        for (const item of rawItems) {
          if (!isValidEmailValue(String(item))) {
            errors[errKey] = 'Введите корректный адрес электронной почты (например, info@company.ru).';
            break;
          }
        }
      }

      if (!errors[errKey] && patterns) {
        const pattern = findPatternForField(field, patterns);
        if (pattern) {
          for (const item of rawItems) {
            const str = String(item).trim();
            if (str && !matchesXsdPatternClient(str, pattern)) {
              errors[errKey] = field.hint
                ? `Неверный формат: ${field.hint}`
                : 'Значение не соответствует шаблону схемы XSD.';
              break;
            }
          }
        }
      }
    }

    // 2. Хронология сроков строительства (BeginDate <= EndDate <= OperationDate; все три даты в XSD опциональны: minOccurs=0)
    const dateGroups = new Map<string, FormField[]>();
    for (const field of visibleFields) {
      if (field.group?.toLowerCase().endsWith('constructiondates')) {
        const gKey = field.group.toLowerCase();
        const list = dateGroups.get(gKey) ?? [];
        list.push(field);
        dateGroups.set(gKey, list);
      }
    }
    for (const fields of dateGroups.values()) {
      const beginField = fields.find((f) => f.fieldId.toLowerCase().endsWith('.begindate'));
      const endField = fields.find((f) => f.fieldId.toLowerCase().endsWith('.enddate'));
      const opField = fields.find((f) => f.fieldId.toLowerCase().endsWith('.operationdate'));

      const beginVal = beginField ? String(readFieldValue(values, section.code, beginField.fieldId) ?? '').trim() : '';
      const endVal = endField ? String(readFieldValue(values, section.code, endField.fieldId) ?? '').trim() : '';
      const opVal = opField ? String(readFieldValue(values, section.code, opField.fieldId) ?? '').trim() : '';

      if (beginVal && endVal && endVal < beginVal && endField) {
        errors[`${secKey}::${endField.fieldId.toLowerCase()}`] =
          'Дата окончания работ не может быть раньше даты начала работ.';
      }
      if (endVal && opVal && opVal < endVal && opField) {
        errors[`${secKey}::${opField.fieldId.toLowerCase()}`] =
          'Дата ввода в эксплуатацию не может быть раньше даты окончания работ.';
      } else if (beginVal && opVal && opVal < beginVal && opField) {
        errors[`${secKey}::${opField.fieldId.toLowerCase()}`] =
          'Дата ввода в эксплуатацию не может быть раньше даты начала работ.';
      }
    }

    // 3. Частично заполненные опциональные парные блоки (Coordinates, PriceZone)
    const pairGroups = new Map<string, FormField[]>();
    for (const field of visibleFields) {
      const grp = field.group?.toLowerCase() ?? '';
      if (grp.endsWith('.coordinates') || grp.endsWith('.pricezone')) {
        const list = pairGroups.get(grp) ?? [];
        list.push(field);
        pairGroups.set(grp, list);
      }
    }
    for (const fields of pairGroups.values()) {
      const filledFlags = fields.map((f) =>
        isValueFilled(readFieldValue(values, section.code, canonicalFieldPath(f)))
      );
      const anyFilled = filledFlags.some(Boolean);
      const allFilled = filledFlags.every(Boolean);
      if (anyFilled && !allFilled) {
        fields.forEach((f, idx) => {
          if (!filledFlags[idx]) {
            errors[`${secKey}::${f.fieldId.toLowerCase()}`] =
              `Заполните «${f.label}» или очистите блок целиком.`;
          }
        });
      }
    }

    // 4. Универсальная проверка взаимоисключающих одиночных xs:choice из manifest.choiceSpecs (включая корневой узел)
    if (choiceSpecs && choiceSpecs.length > 0) {
      for (const spec of choiceSpecs) {
        if (spec.repeatable || isObjectKindChoiceSpec(spec)) continue;
        const segs = spec.parentPath.split('/').filter(Boolean);
        const stripped = segs[0]?.toLowerCase() === secKey ? segs.slice(1) : segs;
        const relParent = stripped.join('.');
        const instances = relParent ? readContainerItems(values, relParent) : [values];

        for (const inst of instances) {
          const filledBranches = spec.branches.filter((b) =>
            b.elements.some((el) => {
              const hit = getPropertyIgnoreCase(inst, el);
              return hit.found && isValueFilled(hit.value);
            })
          );
          if (filledBranches.length <= 1) continue;

          const parentPrefix = `/${spec.parentPath.replace(/^\/+|\/+$/g, '')}/`.toLowerCase();
          const conflictBranch = filledBranches[1];
          const conflictField = visibleFields.find((f) => {
            const xp = (f.xmlPath ?? '').toLowerCase();
            return conflictBranch.elements.some(
              (el) => xp.startsWith(`${parentPrefix}${el.toLowerCase()}/`) || xp === `${parentPrefix}${el.toLowerCase()}`
            );
          });
          if (conflictField) {
            const names = filledBranches.map(formatChoiceBranchLabel).join('» и «');
            errors[`${secKey}::${conflictField.fieldId.toLowerCase()}`] =
              `Нельзя одновременно заполнять «${names}»: оставьте один вариант.`;
          }
        }
      }
    }
  }

  return errors;
}
