import { render, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { clearSchemaCaches, type FormField, type FormManifest } from '@/api';
import { DocumentEditorPage } from '@/pages/DocumentEditorPage/DocumentEditorPage';

vi.mock('@/components/layout/DashboardLayout/DashboardLayout', () => ({
  useDashboardUser: () => ({
    id: 1,
    email: 'admin@example.ru',
    fullName: 'Администратор',
    role: 'OrgAdmin',
    isServiceAdmin: true,
    organizationId: 1,
  }),
}));

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function makeField(overrides: Partial<FormField>): FormField {
  return {
    fieldId: 'Construction.Field',
    section: 'construction',
    label: 'Поле',
    kind: 'String',
    required: false,
    dictionary: null,
    format: null,
    hint: null,
    group: 'Construction',
    xmlPath: '/Construction/Field',
    sortOrder: 1,
    ...overrides,
  };
}

const SAMPLE_MANIFEST: FormManifest = {
  schemaCode: '01.07',
  schemaTitle: 'Редакция 01.07',
  version: 'hash-v3',
  manifestSha256: 'hash-v3',
  repeatablePaths: [
    '/Construction/ObjectDescription/NonIndustrialObject/ObjectParts/ObjectPart',
    '/Construction/ObjectDescription/NonIndustrialObject/ObjectParts/ObjectPart/TechnicalEconomicIndicators/MainTEI',
    '/Construction/DesignerNote',
    '/Construction/DesignerNote/Text',
  ],
  defaultValues: { '/Construction/Meta/File/Version': '4.01' },
  choiceSpecs: [
    {
      parentPath: '/Construction/ObjectDescription',
      repeatable: false,
      required: true,
      branches: [
        { id: 'NonIndustrialObject', label: 'Непроизводственный объект', elements: ['NonIndustrialObject'] },
        { id: 'IndustrialObject', label: 'Производственный объект', elements: ['IndustrialObject'] },
        { id: 'LinearObject', label: 'Линейный объект', elements: ['LinearObject'] },
      ],
    },
    {
      parentPath: '/Construction/ObjectDescription/NonIndustrialObject',
      repeatable: false,
      required: true,
      branches: [
        {
          id: 'FireDangerCategory+ResponsibilityLevel',
          label: 'Категория пожарной опасности (+1)',
          elements: ['FireDangerCategory', 'ResponsibilityLevel'],
        },
        {
          id: 'ObjectParts',
          label: 'Сведения о составных частях объекта',
          elements: ['ObjectParts'],
        },
      ],
    },
    {
      parentPath: '/Construction/Owner',
      repeatable: false,
      required: true,
      branches: [
        { id: 'Organization', label: 'Российское юридическое лицо', elements: ['Organization'] },
        { id: 'ForeignOrganization', label: 'Иностранное юридическое лицо', elements: ['ForeignOrganization'] },
      ],
    },
  ],
  patterns: {
    '/Construction/ObjectDescription/NonIndustrialObject/Address/Region': '[0-9]{2}',
  },
  fields: [],
  sections: [],
};

const FIELDS: FormField[] = [
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Name',
    label: 'Наименование объекта',
    group: 'Construction.ObjectDescription.NonIndustrialObject',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Name',
    required: true,
    sortOrder: 1,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Country',
    label: 'Страна',
    kind: 'String',
    maxLength: 500,
    group: 'Construction.ObjectDescription.NonIndustrialObject.Address',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/Country',
    sortOrder: 2,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.Address.Region',
    label: 'Код субъекта РФ',
    hint: 'Код субъекта РФ — 2 цифры',
    group: 'Construction.ObjectDescription.NonIndustrialObject.Address',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/Address/Region',
    required: true,
    sortOrder: 3,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.MainTEI.Name',
    label: 'Наименование основного ТЭП',
    group: 'Construction.ObjectDescription.NonIndustrialObject.MainTEI',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/MainTEI/Name',
    sortOrder: 3.1,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.AdditionalTEI.Name',
    label: 'Наименование доп. ТЭП',
    group: 'Construction.ObjectDescription.NonIndustrialObject.AdditionalTEI',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/AdditionalTEI/Name',
    sortOrder: 3.2,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.FireDangerCategory',
    label: 'Категория пожарной опасности',
    group: 'Construction.ObjectDescription.NonIndustrialObject',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/FireDangerCategory',
    sortOrder: 4,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.NonIndustrialObject.ObjectParts.ObjectPart.TechnicalEconomicIn~115',
    label: 'Наименование показателя части',
    group: 'Construction.ObjectDescription.NonIndustrialObject.ObjectParts.ObjectPart.TechnicalEconomicIndicato',
    xmlPath: '/Construction/ObjectDescription/NonIndustrialObject/ObjectParts/ObjectPart/TechnicalEconomicIndicators/MainTEI/Name',
    sortOrder: 5,
  }),
  makeField({
    fieldId: 'Construction.ObjectDescription.IndustrialObject.Name',
    label: 'Наименование производственного объекта',
    group: 'Construction.ObjectDescription.IndustrialObject',
    xmlPath: '/Construction/ObjectDescription/IndustrialObject/Name',
    required: true,
    sortOrder: 6,
  }),
  makeField({
    fieldId: 'Construction.Owner.Organization.FullName',
    label: 'Полное наименование РФ',
    group: 'Construction.Owner.Organization',
    xmlPath: '/Construction/Owner/Organization/FullName',
    sortOrder: 7,
  }),
  makeField({
    fieldId: 'Construction.Owner.ForeignOrganization.Address.Region',
    label: 'Регион иностранной организации',
    group: 'Construction.Owner.ForeignOrganization.Address',
    xmlPath: '/Construction/Owner/ForeignOrganization/Address/Region',
    sortOrder: 8,
  }),
  makeField({
    fieldId: 'Construction.DesignerNote.Text.#text',
    label: 'Текст примечания',
    kind: 'Text',
    group: 'Construction.DesignerNote.Text',
    xmlPath: '/Construction/DesignerNote/Text/#text',
    sortOrder: 9,
  }),
];

