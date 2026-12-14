// frontend/src/lib/xsd/manifest.ts
//
// Каталог полей из одного XSD.
//
// Сервер принимает комплект только архивом, и внутрь обязателен manifest.json:
// без него проверять документы не по чему. У администратора часто есть только
// сам XSD, поэтому каталог собирается здесь — предварительный, для публикации
// «как есть». Путь в XML берётся из структуры схемы, поэтому импорт файлов,
// выгруженных по этой же схеме, работает сразу; подписи и разделы формы
// администратор правит позже.
//
// Разбор безопасный: DOMParser не выполняет скрипты и не ходит в сеть за DTD.

/**
 * Виджет поля: имена совпадают с FieldKind сервера — в manifest.json `kind`
 * приходит строкой («String», «Number», «Date», «Boolean»).
 */
export const FIELD_KIND = {
  string: 'String',
  number: 'Number',
  date: 'Date',
  boolean: 'Boolean',
} as const;

export type FieldKindName = (typeof FIELD_KIND)[keyof typeof FIELD_KIND];

/** Пределы сервера: длиннее — поле не сохранится. */
const LIMITS = {
  fieldId: 100,
  section: 50,
  label: 300,
  xmlPath: 500,
  hint: 500,
  format: 50,
  maxFields: 2000,
};

/**
 * Поле каталога. Раздела здесь нет: `section` — понятие сервера, он раскладывает
 * поля по разделам сам, а каталог читается только для предпросмотра.
 */
export type GeneratedField = {
  fieldId: string;
  label: string;
  kind: FieldKindName;
  required: boolean;
  sortOrder: number;
  xmlPath: string;
  maxLength?: number;
  format?: string;
};

export type GeneratedManifest = {
  schemaCode?: string;
  version: number;
  generatedAt: string;
  fields: GeneratedField[];
  /** Разделы формы: не объявляются — сервер берёт десять разделов записки. */
  sections?: { code: string; title: string; order: number }[];
  /** Что не попало в каталог: показывается администратору, а не серверу. */
  notes: string[];
};

export type GenerateManifestOptions = {
  schemaCode?: string;
  /**
   * Корневой элемент схемы: сервер разбирает каталог от него. Пусто — все
   * глобальные `xs:element` верхнего уровня, как делает SchemaFieldCatalog.Roots.
   */
  rootElement?: string;
};

/** Корневые элементы схемы: то, что сервер принимает в поле `rootSection`. */
export type SchemaRoot = { name: string; label: string; paths: number };

/**
 * Корневые объявления схемы и число полей под каждым. Повторяет правило сервера:
 * `rootSection` — имя глобального `xs:element`, а не раздел формы.
 */
export function readSchemaRoots(xsd: string): SchemaRoot[] {
  const parser = new DOMParser();
  const document = parser.parseFromString(xsd, 'application/xml');
  const parseError = document.getElementsByTagName('parsererror')[0];

  if (parseError) return [];

  const globals = children(document.documentElement, 'element');

  return globals
    .map((element) => {
      const name = attr(element, 'name') ?? '';
      const label = readDocumentation(element) ?? name;

      let paths = 0;

      try {
        paths = countLeaves(name, xsd);
      } catch {
        paths = 0;
      }

      return { name, label, paths };
    })
    .filter((root) => root.name !== '');
}

/** Число простых полей под корнем: тот же обход, что и в сборке каталога. */
function countLeaves(rootElement: string, xsd: string): number {
  if (!rootElement) return generateManifest(xsd).fields.length;

  return generateManifest(xsd, { rootElement }).fields.length;
}

/** Выбор раздела: поле не может лежать вне разделов, известных серверу. */

/** Локальное имя без префикса пространства имён: `xs:element` → `element`. */
function localName(node: Element): string {
  return node.localName || node.nodeName.split(':').pop() || node.nodeName;
}

function children(parent: Element, name: string): Element[] {
  const result: Element[] = [];

  for (const node of Array.from(parent.children)) {
    if (localName(node) === name) result.push(node);
  }

  return result;
}

function child(parent: Element, name: string): Element | null {
  return children(parent, name)[0] ?? null;
}

