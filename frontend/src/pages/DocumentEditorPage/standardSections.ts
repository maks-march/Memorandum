import type { FormField } from '@/api';

/**
 * Базовый набор полей разделов пояснительной записки по макету Figma Page 13
 * и справочникам сервера. Применяется ТОЛЬКО для разделов, у которых серверный
 * `form-manifest` вернул пустой `fields: []` (до загрузки и компиляции XSD).
 * Как только администратор загружает XSD-схему, серверный `form-manifest`
 * полностью замещает эти поля автоматически.
 */
function f(
  section: string,
  shortId: string,
  label: string,
  kind: FormField['kind'],
  sortOrder: number,
  opts?: Partial<Pick<FormField, 'required' | 'dictionary' | 'format' | 'hint' | 'group'>>
): FormField {
  return {
    fieldId: `${section}.${shortId}`,
    section,
    label,
    kind,
    required: opts?.required ?? false,
    dictionary: opts?.dictionary ?? null,
    format: opts?.format ?? null,
    hint: opts?.hint ?? null,
    group: opts?.group ?? null,
    xmlPath: `/${section}/${shortId}`,
    sortOrder,
  };
}

export const STANDARD_SECTION_FIELDS: Record<string, FormField[]> = {
  object: [
    f('object', 'explanatoryNoteNumber', 'Шифр пояснительной записки', 'String', 1, {
      required: true,
      group: 'Корневой элемент — пояснительная записка',
    }),
    f('object', 'explanatoryNoteYear', 'Год составления пояснительной записки', 'Number', 2, {
      required: true,
      group: 'Корневой элемент — пояснительная записка',
    }),
    f('object', 'landCategory', 'Категория земель', 'Reference', 3, {
      dictionary: 'land-categories',
      group: 'Дополнительные характеристики объекта',
    }),
    f(
      'object',
      'transportInfrastructure',
      'Принадлежность к объектам транспортной инфраструктуры',
      'Reference',
      4,
      {
        dictionary: 'transport-infrastructure',
        group: 'Дополнительные характеристики объекта',
      }
    ),
    f('object', 'workDuration', 'Продолжительность работ (мес.)', 'Number', 5, {
      group: 'Дополнительные характеристики объекта',
    }),
  ],

  specialists: [
    f('specialists', 'position', 'Должность специалиста НРС', 'Reference', 1, {
      required: true,
      dictionary: 'nrs-positions',
      group: 'Сведения о лицах, подписавших документацию',
    }),
    f('specialists', 'fullName', 'ФИО ответственного специалиста', 'String', 2, {
      required: true,
      group: 'Сведения о лицах, подписавших документацию',
    }),
    f('specialists', 'snils', 'СНИЛС', 'String', 3, {
      format: 'snils',
      group: 'Сведения о лицах, подписавших документацию',
    }),
    f('specialists', 'nrsNumber', 'Реестровый номер НРС / НОПРИЗ', 'String', 4, {
      group: 'Сведения о лицах, подписавших документацию',
    }),
  ],

  basis: [
    f('basis', 'documentType', 'Код типа документа', 'Reference', 1, {
      required: true,
      dictionary: 'document-types',
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'docTitle', 'Наименование документа', 'String', 2, {
      required: true,
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'docNumber', 'Номер документа', 'String', 3, {
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'docDate', 'Дата документа', 'Date', 4, {
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'docAuthor', 'Автор документа', 'String', 5, {
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'fileName', 'Файл документа или файл фрагмента документа', 'String', 6, {
      group: 'Документы-основания проектирования',
    }),
    f('basis', 'financingSource', 'Источник финансирования', 'Reference', 7, {
      dictionary: 'financing-sources',
      group: 'Источники финансирования',
    }),
  ],

  tep: [
    f('tep', 'area', 'Общая площадь (кв. м)', 'String', 1),
    f('tep', 'volume', 'Строительный объём (куб. м)', 'String', 2),
    f('tep', 'indicators', 'Основные технико-экономические показатели', 'Table', 3),
  ],

  composition: [
    f('composition', 'sectionsList', 'Разделы проектной документации', 'Table', 1, {
      group: 'Разделы и подразделы',
    }),
    f('composition', 'fileName', 'Файл документа или файл фрагмента документа', 'String', 2, {
      group: 'Разделы и подразделы',
    }),
  ],

  normatives: [
    f('normatives', 'normativeType', 'Вид нормативного документа', 'Reference', 1, {
      dictionary: 'normative-documents',
      group: 'Перечень нормативных документов',
    }),
    f('normatives', 'items', 'Перечень нормативных документов', 'Table', 2, {
      group: 'Перечень нормативных документов',
    }),
    f('normatives', 'abbreviations', 'Список используемых сокращений', 'Text', 3, {
      group: 'Список используемых сокращений',
    }),
  ],

  surveys: [
    f('surveys', 'reportTitle', 'Наименование отчёта по инженерным изысканиям', 'String', 1, {
      group: 'Отчёты по инженерным изысканиям',
    }),
    f('surveys', 'reportNumber', 'Шифр / номер отчёта', 'String', 2, {
      group: 'Отчёты по инженерным изысканиям',
    }),
    f('surveys', 'reportDate', 'Дата отчёта', 'Date', 3, {
      group: 'Отчёты по инженерным изысканиям',
    }),
    f('surveys', 'organization', 'Исполнитель изысканий', 'String', 4, {
      group: 'Отчёты по инженерным изысканиям',
    }),
    f('surveys', 'fileName', 'Файл документа отчёта', 'String', 5, {
      group: 'Отчёты по инженерным изысканиям',
    }),
  ],

  climate: [
    f('climate', 'climateDistrict', 'Климатический район и подрайон', 'String', 1),
    f('climate', 'snowDistrict', 'Снеговой район', 'String', 2),
    f('climate', 'windDistrict', 'Ветровой район', 'String', 3),
    f('climate', 'seismicity', 'Сейсмичность площадки (баллы)', 'String', 4),
    f('climate', 'geologyConditions', 'Инженерно-геологические и геокриологические условия', 'Text', 5),
  ],

  extra: [
    f('extra', 'assuranceTitle', 'Заголовок', 'String', 1, {
      group: 'Заверение проектной организации',
    }),
    f('extra', 'assuranceContent', 'Содержание', 'Text', 2, {
      hint: 'Если Вы решили заполнить данный блок, обязательно укажите информацию в поле «Содержание». Поле «Заголовок» можно оставить пустым.',
      group: 'Заверение проектной организации',
    }),
    f('extra', 'developerNotes', 'Примечания разработчика', 'Text', 3, {
      group: 'Примечания разработчика',
    }),
    f('extra', 'software', 'Программные продукты', 'Text', 4, {
      group: 'Программные продукты',
    }),
    f('extra', 'patents', 'Патенты', 'Text', 5, {
      group: 'Патенты',
    }),
  ],
};

export function getStandardSectionFields(
  sectionCode: string,
  schemaCode?: string
): FormField[] | undefined {
  const key = sectionCode.toLowerCase();
  const base = STANDARD_SECTION_FIELDS[key];
  if (!base) return undefined;

  const is0106 = schemaCode?.trim() === '01.06';

  if (key === 'composition' && is0106) {
    return [
      ...base,
      f('composition', 'iulFileName', 'Информационно-удостоверяющий лист (ИУЛ)', 'String', 3, {
        group: 'Разделы и подразделы',
      }),
    ];
  }

  if (key === 'object' && !is0106) {
    return [
      ...base,
      f('object', 'postIndex', 'Почтовый индекс', 'String', 6, {
        group: 'Дополнительные характеристики объекта',
      }),
      f('object', 'landmark', 'Ориентир местоположения', 'String', 7, {
        group: 'Дополнительные характеристики объекта',
      }),
    ];
  }

  if (key === 'climate' && !is0106) {
    return [
      ...base,
      f('climate', 'geocryologicalConditions', 'Инженерно-геокриологические условия (I / II / III)', 'String', 6),
    ];
  }

  return base;
}
