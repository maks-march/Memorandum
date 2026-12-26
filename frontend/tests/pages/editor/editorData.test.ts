// @vitest-environment node
import { describe, expect, it } from 'vitest';
import type { FormChoiceGroupSpec, FormField, FormManifest, FormSection } from '@/api';
import {
  buildSectionGroupTree,
  clearChoiceBranchElements,
  computeClientFieldErrors,
  countGroupNodeFilled,
  findChoiceSpecForNode,
  findFieldGroupAncestorKeys,
  groupNodeHasErrors,
  groupSectionFields,
  isAttachmentField,
  isGroupNodeComplete,
  isObjectKindChoiceSpec,
  isSectionComplete,
  isValueFilled,
  parseSectionJson,
  readContainerItems,
  readFieldValue,
  relativeStoragePath,
  resolveActiveChoiceBranchId,
  storageFieldKey,
  writeContainerItems,
  writeFieldValue,
} from '@/pages/DocumentEditorPage/editorData';

function makeField(overrides: Partial<FormField>): FormField {
  return {
    fieldId: 'section.field',
    section: 'section',
    label: 'Поле',
    kind: 'String',
    required: false,
    dictionary: null,
    format: null,
    hint: null,
    group: null,
    xmlPath: '/Root/Field',
    sortOrder: 1,
    ...overrides,
  };
}