SAMPLE_MANIFEST.fields = FIELDS;
SAMPLE_MANIFEST.sections = [
  { code: 'construction', title: 'Пояснительная записка', order: 1, fields: FIELDS },
];

describe('DocumentEditorPage generic XSD choice & spec behavior', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearSchemaCaches();
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockImplementation(async (input, init) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      const method = (init?.method ?? 'GET').toUpperCase();
      if (url.includes('/api/v1/auth/csrf')) return jsonResponse({ token: 'csrf-token' });
      if (url.includes('/api/v1/schema-versions') && !url.includes('/form-manifest')) {
        return jsonResponse([
          {
            code: '01.07',
            title: 'Редакция 01.07',
            effectiveFrom: '2026-01-01',
            isDefault: true,
            kind: 'explanatory-note',
            kindTitle: 'Пояснительная записка',
          },
          {
            code: '01.08',
            title: 'Редакция 01.08',
            effectiveFrom: '2026-06-01',
            isDefault: false,
            kind: 'explanatory-note',
            kindTitle: 'Пояснительная записка',
          },
        ]);
      }
      if (url.includes('/api/v1/documents/1/attachments')) return jsonResponse([]);
      if (url.includes('/api/v1/documents/1/checks')) return jsonResponse([]);
      if (url.includes('/api/v1/documents/1') && method === 'PATCH' && !url.includes('/object')) {
        const body =
          typeof init?.body === 'string'
            ? (JSON.parse(init.body) as { title?: string; schemaCode?: string; kind?: string })
            : {};
        return jsonResponse({
          document: {
            id: 1,
            projectId: 1,
            projectName: 'ЖК Северный',
            title: body.title ?? 'ПЗ №1',
            schemaCode: body.schemaCode ?? '01.07',
            kind: body.kind ?? 'explanatory-note',
            status: 'draft',
            updatedAt: '2026-12-24T12:05:00Z',
          },
          object: {
            objectName: 'Жилой дом',
            workType: 'Construction',
            objectKind: 'NonIndustrial',
            addressText: 'г. Екатеринбург',
            regionCode: '66',
            oktmoCode: '65701000',
            oktmoName: 'Екатеринбург',
          },
          participants: [],
          sections: [],
        });
      }
      if (url.includes('/api/v1/documents/1')) {
        return jsonResponse({
          document: {
            id: 1,
            projectId: 1,
            projectName: 'ЖК Северный',
            title: 'ПЗ №1',
            schemaCode: '01.07',
            kind: 'explanatory-note',
            status: 'draft',
            updatedAt: '2026-12-24T12:00:00Z',
          },
          object: {
            objectName: 'Жилой дом',
            workType: 'Construction',
            objectKind: 'NonIndustrial',
            addressText: 'г. Екатеринбург',
            regionCode: '66',
            oktmoCode: '65701000',
            oktmoName: 'Екатеринбург',
          },
          participants: [],
          sections: [
            {
              code: 'construction',
              title: 'Пояснительная записка',
              dataJson: JSON.stringify({
                ObjectDescription: {
                  NonIndustrialObject: {
                    Name: 'ЖК Северный',
                    Address: { Country: 'Российская Федерация', Region: '66' },
                    ObjectParts: {
                      ObjectPart: [
                        {
                          TechnicalEconomicIndicators: {
                            MainTEI: [{ Name: 'Общая площадь секции 1' }],
                          },
                        },
                      ],
                    },
                  },
                },
                DesignerNote: [{ Text: [{ '#text': 'Сметное примечание' }] }],
              }),
            },
          ],
        });
      }
      if (url.includes('/form-manifest')) return jsonResponse(SAMPLE_MANIFEST);
      return jsonResponse({});
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('не дублирует переключатель ветки внутри Описание объекта, переключает по Тип объекта, рендерит универсальные xs:choice и mixed #text', async () => {
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={['/documents/1/edit']}>
        <Routes>
          <Route path="/documents/:id/edit" element={<DocumentEditorPage />} />
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(document.getElementById('section-construction')).not.toBeNull();
    });
    const sectionEl = document.getElementById('section-construction')!;
    const form = within(sectionEl);

    // Редактируемое поле «Название документа» отображается и сохраняет новое имя через PATCH /api/v1/documents/1
    const titleInput = document.querySelector<HTMLInputElement>('input[name="documentTitle"]');
    expect(titleInput).not.toBeNull();
    expect(titleInput!.value).toBe('ПЗ №1');
    await user.clear(titleInput!);
    await user.type(titleInput!, 'ПЗ Корпус 2 (обновлённая)');
    await user.tab();
    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('/api/v1/documents/1'),
        expect.objectContaining({ method: 'PATCH' })
      );
    });

    // Нет захардкоженного дублирующего переключателя «Ветка описания объекта:»
    expect(form.queryByText(/Ветка описания объекта/i)).not.toBeInTheDocument();

    // «Описание объекта» по умолчанию открыто -> виден «Непроизводственный объект», но не «Производственный объект»
    expect(form.getByText('Непроизводственный объект')).toBeInTheDocument();
    expect(form.queryByText('Производственный объект')).not.toBeInTheDocument();

    // Переключаем верхний радио «Тип объекта *» на «Производственный» -> ветка мгновенно меняется
    await user.click(form.getByLabelText('Производственный'));
    expect(form.getByText('Производственный объект')).toBeInTheDocument();
    expect(form.queryByText('Непроизводственный объект')).not.toBeInTheDocument();

    // Возвращаем «Непроизводственный» и раскрываем блок
    await user.click(form.getByLabelText('Непроизводственный'));
    await user.click(form.getByRole('button', { name: /Непроизводственный объект/i }));

    // Регрессия: виртуальная обёртка «Технико-экономические показатели (ТЭП)» НЕ должна дублировать
    // переключатель «Вариант заполнения» родителя NonIndustrialObject (должен быть строго 1 переключатель).
    await user.click(form.getByRole('button', { name: /Технико-экономические показатели/i }));
    expect(form.getAllByRole('radio', { name: 'Части объекта' })).toHaveLength(1);

    // Внутри «Адрес»: «Страна» — однострочный <input>, а не <textarea>; неверный Region даёт мгновенную pattern-ошибку
    await user.click(form.getByRole('button', { name: /^Адрес/i }));
    const countryInput = form.getByLabelText(/^Страна$/i);
    expect(countryInput.tagName).toBe('INPUT');
    const regionInput = form.getByLabelText(/Код субъекта РФ/i);
    await user.clear(regionInput);
    await user.type(regionInput, 'AB');
    expect(form.getByText(/Неверный формат: Код субъекта РФ — 2 цифры/i)).toBeInTheDocument();
    await user.clear(regionInput);
    await user.type(regionInput, '66');
    expect(form.queryByText(/Неверный формат:/i)).not.toBeInTheDocument();

    // Универсальный переключатель xs:choice внутри NonIndustrialObject: автовыбраны «Части объекта», т.к. ObjectParts заполнен
    const partsRadio = form.getByRole('radio', { name: 'Части объекта' });
    expect(partsRadio).toHaveAttribute('aria-checked', 'true');
    await user.click(form.getByRole('button', { name: /Части объекта/i }));
    await user.click(form.getByRole('button', { name: /Часть объекта/i }));
    const teiButtons = form.getAllByRole('button', { name: /Технико-экономические показатели/i });
    await user.click(teiButtons[teiButtons.length - 1]);
    const mainTeiButtons = form.getAllByRole('button', { name: /Основные ТЭП/i });
    await user.click(mainTeiButtons[mainTeiButtons.length - 1]);
    expect(form.getByDisplayValue('Общая площадь секции 1')).toBeInTheDocument();

    // Универсальный xs:choice Owner (Российская / Иностранная организация)
    await user.click(form.getByRole('button', { name: /Правообладатель/i }));
    const foreignRadio = form.getByRole('radio', { name: 'Иностранная организация' });
    await user.click(foreignRadio);
    expect(foreignRadio).toHaveAttribute('aria-checked', 'true');
    await user.click(form.getByRole('button', { name: /Иностранная организация/i }));
    expect(form.getAllByRole('button', { name: /^Адрес/i }).length).toBeGreaterThanOrEqual(2);

    // mixed="true" поле DesignerNote/Text/#text рендерится как <textarea> с загруженным текстом
    await user.click(form.getByRole('button', { name: /Примечание разработчика/i }));
    await user.click(form.getByRole('button', { name: /^Текст/i }));
    const mixedArea = form.getByDisplayValue('Сметное примечание');
    expect(mixedArea.tagName).toBe('TEXTAREA');
  });

  it('поддерживает выбор XML-схемы, ссылку «История версий» и переход по xmlPath к составному блоку', async () => {
    const user = userEvent.setup();
    const scrollSpy = vi.fn();
    Element.prototype.scrollIntoView = scrollSpy;

    render(
      <MemoryRouter initialEntries={['/documents/1/edit?section=construction&xmlPath=%2FConstruction%5B1%5D%2FDesignerNote%5B1%5D']}>
        <Routes>
          <Route path="/documents/:id/edit" element={<DocumentEditorPage />} />
          <Route path="/documents/:id/versions" element={<div>История версий экран</div>} />
        </Routes>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(document.getElementById('section-construction')).not.toBeNull();
    });

    // Переход по xmlPath автоматически раскрывает блок «Примечание разработчика» и прокручивает к нему
    await waitFor(() => {
      const noteCard = document.getElementById('group-construction-DesignerNote');
      expect(noteCard).not.toBeNull();
      const toggleBtn = noteCard!.querySelector('button[aria-expanded]');
      expect(toggleBtn).toHaveAttribute('aria-expanded', 'true');
      expect(scrollSpy).toHaveBeenCalled();
    });

    // В шапке метаданных есть выбор схемы и ссылка на историю версий
    const schemaSelect = document.querySelector<HTMLSelectElement>('select[name="schemaCode"]');
    expect(schemaSelect).not.toBeNull();
    await user.selectOptions(schemaSelect!, 'explanatory-note::01.08');

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledWith(
        expect.stringContaining('/api/v1/documents/1'),
        expect.objectContaining({
          method: 'PATCH',
          body: expect.stringContaining('"schemaCode":"01.08"'),
        })
      );
    });

    const historyLink = document.querySelector<HTMLAnchorElement>('a[href="/documents/1/versions"]');
    expect(historyLink).not.toBeNull();
    await user.click(historyLink!);
    await waitFor(() => {
      expect(document.body.textContent).toContain('История версий экран');
    });
  });
});