/** Атрибут по локальному имени: `maxLength` у `xs:maxLength` живёт как `value`. */
function attr(node: Element, name: string): string | null {
  const direct = node.getAttribute(name);

  if (direct !== null) return direct;

  for (const item of Array.from(node.attributes)) {
    const attributeName = item.localName || item.name.split(':').pop() || item.name;

    if (attributeName === name) return item.value;
  }

  return null;
}

/** Именованные объявления схемы: по ним разворачиваются `type=` и `ref=` ссылки. */
type SchemaRegistry = {
  complexTypes: Map<string, Element>;
  groups: Map<string, Element>;
  elements: Map<string, Element>;
  simpleTypes: Map<string, Element>;
};

function buildRegistry(schema: Element): SchemaRegistry {
  const registry: SchemaRegistry = {
    complexTypes: new Map(),
    groups: new Map(),
    elements: new Map(),
    simpleTypes: new Map(),
  };

  const collect = (name: string, target: Map<string, Element>) => {
    for (const node of children(schema, name)) {
      const key = attr(node, 'name');

      if (key) target.set(key, node);
    }
  };

  collect('complexType', registry.complexTypes);
  collect('group', registry.groups);
  collect('element', registry.elements);
  collect('simpleType', registry.simpleTypes);

  return registry;
}

/** Содержимое типа: вложенные элементы с учётом `xs:group ref` и наследования. */
function contentOf(typeNode: Element, registry: SchemaRegistry, seen: Set<string>): Element[] {
  const result = particleElements(typeNode);

  for (const compositor of ['sequence', 'choice', 'all']) {
    for (const group of children(typeNode, compositor)) {
      for (const reference of children(group, 'group')) {
        const name = attr(reference, 'ref')?.split(':').pop();
        const groupNode = name ? registry.groups.get(name) : undefined;

        if (groupNode && !seen.has(`group:${name}`)) {
          seen.add(`group:${name}`);
          result.push(...contentOf(groupNode, registry, seen));
        }
      }
    }
  }

  // Расширение базового типа: поля базы идут первыми, как в готовом документе.
  for (const extension of [...children(typeNode, 'extension'), ...children(typeNode, 'restriction')]) {
    const base = attr(extension, 'base')?.split(':').pop();
    const baseNode = base ? registry.complexTypes.get(base) : undefined;

    if (baseNode && !seen.has(`type:${base}`)) {
      seen.add(`type:${base}`);
      result.unshift(...contentOf(baseNode, registry, seen));
    }

    result.push(...particleElements(extension));
  }

  return result;
}

/** Дочерние `xs:element` всех `xs:sequence|choice|all` верхнего уровня. */
function particleElements(parent: Element): Element[] {
  const result: Element[] = [];

  for (const compositor of ['sequence', 'choice', 'all']) {
    for (const group of children(parent, compositor)) {
      result.push(...children(group, 'element'));

      // Вложенные композиторы: choice внутри sequence — обычное дело.
      for (const nested of ['sequence', 'choice', 'all']) {
        for (const inner of children(group, nested)) {
          result.push(...children(inner, 'element'));
        }
      }
    }
  }

  return result;
}

/**
 * Встроенный тип по цепочке `xs:restriction`: `tYear → xs:gYear`.
 * Свои типы схемы Минстроя почти всегда — ограничения над встроенными.
 */
function baseTypeName(
  typeName: string | null,
  registry: SchemaRegistry,
  depth = 0
): string | null {
  if (!typeName || depth > 8) return typeName;

  const simple = registry.simpleTypes.get(typeName.split(':').pop() ?? typeName);
  const restriction = simple ? child(simple, 'restriction') : null;
  const base = restriction ? attr(restriction, 'base') : null;

  return base ? baseTypeName(base, registry, depth + 1) : typeName;
}

/** Тип значения по XSD: по нему выбирается виджет формы. */
function kindOfType(
  type: string | null,
  hasChildren: boolean
): { kind: FieldKindName; format?: string } {
  if (hasChildren) return { kind: FIELD_KIND.string };

  const name = (type ?? '').trim().toLowerCase();

  if (!name) return { kind: FIELD_KIND.string };

  if (/(^|:)(int|integer|long|short|decimal|double|float|bytedinteger|unsignedint|unsignedlong|unsignedshort|nonnegativeinteger|positiveinteger|negativeinteger|byte)$/.test(name)) {
    return { kind: FIELD_KIND.number };
  }

  if (/(^|:)(date|datetime|time)$/.test(name)) return { kind: FIELD_KIND.date, format: 'date' };
  if (/(^|:)(boolean)$/.test(name)) return { kind: FIELD_KIND.boolean };
  if (/snils/.test(name)) return { kind: FIELD_KIND.string, format: 'snils' };
  if (/inn/.test(name)) return { kind: FIELD_KIND.string, format: 'inn' };

  return { kind: FIELD_KIND.string };
}

