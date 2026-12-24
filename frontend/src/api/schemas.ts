import { apiGet, unwrapPaged, type ApiResult, type PagedResponse } from './client';

export interface SchemaVersionItem {
  code: string;
  title: string;
  effectiveFrom: string;
  effectiveTo?: string | null;
  isDefault: boolean;
  kind?: string;
  kindTitle?: string;
}

export interface DocumentKindItem {
  code: string;
  title: string;
}

export type FormFieldKind =
  | 'String'
  | 'Text'
  | 'Number'
  | 'Date'
  | 'Boolean'
  | 'Reference'
  | 'Table';

export interface FormField {
  fieldId: string;
  section: string;
  label: string;
  kind: FormFieldKind;
  required: boolean;
  dictionary: string | null;
  format: string | null;
  hint: string | null;
  group: string | null;
  xmlPath: string;
  sortOrder: number;
  rules?: string | null;
  min?: number | null;
  max?: number | null;
  maxLength?: number | null;
}

export interface FormSection {
  code: string;
  title: string;
  order: number;
  fields: FormField[];
}

export interface FormChoiceBranchSpec {
  id: string;
  label: string;
  elements: string[];
}

export interface FormChoiceGroupSpec {
  parentPath: string;
  repeatable: boolean;
  required: boolean;
  branches: FormChoiceBranchSpec[];
}

export interface FormManifest {
  schemaCode: string;
  schemaTitle: string;
  version: string;
  manifestSha256: string;
  sections: FormSection[];
  fields: FormField[];
  repeatablePaths?: string[] | null;
  defaultValues?: Record<string, string> | null;
  choiceGroups?: Record<string, string[]> | null;
  choiceSpecs?: FormChoiceGroupSpec[] | null;
  patterns?: Record<string, string> | null;
}

export interface DictionaryItem {
  code: string;
  name: string;
  parentCode?: string | null;
}

const manifestCache = new Map<string, FormManifest>();
const dictionaryCache = new Map<string, DictionaryItem[]>();

export function clearSchemaCaches(): void {
  manifestCache.clear();
  dictionaryCache.clear();
}

export async function getSchemaVersions(
  kind?: string
): Promise<ApiResult<SchemaVersionItem[]>> {
  const qs = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const result = await apiGet<SchemaVersionItem[] | PagedResponse<SchemaVersionItem>>(
    `/api/v1/schema-versions${qs}`
  );
  if (!result.ok) return result;
  return { ok: true, data: unwrapPaged(result.data).items };
}

export async function getDocumentKinds(): Promise<ApiResult<DocumentKindItem[]>> {
  const result = await apiGet<DocumentKindItem[] | PagedResponse<DocumentKindItem>>(
    '/api/v1/document-kinds'
  );
  if (!result.ok) return result;
  return { ok: true, data: unwrapPaged(result.data).items };
}

export async function getFormManifest(
  schemaCode: string,
  kind?: string
): Promise<ApiResult<FormManifest>> {
  const cacheKey = `${kind ?? ''}::${schemaCode}`;
  const cached = manifestCache.get(cacheKey);
  if (cached) return { ok: true, data: cached };

  const params = new URLSearchParams();
  if (kind) params.set('kind', kind);
  // Сбрасываем старый HTTP-кеш (304 Not Modified) манифестов без choiceSpecs/patterns/mixed-полей.
  params.set('v', '3');
  const result = await apiGet<FormManifest>(
    `/api/v1/schema-versions/${encodeURIComponent(schemaCode)}/form-manifest?${params.toString()}`,
    { timeoutMs: 20000 }
  );
  if (!result.ok) return result;

  manifestCache.set(cacheKey, result.data);
  return result;
}

export async function getDictionary(
  code: string,
  schemaCode?: string
): Promise<ApiResult<DictionaryItem[]>> {
  const normalizedSchema = schemaCode?.trim() || '';
  const cacheKey = `${normalizedSchema}::${code}`;
  const cached = dictionaryCache.get(cacheKey);
  if (cached) return { ok: true, data: cached };

  const qs = normalizedSchema ? `?schemaCode=${encodeURIComponent(normalizedSchema)}` : '';
  const result = await apiGet<DictionaryItem[] | PagedResponse<DictionaryItem>>(
    `/api/v1/dictionaries/${encodeURIComponent(code)}${qs}`
  );
  if (!result.ok) return result;

  const items = unwrapPaged(result.data).items;
  dictionaryCache.set(cacheKey, items);
  return { ok: true, data: items };
}