describe('editorData', () => {
  it('parseSectionJson парсит JSON-объект и отбрасывает массивы/мусор', () => {
    expect(parseSectionJson('{"area":"1200"}')).toEqual({ area: '1200' });
    expect(parseSectionJson(null)).toEqual({});
    expect(parseSectionJson('[1,2,3]')).toEqual({});
    expect(parseSectionJson('{broken')).toEqual({});
  });

  it('storageFieldKey снимает регистронезависимый префикс раздела', () => {
    expect(storageFieldKey('explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName')).toBe(
      'ObjectInfo.ObjectName'
    );
    expect(storageFieldKey('tep', 'tep.area')).toBe('area');
    expect(storageFieldKey('object', 'object/name')).toBe('name');
    expect(storageFieldKey('other', 'Root/Leaf')).toBe('Leaf');
  });

  it('writeFieldValue сохраняет составные XSD-ключи как вложенные JSON-объекты под DocumentFields.TryGet', () => {
    let data = writeFieldValue({}, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName', 'ЖК «Северный»');
    data = writeFieldValue(data, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.TotalArea', '12000');

    expect(data).toEqual({
      ObjectInfo: {
        ObjectName: 'ЖК «Северный»',
        TotalArea: '12000',
      },
    });
    expect(readFieldValue(data, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName')).toBe(
      'ЖК «Северный»'
    );
  });

  it('writeFieldValue удаляет пустые родительские объекты (Нулевое правило Минстроя)', () => {
    const initial = {
      ObjectInfo: {
        ObjectName: 'Дом',
      },
      ExplanatoryNoteNumber: '01-2026',
    };
    const next = writeFieldValue(initial, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName', '');
    expect(next).toEqual({ ExplanatoryNoteNumber: '01-2026' });
    expect('ObjectInfo' in next).toBe(false);
  });

  it('writeFieldValue удаляет устаревшие плоские ключи при перезаписи вложенного пути', () => {
    const legacy = { 'ObjectInfo.ObjectName': 'Старое' };
    const next = writeFieldValue(legacy, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName', 'Новое');
    expect(next).toEqual({ ObjectInfo: { ObjectName: 'Новое' } });
    expect('ObjectInfo.ObjectName' in next).toBe(false);
  });

  it('readFieldValue читает вложенные, полные и короткие ключи', () => {
    expect(readFieldValue({ area: '500' }, 'tep', 'tep.area')).toBe('500');
    expect(readFieldValue({ 'tep.area': '600' }, 'tep', 'tep.area')).toBe('600');
    expect(readFieldValue({ Signers: { SNILS: '123-456-789 01' } }, 'explanatorynote', 'ExplanatoryNote.Signers.SNILS')).toBe(
      '123-456-789 01'
    );
  });

  it('isSectionComplete проверяет обязательные поля, а без обязательных — наличие любого значения', () => {
    const reqSection: FormSection = {
      code: 'object',
      title: 'Объект',
      order: 1,
      fields: [
        makeField({ fieldId: 'object.num', section: 'object', required: true }),
        makeField({ fieldId: 'object.opt', section: 'object', required: false }),
      ],
    };
    expect(isSectionComplete(reqSection, { opt: 'есть' })).toBe(false);
    expect(isSectionComplete(reqSection, { num: '01-2026' })).toBe(true);

    const optSection: FormSection = {
      code: 'extra',
      title: 'Прочее',
      order: 2,
      fields: [makeField({ fieldId: 'extra.note', section: 'extra', required: false })],
    };
    expect(isSectionComplete(optSection, {})).toBe(false);
    expect(isSectionComplete(optSection, { note: 'текст' })).toBe(true);
  });

  it('isValueFilled и groupSectionFields и isAttachmentField работают корректно', () => {
    expect(isValueFilled('')).toBe(false);
    expect(isValueFilled('   ')).toBe(false);
    expect(isValueFilled([])).toBe(false);
    expect(isValueFilled(false)).toBe(true);
    expect(isValueFilled(0)).toBe(true);
    expect(isValueFilled(['x'])).toBe(true);

    const grouped = groupSectionFields([
      makeField({ fieldId: 'a', sortOrder: 2, group: 'Блок 1' }),
      makeField({ fieldId: 'b', sortOrder: 1, group: 'Блок 1' }),
      makeField({ fieldId: 'c', sortOrder: 3, group: null }),
    ]);
    expect(grouped).toHaveLength(2);
    expect(grouped[0].fields.map((f) => f.fieldId)).toEqual(['b', 'a']);
    expect(grouped[1].groupName).toBeNull();
  });

  it('writeFieldValue перезаписывает XML-импортированное вложенное поле без отката к старому значению', () => {
    const imported = {
      ExplanatoryNote: {
        ObjectInfo: {
          ObjectName: 'Старое значение из XML',
        },
      },
    };
    expect(
      readFieldValue(imported, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName')
    ).toBe('Старое значение из XML');

    const edited = writeFieldValue(
      imported,
      'explanatorynote',
      'ExplanatoryNote.ObjectInfo.ObjectName',
      'Новое значение'
    );
    expect(
      readFieldValue(edited, 'explanatorynote', 'ExplanatoryNote.ObjectInfo.ObjectName')
    ).toBe('Новое значение');
    expect('ExplanatoryNote' in edited).toBe(false);
  });

  it('isAttachmentField распознаёт format="file" и файловые поля', () => {
    expect(isAttachmentField(makeField({ fieldId: 'basis.doc', format: 'file' }))).toBe(true);
    expect(isAttachmentField(makeField({ fieldId: 'basis.fileName' }))).toBe(true);
    expect(isAttachmentField(makeField({ fieldId: 'tep.area', label: 'Площадь' }))).toBe(false);
  });

  it('buildSectionGroupTree раскладывает пути XSD (как ExplanatoryNoteEstimate) в дерево блоков и подблоков', () => {
    const fields: FormField[] = [
      makeField({
        fieldId: 'Construction.ExportDateTime',
        section: 'construction',
        group: 'Construction',
        sortOrder: 1,
        required: true,
      }),
      makeField({
        fieldId: 'Construction.Meta.Soft.Name',
        section: 'construction',
        group: 'Construction.Meta.Soft',
        sortOrder: 2,
        required: true,
      }),
      makeField({
        fieldId: 'Construction.Meta.File.Type',
        section: 'construction',
        group: 'Construction.Meta.File',
        sortOrder: 3,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Region',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject.Address',
        sortOrder: 4,
        required: true,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates.Latitude',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates',
        sortOrder: 5,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone.SubRegionCode',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone',
        sortOrder: 6,
      }),
    ];

    const tree = buildSectionGroupTree('construction', fields);

    // Прямые поля корня "Construction" попадают в rootFields, а не в отдельный подблок
    expect(tree.rootFields.map((f) => f.fieldId)).toEqual(['Construction.ExportDateTime']);
    // На верхнем уровне только Meta и ObjectDescription (префикс Construction снят, названия локализованы)
    expect(tree.groups.map((g) => g.rawName)).toEqual(['Meta', 'ObjectDescription']);
    expect(tree.groups.map((g) => g.title)).toEqual(['Метаданные', 'Описание объекта']);
    expect(tree.groups[0].children.map((c) => c.title)).toEqual(['Программный комплекс', 'Файл']);
    expect(tree.groups[0].totalFieldsCount).toBe(2);

    const nonInd = tree.groups[1].children[0];
    expect(nonInd.title).toBe('Непроизводственный объект');
    const addr = nonInd.children[0];
    expect(addr.title).toBe('Адрес');
    expect(addr.fields).toHaveLength(1);
    expect(addr.children.map((c) => c.title)).toEqual(['Координаты', 'Ценовая зона']);
    expect(addr.totalFieldsCount).toBe(3);

    // Цепочка предков для авто-раскрытия при переходе к ошибке валидации
    expect(
      findFieldGroupAncestorKeys(
        tree.groups,
        'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates.Latitude'
      )
    ).toEqual([
      'ObjectDescription',
      'ObjectDescription.NonIndustrialObject',
      'ObjectDescription.NonIndustrialObject.Address',
      'ObjectDescription.NonIndustrialObject.Address.Coordinates',
    ]);

    // Подсчёт заполненности и ошибок по поддереву
    const values = writeFieldValue(
      {},
      'construction',
      'Construction.ObjectDescription.NonIndustrialObject.Address.Region',
      '66'
    );
    expect(countGroupNodeFilled(tree.groups[1], 'construction', values)).toBe(1);
    expect(isGroupNodeComplete(tree.groups[1], 'construction', values)).toBe(true);
    expect(
      groupNodeHasErrors(tree.groups[1], 'construction', {
        'construction::construction.objectdescription.nonindustrialobject.address.coordinates.latitude':
          'Неверное число',
      })
    ).toBe(true);
  });

  it('buildSectionGroupTree сохраняет обычные русские названия групп с пробелами плоскими', () => {
    const fields: FormField[] = [
      makeField({ fieldId: 'sec.a', section: 'sec', group: 'Общие сведения (п. 1.2)', sortOrder: 1 }),
      makeField({ fieldId: 'sec.b', section: 'sec', group: 'Общие сведения (п. 1.2)', sortOrder: 2 }),
    ];
    const tree = buildSectionGroupTree('sec', fields);
    expect(tree.rootFields).toHaveLength(0);
    expect(tree.groups).toHaveLength(1);
    expect(tree.groups[0].title).toBe('Общие сведения (п. 1.2)');
    expect(tree.groups[0].children).toHaveLength(0);
    expect(tree.groups[0].fields).toHaveLength(2);
  });

  it('фильтрует ветки ObjectDescription по типу объекта, помечает повторяемые блоки и объединяет ТЭП', () => {
    const fields: FormField[] = [
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Name',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject',
        xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Name',
        sortOrder: 1,
        required: true,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.MainTEI.Name',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject.MainTEI',
        xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/MainTEI/Name',
        sortOrder: 2,
        required: true,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.NonIndustrialObject.AdditionalTEI.Name',
        section: 'construction',
        group: 'Construction.ObjectDescription.NonIndustrialObject.AdditionalTEI',
        xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/AdditionalTEI/Name',
        sortOrder: 3,
      }),
      makeField({
        fieldId: 'Construction.ObjectDescription.IndustrialObject.Name',
        section: 'construction',
        group: 'Construction.ObjectDescription.IndustrialObject',
        xmlPath: '/Construction/ObjectDescription/IndustrialObject/Name',
        sortOrder: 4,
        required: true,
      }),
    ];

    const tree = buildSectionGroupTree('construction', fields, {
      activeObjectBranch: 'NonIndustrialObject',
      repeatablePaths: [
        '/Construction/ObjectDescription/NonIndustrialObject/MainTEI',
        '/Construction/ObjectDescription/NonIndustrialObject/AdditionalTEI',
      ],
    });

    const objDesc = tree.groups[0];
    expect(objDesc.children.map((c) => c.rawName)).toEqual(['NonIndustrialObject']);
    const nonInd = objDesc.children[0];
    expect(nonInd.children).toHaveLength(1);
    expect(nonInd.children[0].virtualGroup).toBe(true);
    expect(nonInd.children[0].title).toBe('Технико-экономические показатели (ТЭП)');
    expect(nonInd.children[0].children.map((c) => ({ name: c.rawName, rep: c.repeatable, min: c.minItems }))).toEqual([
      { name: 'MainTEI', rep: true, min: 1 },
      { name: 'AdditionalTEI', rep: true, min: 0 },
    ]);

    // Чтение/запись массива повторяемого блока
    const updated = writeContainerItems({}, 'ObjectDescription.NonIndustrialObject.MainTEI', [
      { Name: 'Площадь' },
      { Name: 'Объём' },
    ]);
    expect(readContainerItems(updated, 'ObjectDescription.NonIndustrialObject.MainTEI')).toEqual([
      { Name: 'Площадь' },
      { Name: 'Объём' },
    ]);
  });

  it('computeClientFieldErrors ловит ошибки сроков строительства, координат и частично заполненной ценовой зоны', () => {
    const section: FormSection = {
      code: 'construction',
      title: 'ПЗ',
      order: 1,
      fields: [
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates.BeginDate',
          section: 'construction',
          label: 'Дата начала работ',
          kind: 'Date',
          group: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/ConstructionDates/BeginDate',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates.EndDate',
          section: 'construction',
          label: 'Дата окончания работ',
          kind: 'Date',
          group: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/ConstructionDates/EndDate',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates.OperationDate',
          section: 'construction',
          label: 'Дата ввода в эксплуатацию',
          kind: 'Date',
          group: 'Construction.ObjectDescription.NonIndustrialObject.ConstructionDates',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/ConstructionDates/OperationDate',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates.Latitude',
          section: 'construction',
          label: 'Широта',
          kind: 'Number',
          group: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/Coordinates/Latitude',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates.Longitude',
          section: 'construction',
          label: 'Долгота',
          kind: 'Number',
          group: 'Construction.ObjectDescription.NonIndustrialObject.Address.Coordinates',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/Coordinates/Longitude',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone.SubRegionCode',
          section: 'construction',
          label: 'Код подрайона',
          group: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/PriceZone/SubRegionCode',
        }),
        makeField({
          fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone.SubRegionName',
          section: 'construction',
          label: 'Наименование подрайона',
          group: 'Construction.ObjectDescription.NonIndustrialObject.Address.PriceZone',
          xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/PriceZone/SubRegionName',
        }),
      ],
    };

    const data = {
      construction: {
        ObjectDescription: {
          NonIndustrialObject: {
            ConstructionDates: {
              BeginDate: '2026-12-21',
              EndDate: '2026-12-20',
              OperationDate: '2026-12-15',
            },
            Address: {
              Coordinates: { Latitude: 123, Longitude: 60 },
              PriceZone: { SubRegionCode: '00' },
            },
          },
        },
      },
    };

    const errors = computeClientFieldErrors([section], data, 'NonIndustrialObject');
    expect(errors['construction::construction.objectdescription.nonindustrialobject.constructiondates.enddate']).toContain('раньше');
    expect(errors['construction::construction.objectdescription.nonindustrialobject.constructiondates.operationdate']).toContain('раньше');
    expect(errors['construction::construction.objectdescription.nonindustrialobject.address.coordinates.latitude']).toContain('-90');
    expect(errors['construction::construction.objectdescription.nonindustrialobject.address.pricezone.subregionname']).toContain('Заполните');

    // По спецификации XSD (tConstructionDates) все 3 даты опциональны (minOccurs="0"):
    // заполнение только BeginDate НЕ должно требовать EndDate/OperationDate.
    const partialDatesData = {
      construction: {
        ObjectDescription: {
          NonIndustrialObject: {
            ConstructionDates: {
              BeginDate: '2026-07-01',
            },
          },
        },
      },
    };
    const partialErrors = computeClientFieldErrors([section], partialDatesData, 'NonIndustrialObject');
    expect(Object.keys(partialErrors)).toHaveLength(0);
  });

  it('обобщённые choiceSpecs, глубокие пути > 100 символов, email и XSD pattern работают без хардкода', () => {
    const choiceSpecs: FormChoiceGroupSpec[] = [
      {
        parentPath: '/Construction/ObjectDescription',
        repeatable: false,
        required: true,
        branches: [
          { id: 'NonIndustrialObject', label: 'Непроизводственный', elements: ['NonIndustrialObject'] },
          { id: 'IndustrialObject', label: 'Производственный', elements: ['IndustrialObject'] },
          { id: 'LinearObject', label: 'Линейный', elements: ['LinearObject'] },
        ],
      },
      {
        parentPath: '/Construction/Owner',
        repeatable: false,
        required: true,
        branches: [
          { id: 'Organization', label: 'Российская организация', elements: ['Organization'] },
          { id: 'ForeignOrganization', label: 'Иностранная организация', elements: ['ForeignOrganization'] },
        ],
      },
    ];

    expect(isObjectKindChoiceSpec(choiceSpecs[0])).toBe(true);
    expect(isObjectKindChoiceSpec(choiceSpecs[1])).toBe(false);
    expect(findChoiceSpecForNode('construction', 'Owner', choiceSpecs)?.parentPath).toBe('/Construction/Owner');

    const ownerData = { Owner: { ForeignOrganization: { OrgFullName: 'Acme Corp' } } };
    expect(resolveActiveChoiceBranchId(choiceSpecs[1], ownerData, 'Owner', '')).toBe('ForeignOrganization');
    const cleared = clearChoiceBranchElements(ownerData, 'Owner', '', ['ForeignOrganization']);
    expect(cleared).toEqual({});

    // Глубокий путь > 100 символов восстанавливается из xmlPath даже при усечённом field.group
    const deepField = makeField({
      fieldId: 'Construction.ObjectDescription.NonIndustrialObject.ObjectParts.ObjectPart.TechnicalEconomicIndi~115',
      section: 'construction',
      group: 'Construction.ObjectDescription.NonIndustrialObject.ObjectParts.ObjectPart.TechnicalEconomicIndicator',
      xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/ObjectParts/ObjectPart/TechnicalEconomicIndicators/MainTEI/Name',
      label: 'Наименование показателя',
      sortOrder: 1,
    });
    const deepTree = buildSectionGroupTree('construction', [deepField], {
      activeObjectBranch: 'NonIndustrialObject',
      choiceSpecs,
    });
    const teiNode =
      deepTree.groups[0].children[0].children[0].children[0].children[0];
    expect(teiNode.rawName).toBe('TechnicalEconomicIndicators');
    expect(teiNode.children[0].rawName).toBe('MainTEI');

    // Проверка pattern и email по manifest.patterns
    const section: FormSection = {
      code: 'construction',
      title: 'ПЗ',
      order: 1,
      fields: [
        makeField({
          fieldId: 'Construction.Address.Region',
          section: 'construction',
          label: 'Код региона',
          xmlPath: '/Construction/Address/Region',
          hint: 'Код субъекта РФ — 2 цифры',
        }),
        makeField({
          fieldId: 'Construction.Owner.Organization.Email',
          section: 'construction',
          label: 'Email',
          format: 'email',
          xmlPath: '/Construction/Owner/Organization/Email',
        }),
      ],
    };
    const manifest: FormManifest = {
      schemaCode: '01.07',
      schemaTitle: '01.07',
      version: 'v',
      manifestSha256: 'h',
      sections: [section],
      fields: section.fields,
      choiceSpecs,
      patterns: { '/Construction/Address/Region': '[0-9]{2}' },
    };
    const patternErrors = computeClientFieldErrors(
      [section],
      { construction: { Address: { Region: 'ABC' }, Owner: { Organization: { Email: 'bad' } } } },
      'NonIndustrialObject',
      manifest
    );
    expect(patternErrors['construction::construction.address.region']).toContain('2 цифры');
    expect(patternErrors['construction::construction.owner.organization.email']).toContain('электронной почты');
  });

  it('relativeStoragePath возвращает пустую строку при совпадении путей (регрессия счётчиков повторяемых choice)', () => {
    expect(relativeStoragePath('ObjectParts.ObjectPart', 'ObjectParts.ObjectPart')).toBe('');
    expect(relativeStoragePath('ObjectParts.ObjectPart.Name', 'ObjectParts.ObjectPart')).toBe('Name');
    expect(relativeStoragePath('Other', 'ObjectParts')).toBe('Other');
  });
});