/** `maxLength` ближайшего `xs:simpleType`/`xs:restriction` с ограничением длины. */
function readMaxLength(node: Element | null): number | undefined {
  if (!node) return undefined;

  for (const restriction of children(node, 'restriction')) {
    const length = child(restriction, 'maxLength') ?? child(restriction, 'length');
    const value = length ? Number(attr(length, 'value')) : NaN;

    if (Number.isFinite(value) && value > 0) return value;
  }

  return undefined;
}


/**
 * Идентификатор поля: полный путь, а если он длиннее предела сервера — хвост пути
 * с подбором длины. Совпадения нумеруются: поле терять нельзя, идентификатор —
 * ключ значений в документе.
 */
function uniqueFieldId(
  path: string[],
  used: Set<string>,
  note: (text: string) => void
): string | null {
  const full = path.join('/');

  if (full.length <= LIMITS.fieldId && !used.has(full)) return full;

  // Хвост пути: от трёх сегментов к одному — чем короче, тем больше совпадений.
  for (let take = Math.min(path.length, 3); take >= 1; take -= 1) {
    const candidate = path.slice(-take).join('/');

    if (candidate.length <= LIMITS.fieldId && !used.has(candidate)) return candidate;
  }

  const base = path[path.length - 1].slice(0, LIMITS.fieldId - 4);

  for (let index = 2; index < 100; index += 1) {
    const candidate = `${base}~${index}`;

    if (!used.has(candidate)) return candidate;
  }

  note(`Поле «${full.slice(0, 60)}…» пропущено: не удалось построить идентификатор.`);

  return null;
}

/**
 * Собирает каталог полей из XSD: обход от корневого элемента по вложенным
 * `xs:element` до глубины 64, путь в XML — имена элементов через `/`.
 */
