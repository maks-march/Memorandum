import { describe, expect, it } from 'vitest';
import type { FormField, FormSection } from '@/api';
import {
  groupSectionFields,
  isAttachmentField,
  isSectionComplete,
  isValueFilled,
  parseSectionJson,
  readFieldValue,
  storageFieldKey,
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
});
