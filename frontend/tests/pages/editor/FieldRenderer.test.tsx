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
});
