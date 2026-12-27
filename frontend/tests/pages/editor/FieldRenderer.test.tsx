import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { clearSchemaCaches, type FormField } from '@/api';
import { FieldRenderer } from '@/pages/DocumentEditorPage/FieldRenderer';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

function makeField(overrides: Partial<FormField>): FormField {
  return {
    fieldId: 'object.year',
    section: 'object',
    label: 'Год составления',
    kind: 'Number',
    required: true,
    dictionary: null,
    format: null,
    hint: null,
    group: null,
    xmlPath: '/ExplanatoryNote/Year',
    sortOrder: 1,
    ...overrides,
  };
}

describe('FieldRenderer', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    clearSchemaCaches();
    vi.stubGlobal('fetch', fetchMock);
    fetchMock.mockReset();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('передаёт число (number), а не строку, для полей типа Number', async () => {
    const onChange = vi.fn();
    render(
      <FieldRenderer
        field={makeField({ kind: 'Number' })}
        schemaCode="01.07"
        value=""
        readOnly={false}
        attachments={[]}
        onChange={onChange}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );

    const input = screen.getByLabelText(/Год составления/i);
    await userEvent.type(input, '4');
    expect(onChange).toHaveBeenLastCalledWith(4);
  });

  it('запрашивает словарь с учётом schemaCode и показывает текстовое поле при пустом словаре', async () => {
    fetchMock.mockImplementation(async (input) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url;
      if (url.includes('/api/v1/dictionaries/land-categories?schemaCode=01.08')) {
        return jsonResponse([{ code: '01', name: 'Земли населённых пунктов' }]);
      }
      return jsonResponse({ detail: 'Словарь не найден' }, 404);
    });

    const { rerender } = render(
      <FieldRenderer
        field={makeField({
          fieldId: 'object.land',
          label: 'Категория земель',
          kind: 'Reference',
          dictionary: 'land-categories',
        })}
        schemaCode="01.08"
        value=""
        readOnly={false}
        attachments={[]}
        onChange={vi.fn()}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );

    expect(await screen.findByRole('option', { name: 'Земли населённых пунктов' })).toBeInTheDocument();

    rerender(
      <FieldRenderer
        field={makeField({
          fieldId: 'object.missing',
          label: 'Редкий справочник',
          kind: 'Reference',
          dictionary: 'unknown-dict',
        })}
        schemaCode="01.08"
        value=""
        readOnly={false}
        attachments={[]}
        onChange={vi.fn()}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByPlaceholderText('Введите код значения')).toBeInTheDocument();
    });
  });

  it('рендерит «Номер версии схемы» как текстовое поле (а не number-счётчик) и ExportDateTime как datetime-local', () => {
    const { rerender } = render(
      <FieldRenderer
        field={makeField({
          fieldId: 'Construction.Meta.File.Version',
          section: 'construction',
          label: 'Номер версии схемы',
          kind: 'Number',
          xmlPath: '/Construction/Meta/File/Version',
        })}
        schemaCode="01.07"
        value="01.07"
        readOnly={false}
        attachments={[]}
        onChange={vi.fn()}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );
    const verInput = screen.getByLabelText(/Номер версии схемы/i) as HTMLInputElement;
    expect(verInput.type).toBe('text');
    expect(verInput.value).toBe('01.07');

    rerender(
      <FieldRenderer
        field={makeField({
          fieldId: 'Construction.ExportDateTime',
          section: 'construction',
          label: 'Дата и время выгрузки',
          kind: 'Date',
          format: 'datetime',
          xmlPath: '/Construction/ExportDateTime',
        })}
        schemaCode="01.07"
        value="2026-12-24T12:30:00"
        readOnly={false}
        attachments={[]}
        onChange={vi.fn()}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );
    const dtInput = screen.getByLabelText(/Дата и время выгрузки/i) as HTMLInputElement;
    expect(dtInput.type).toBe('datetime-local');
    expect(dtInput.value).toBe('2026-12-24T12:30');
  });

  it('NumericTextInput корректно сохраняет дроби с нулём после точки (56.05 и 56,05) без порчи в 565', async () => {
    let currentValue: unknown = '';
    const onChange = vi.fn((next: unknown) => {
      currentValue = next;
    });

    const { rerender } = render(
      <FieldRenderer
        field={makeField({ fieldId: 'coord.lat', label: 'Широта', kind: 'Number' })}
        schemaCode="01.07"
        value={currentValue}
        readOnly={false}
        attachments={[]}
        onChange={onChange}
        onUploadAttachment={vi.fn()}
        onDeleteAttachment={vi.fn()}
      />
    );

    const input = screen.getByLabelText(/Широта/i) as HTMLInputElement;
    for (const ch of ['5', '6', '.', '0', '5']) {
      await userEvent.type(input, ch);
      rerender(
        <FieldRenderer
          field={makeField({ fieldId: 'coord.lat', label: 'Широта', kind: 'Number' })}
          schemaCode="01.07"
          value={currentValue}
          readOnly={false}
          attachments={[]}
          onChange={onChange}
          onUploadAttachment={vi.fn()}
          onDeleteAttachment={vi.fn()}
        />
      );
    }

    expect(input.value).toBe('56.05');
    expect(currentValue).toBe(56.05);

    await userEvent.clear(input);
    await userEvent.type(input, '12,05');
    expect(currentValue).toBe(12.05);
  });
});