export function generateManifest(
  xsd: string,
  options: GenerateManifestOptions = {}
): GeneratedManifest {
  const parser = new DOMParser();
  const document = parser.parseFromString(xsd, 'application/xml');
  const parseError = document.getElementsByTagName('parsererror')[0];

  if (parseError) {
    throw new Error(`XSD не разбирается как XML: ${parseError.textContent?.slice(0, 200) ?? ''}`);
  }

  const schema = document.documentElement;

  if (localName(schema) !== 'schema') {
    throw new Error('Это не XSD: корневой элемент файла — не xs:schema.');
  }

  const notes: string[] = [];
  // Замечаний может быть много одинаковых: показываем каждое один раз.
  const note = (text: string) => {
    if (!notes.includes(text) && notes.length < 50) notes.push(text);
  };
  const fields: GeneratedField[] = [];
  const usedIds = new Set<string>();

  // Корневой элемент: глобальный xs:element; если их несколько — говорим об этом.
  const globals = children(schema, 'element');

  if (globals.length === 0) {
    throw new Error('В схеме нет глобального xs:element: каталог полей не из чего строить.');
  }

  if (globals.length > 1) {
    note(
      `В схеме ${globals.length} глобальных элементов: каталог собран по первому — «${attr(globals[0], 'name') ?? ''}».`
    );
  }

  // Корень выбирает администратор: имя элемента схемы. Клиент повторяет правило
  // сервера — неизвестное имя означает весь каталог верхнего уровня с замечанием.
  const roots = options.rootElement
    ? globals.filter(
        (element) =>
          (attr(element, 'name') ?? '').toLowerCase() === options.rootElement!.trim().toLowerCase() ||
          (readDocumentation(element) ?? '').toLowerCase() === options.rootElement!.trim().toLowerCase()
      )
    : globals;

  if (options.rootElement && roots.length === 0) {
    note(
      `В схеме нет элемента «${options.rootElement.trim()}»: показан весь каталог верхнего уровня.`
    );
  }

  const registry = buildRegistry(schema);

  const walk = (element: Element, path: string[], depth: number, seen: Set<string>) => {
    if (fields.length >= LIMITS.maxFields) return;

    // xs:element ref="/…" — объявление лежит отдельно: разворачиваем по имени.
    const reference = attr(element, 'ref')?.split(':').pop();
    const declared = reference ? registry.elements.get(reference) : undefined;
    const source = declared ?? element;
    const name = attr(source, 'name');

    if (!name) {
      if (reference) note(`Ссылка «${reference}» не найдена среди глобальных элементов.`);
      return;
    }

    const here = [...path, name];
    const xmlPath = here.join('/');
    const typeName = attr(source, 'type')?.split(':').pop();
    const typeNode =
      (typeName ? registry.complexTypes.get(typeName) : undefined) ?? child(source, 'complexType');
    const simpleNode =
      child(source, 'simpleType') ?? (attr(source, 'type') ? elementByType(source, registry) : null);
    const inner = typeNode ? contentOf(typeNode, registry, new Set()) : particleElements(source);
    const isLeaf = inner.length === 0;

    if (xmlPath.length > LIMITS.xmlPath) {
      note(`Поле «${xmlPath.slice(0, 60)}…» пропущено: путь длиннее ${LIMITS.xmlPath} символов.`);
      return;
    }

    // Составной узел — только контейнер: форма строится по листьям, иначе
    // в ней появятся поля-заглушки без значений.
    if (!isLeaf) {
      if (depth >= 64) {
        note(`Ветка «${xmlPath.slice(0, 60)}…» глубже 64 уровней — не разобрана.`);
        return;
      }

      for (const next of inner) walk(next, here, depth + 1, seen);
      return;
    }

    const fieldId = uniqueFieldId(here, usedIds, note);

    if (!fieldId) return;

    usedIds.add(fieldId);

    const kind = kindOfType(baseTypeName(attr(source, 'type'), registry), false);
    const label = readDocumentation(source) ?? name;
    const maxLength = readMaxLength(simpleNode) ?? readMaxLength(
      attr(source, 'type') ? registry.simpleTypes.get(attr(source, 'type')!.split(':').pop() ?? '') ?? null : null
    );
    const field: GeneratedField = {
      fieldId,
      label: label.slice(0, LIMITS.label),
      kind: kind.kind,
      required: attr(element, 'minOccurs') !== '0' && attr(source, 'minOccurs') !== '0',
      sortOrder: fields.length + 1,
      xmlPath,
    };

    if (kind.format) field.format = kind.format.slice(0, LIMITS.format);
    if (maxLength && kind.kind === FIELD_KIND.string) field.maxLength = maxLength;

    fields.push(field);
  };

  for (const root of roots.length > 0 ? roots : globals) walk(root, [], 0, new Set());

  if (fields.length === 0) {
    throw new Error('В схеме не нашлось ни одного простого поля: каталог получился пустым.');
  }

  if (fields.length >= LIMITS.maxFields) {
    note(
      `Каталог ограничен ${LIMITS.maxFields} полями: в схеме их больше, остальные не попали в форму.`
    );
  }

  return {
    schemaCode: options.schemaCode,
    version: 1,
    generatedAt: new Date().toISOString(),
    fields,
    notes,
  };
}


/** Глобальный `xs:simpleType` по имени, если поле ссылается на тип схемы. */
function elementByType(element: Element, registry: SchemaRegistry): Element | null {
  const name = attr(element, 'type')?.split(':').pop();

  return name ? (registry.simpleTypes.get(name) ?? null) : null;
}

/** Описание поля из `xs:annotation/xs:documentation`, если оно есть. */
function readDocumentation(element: Element): string | null {
  const annotation = child(element, 'annotation');
  const documentation = annotation ? child(annotation, 'documentation') : null;
  const text = documentation?.textContent?.replace(/\s+/g, ' ').trim();

  return text ? text : null;
}

/** Проверка собранного каталога: те же пределы, что у сервера. */
export function validateManifest(manifest: GeneratedManifest): string[] {
  const problems: string[] = [];

  if (manifest.fields.length === 0) problems.push('Каталог полей пуст.');

  if (manifest.fields.length > LIMITS.maxFields) {
    problems.push(`Полей больше ${LIMITS.maxFields}: сервер откажет в приёме.`);
  }

  return problems;
}

/** Пределы вынесены наружу: форма показывает их в подсказках. */
export const MANIFEST_LIMITS = LIMITS;
