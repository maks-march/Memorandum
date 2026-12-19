import { describe, expect, it } from 'vitest';
import { getStandardSectionFields, STANDARD_SECTION_FIELDS } from '@/pages/DocumentEditorPage/standardSections';

describe('standardSections (XSD 01.06 vs 01.07)', () => {
  it('содержит поля для всех стандартных разделов ПЗ', () => {
    for (const code of Object.keys(STANDARD_SECTION_FIELDS)) {
      const fields = getStandardSectionFields(code, '01.07');
      expect(fields?.length).toBeGreaterThan(0);
    }
  });

  it('показывает ИУЛ в composition только для схемы 01.06', () => {
    const fields0106 = getStandardSectionFields('composition', '01.06') ?? [];
    const fields0107 = getStandardSectionFields('composition', '01.07') ?? [];

    expect(fields0106.some((f) => f.fieldId === 'composition.iulFileName')).toBe(true);
    expect(fields0107.some((f) => f.fieldId === 'composition.iulFileName')).toBe(false);
  });

  it('добавляет Почтовый индекс, Ориентир и Геокриологические условия для 01.07 (и скрывает в 01.06)', () => {
    const object0107 = getStandardSectionFields('object', '01.07') ?? [];
    const object0106 = getStandardSectionFields('object', '01.06') ?? [];
    const climate0107 = getStandardSectionFields('climate', '01.07') ?? [];
    const climate0106 = getStandardSectionFields('climate', '01.06') ?? [];

    expect(object0107.some((f) => f.fieldId === 'object.postIndex')).toBe(true);
    expect(object0107.some((f) => f.fieldId === 'object.landmark')).toBe(true);
    expect(object0106.some((f) => f.fieldId === 'object.postIndex')).toBe(false);

    expect(climate0107.some((f) => f.fieldId === 'climate.geocryologicalConditions')).toBe(true);
    expect(climate0106.some((f) => f.fieldId === 'climate.geocryologicalConditions')).toBe(false);
  });
});
