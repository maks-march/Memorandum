import {
  apiDownloadFile,
  apiGet,
  apiGetText,
  apiMutate,
  unwrapPaged,
  type ApiResult,
  type PagedResponse,
} from './client';

export type DocumentStatus = 'draft' | 'verified' | 'has_errors' | 'archived';

export const DOCUMENT_STATUS_LABELS: Record<DocumentStatus, string> = {
  draft: 'Черновик',
  verified: 'Проверен',
  has_errors: 'С ошибками',
  archived: 'Архивирован',
};

export function normalizeDocumentStatus(status: string): DocumentStatus {
  switch (status.toLowerCase()) {
    case 'verified':
      return 'verified';
    case 'haserrors':
    case 'has_errors':
      return 'has_errors';
    case 'archived':
      return 'archived';
    default:
      return 'draft';
  }
}

export interface DocumentItem {
  id: number;
  projectId: number;
  projectName: string;
  title: string;
  organizationId?: number;
  organizationName: string;
  author: string | null;
  status: DocumentStatus;
  schemaCode: string;
  updatedAt: string;
  kind?: string;
  kindTitle?: string;
}

export interface DocumentObjectInfo {
  objectName: string;
  workType: string;
  objectKind: string;
  addressText: string | null;
  regionCode: string | null;
  oktmoCode: string | null;
  oktmoName: string | null;
}

export interface DocumentSectionState {
  code: string;
  title: string;
  filled: boolean;
  dataJson: string | null;
}

export interface DocumentSectionCompletion {
  code: string;
  filled: number;
  total: number;
  required: number;
}

export interface DocumentCompletion {
  percent: number;
  sections: DocumentSectionCompletion[];
  filledFields: number;
  totalFields: number;
}

export type ParticipantKind =
  | 'Customer'
  | 'Designer'
  | 'Gip'
  | 'Gap'
  | 'Nrs'
  | 'Surveyor'
  | 'Contractor';

export type ParticipantPartyType = 'Organization' | 'Entrepreneur' | 'Individual' | 'Foreign';

export interface DocumentParticipant {
  kind: ParticipantKind;
  partyType: ParticipantPartyType;
  fullName: string;
  position: string | null;
  snils: string | null;
  nrsNopriz: string | null;
  order: number;
}

export interface DocumentDetails {
  document: DocumentItem;
  object: DocumentObjectInfo;
  responsible: { id: number; fullName: string } | null;
  sections: DocumentSectionState[];
  completion: DocumentCompletion;
  participants: DocumentParticipant[];
  canDownloadXml: boolean;
  projectIsArchived?: boolean;
}

export type ValidationContour = 'fields' | 'rules' | 'xsd';

export interface ValidationErrorItem {
  fieldId: string;
  section: string;
  code: string;
  severity: 'Error' | 'Warning';
  message: string;
  xmlPath: string;
  contour: ValidationContour;
}

export interface ValidationResult {
  id: number;
  ok: boolean;
  schemaCode: string;
  checkedAt: string;
  checkedBy: string | null;
  errors: ValidationErrorItem[];
  counts: { errors: number; warnings: number };
  contours: ValidationContour[];
  dataVersion: number;
}

export interface DocumentVersionItem {
  number: number;
  createdAt: string;
  updatedAt?: string | null;
  createdBy: string | null;
  comment: string | null;
  isAuto: boolean;
  status: DocumentStatus;
  schemaCode?: string;
  isCurrent?: boolean;
}

export interface DocumentVersionSnapshot extends DocumentVersionItem {
  dataJson: string | null;
}

export interface DocumentAttachmentItem {
  id: number;
  section: string;
  fieldId: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  uploadedAt: string;
}

export interface ImportWarningItem {
  path: string;
  reason: string;
}

export interface ImportDocumentResult {
  documentId: number;
  detectedSchema: string;
  importedFields: number;
  warnings: ImportWarningItem[];
  originalFileId?: number | null;
}

export type ImportDocumentError = {
  ok: false;
  status?: number;
  code?: string;
  error: string;
  detail?: string;
  detectedSchema?: string;
};

interface BackendDocumentDto {
  id: number;
  projectId: number;
  projectName: string;
  title: string;
  organizationId?: number;
  organizationName: string;
  author?: string | null;
  status: string;
  schemaCode: string;
  updatedAt: string;
  kind?: string;
  kindTitle?: string;
}

interface BackendDocumentDetailsDto {
  document: BackendDocumentDto;
  object: DocumentObjectInfo;
  responsible: { id: number; fullName: string } | null;
  sections: DocumentSectionState[];
  completion: DocumentCompletion;
  participants: DocumentParticipant[];
  canDownloadXml: boolean;
  projectIsArchived?: boolean;
}

interface BackendImportDto {
  documentId?: number;
  id?: number;
  detectedSchema?: string | null;
  detectedSchemaCode?: string | null;
  importedFields?: number;
  warnings?: ImportWarningItem[];
  originalFileId?: number | null;
}

export function mapBackendDocument(dto: BackendDocumentDto): DocumentItem {
  return {
    id: dto.id,
    projectId: dto.projectId,
    projectName: dto.projectName,
    title: dto.title,
    organizationId: dto.organizationId,
    organizationName: dto.organizationName,
    author: dto.author ?? null,
    status: normalizeDocumentStatus(dto.status),
    schemaCode: dto.schemaCode,
    updatedAt: dto.updatedAt,
    kind: dto.kind,
    kindTitle: dto.kindTitle,
  };
}

function mapDetails(dto: BackendDocumentDetailsDto): DocumentDetails {
  return {
    ...dto,
    document: mapBackendDocument(dto.document),
    projectIsArchived: Boolean(dto.projectIsArchived),
  };
}

export async function getDocuments(params?: {
  projectId?: number;
  q?: string;
  status?: string;
  schemaCode?: string;
  authorId?: number;
  sort?: string;
  page?: number;
  pageSize?: number;
}): Promise<{ items: DocumentItem[]; total: number; error?: string }> {
  const query = new URLSearchParams();
  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.status && params.status !== 'all') {
    query.set('status', normalizeDocumentStatus(params.status));
  }
  if (params?.schemaCode && params.schemaCode !== 'all') {
    query.set('schemaCode', params.schemaCode);
  }
  if (params?.authorId !== undefined) query.set('authorId', String(params.authorId));
  if (params?.sort) query.set('sort', params.sort);
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));

  let url: string;
  if (params?.projectId !== undefined) {
    const qs = query.toString();
    url = qs
      ? `/api/v1/projects/${params.projectId}/documents?${qs}`
      : `/api/v1/projects/${params.projectId}/documents`;
  } else {
    const qs = query.toString();
    url = qs ? `/api/v1/documents?${qs}` : '/api/v1/documents';
  }

  const result = await apiGet<PagedResponse<BackendDocumentDto> | BackendDocumentDto[]>(url);
  if (!result.ok) {
    return {
      items: [],
      total: 0,
      error:
        result.status === 401
          ? 'Необходима авторизация для просмотра документов'
          : result.error,
    };
  }

  const paged = unwrapPaged(result.data);
  return {
    items: paged.items.map(mapBackendDocument),
    total: paged.total,
  };
}

export async function getDocumentDetails(documentId: number): Promise<ApiResult<DocumentDetails>> {
  const result = await apiGet<BackendDocumentDetailsDto>(`/api/v1/documents/${documentId}`);
  if (!result.ok) return result;
  return { ok: true, data: mapDetails(result.data) };
}

export async function updateDocument(
  documentId: number,
  patch: {
    title?: string;
    responsibleUserId?: number | null;
    schemaCode?: string;
    kind?: string;
  }
): Promise<ApiResult<DocumentDetails>> {
  const res = await apiMutate<BackendDocumentDetailsDto>(
    `/api/v1/documents/${documentId}`,
    { method: 'PATCH', jsonBody: patch }
  );
  if (!res.ok) return res;
  return { ok: true, data: mapDetails(res.data) };
}

export async function createDocument(
  projectId: number,
  input: { title: string; schemaCode: string; kind?: string }
): Promise<ApiResult<{ id: number; title: string; schemaCode: string }>> {
  const res = await apiMutate<{
    id?: number;
    documentId?: number;
    document?: { id?: number; title?: string; schemaCode?: string };
    title?: string;
    schemaCode?: string;
  }>(`/api/v1/projects/${projectId}/documents`, {
    method: 'POST',
    jsonBody: {
      title: input.title,
      schemaCode: input.schemaCode,
      ...(input.kind ? { kind: input.kind } : {}),
    },
  });

  if (!res.ok) return res;
  const doc = res.data?.document;
  return {
    ok: true,
    data: {
      id: res.data?.id ?? res.data?.documentId ?? doc?.id ?? 0,
      title: res.data?.title ?? doc?.title ?? input.title,
      schemaCode: res.data?.schemaCode ?? doc?.schemaCode ?? input.schemaCode,
    },
  };
}

export interface ImportDocumentOptions {
  title?: string;
  schemaCode?: string;
  kind?: string;
}

export async function importDocumentXml(
  projectId: number,
  file: File,
  options?: string | ImportDocumentOptions
): Promise<{ ok: true; data: ImportDocumentResult } | ImportDocumentError> {
  const opts: ImportDocumentOptions =
    typeof options === 'string' ? { title: options } : (options ?? {});
  const formData = new FormData();
  formData.append('file', file);
  if (opts.title?.trim()) formData.append('title', opts.title.trim());
  if (opts.schemaCode?.trim()) formData.append('schemaCode', opts.schemaCode.trim());
  if (opts.kind?.trim()) formData.append('kind', opts.kind.trim());

  const res = await apiMutate<BackendImportDto>(
    `/api/v1/projects/${projectId}/documents/import`,
    { method: 'POST', body: formData, timeoutMs: 30000 }
  );

  if (!res.ok) {
    return {
      ok: false,
      status: res.status,
      code: res.code,
      error: res.error,
      detail: res.detail,
      detectedSchema: res.problem?.detectedSchema || res.problem?.detectedSchemaCode,
    };
  }

  return {
    ok: true,
    data: {
      documentId: res.data?.documentId ?? res.data?.id ?? 0,
      detectedSchema: res.data?.detectedSchema ?? res.data?.detectedSchemaCode ?? '',
      importedFields: res.data?.importedFields ?? 0,
      warnings: Array.isArray(res.data?.warnings) ? res.data.warnings : [],
      originalFileId: res.data?.originalFileId ?? null,
    },
  };
}

export async function archiveDocument(documentId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/documents/${documentId}/archive`, { method: 'POST', jsonBody: {} });
}

export async function unarchiveDocument(documentId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/documents/${documentId}/unarchive`, { method: 'POST', jsonBody: {} });
}

export async function deleteDocument(documentId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/documents/${documentId}`, { method: 'DELETE' });
}

export async function saveDocumentSection(
  documentId: number,
  sectionCode: string,
  dataJson: string | null
): Promise<ApiResult<DocumentSectionState>> {
  return apiMutate<DocumentSectionState>(
    `/api/v1/documents/${documentId}/sections/${encodeURIComponent(sectionCode)}`,
    { method: 'PUT', jsonBody: { dataJson } }
  );
}

export async function getDocumentCompletion(
  documentId: number
): Promise<ApiResult<DocumentCompletion>> {
  return apiGet<DocumentCompletion>(`/api/v1/documents/${documentId}/completion`);
}

export async function updateDocumentObject(
  documentId: number,
  patch: Partial<DocumentObjectInfo>
): Promise<ApiResult<DocumentDetails>> {
  const res = await apiMutate<BackendDocumentDetailsDto>(
    `/api/v1/documents/${documentId}/object`,
    { method: 'PATCH', jsonBody: patch }
  );
  if (!res.ok) return res;
  return { ok: true, data: mapDetails(res.data) };
}

export async function addDocumentParticipant(
  documentId: number,
  input: DocumentParticipant
): Promise<ApiResult<DocumentParticipant[]>> {
  return apiMutate<DocumentParticipant[]>(`/api/v1/documents/${documentId}/participants`, {
    method: 'POST',
    jsonBody: input,
  });
}

export async function updateDocumentParticipant(
  documentId: number,
  kind: ParticipantKind,
  patch: Partial<Omit<DocumentParticipant, 'kind' | 'partyType'>>
): Promise<ApiResult<DocumentParticipant[]>> {
  return apiMutate<DocumentParticipant[]>(
    `/api/v1/documents/${documentId}/participants/${encodeURIComponent(kind)}`,
    { method: 'PATCH', jsonBody: patch }
  );
}

export async function deleteDocumentParticipant(
  documentId: number,
  kind: ParticipantKind
): Promise<ApiResult<DocumentParticipant[]>> {
  return apiMutate<DocumentParticipant[]>(
    `/api/v1/documents/${documentId}/participants/${encodeURIComponent(kind)}`,
    { method: 'DELETE' }
  );
}

export async function validateDocument(
  documentId: number,
  options?: { contours?: ValidationContour[]; section?: string | null; force?: boolean }
): Promise<ApiResult<ValidationResult>> {
  return apiMutate<ValidationResult>(`/api/v1/documents/${documentId}/validate`, {
    method: 'POST',
    jsonBody: options ?? { contours: ['fields', 'rules', 'xsd'], force: true },
    timeoutMs: 30000,
  });
}

export async function validateDocumentSection(
  documentId: number,
  sectionCode: string
): Promise<ApiResult<ValidationResult>> {
  return apiMutate<ValidationResult>(
    `/api/v1/documents/${documentId}/sections/${encodeURIComponent(sectionCode)}/validate`,
    { method: 'POST', jsonBody: {}, timeoutMs: 20000 }
  );
}

export async function getDocumentChecks(
  documentId: number
): Promise<ApiResult<ValidationResult[]>> {
  return apiGet<ValidationResult[]>(`/api/v1/documents/${documentId}/checks`);
}

export async function generateAndDownloadXml(
  documentId: number,
  fallbackFilename = `document-${documentId}.xml`,
  options?: { skipBuild?: boolean }
): Promise<ApiResult<string>> {
  if (!options?.skipBuild) {
    const build = await apiMutate<unknown>(`/api/v1/documents/${documentId}/xml`, {
      method: 'POST',
      jsonBody: {},
      timeoutMs: 30000,
    });
    // Наблюдатель (Viewer) получает 403 на POST /xml, но имеет право на GET /xml/download.
    if (!build.ok && build.status !== 403) {
      return build;
    }
  }
  return apiDownloadFile(`/api/v1/documents/${documentId}/xml/download`, fallbackFilename);
}

export async function getDocumentPreviewHtml(documentId: number): Promise<ApiResult<string>> {
  return apiGetText(`/api/v1/documents/${documentId}/preview.html`, {
    accept: 'text/html, */*',
    timeoutMs: 25000,
  });
}

export async function getDocumentVersions(
  documentId: number
): Promise<ApiResult<DocumentVersionItem[]>> {
  const res = await apiGet<Array<Omit<DocumentVersionItem, 'status'> & { status: string }>>(
    `/api/v1/documents/${documentId}/versions`
  );
  if (!res.ok) return res;
  return {
    ok: true,
    data: res.data.map((v) => ({ ...v, status: normalizeDocumentStatus(v.status) })),
  };
}

export async function createDocumentVersion(
  documentId: number,
  comment?: string
): Promise<ApiResult<DocumentVersionItem>> {
  const res = await apiMutate<Omit<DocumentVersionItem, 'status'> & { status: string }>(
    `/api/v1/documents/${documentId}/versions`,
    {
      method: 'POST',
      jsonBody: comment?.trim() ? { comment: comment.trim() } : {},
    }
  );
  if (!res.ok) return res;
  return {
    ok: true,
    data: { ...res.data, status: normalizeDocumentStatus(res.data.status) },
  };
}

export async function updateDocumentVersion(
  documentId: number,
  versionNumber: number,
  comment?: string
): Promise<ApiResult<DocumentVersionItem>> {
  const res = await apiMutate<Omit<DocumentVersionItem, 'status'> & { status: string }>(
    `/api/v1/documents/${documentId}/versions/${versionNumber}`,
    {
      method: 'PUT',
      jsonBody: comment?.trim() ? { comment: comment.trim() } : {},
    }
  );
  if (!res.ok) return res;
  return {
    ok: true,
    data: { ...res.data, status: normalizeDocumentStatus(res.data.status) },
  };
}

export async function getDocumentVersionSnapshot(
  documentId: number,
  versionNumber: number
): Promise<ApiResult<DocumentVersionSnapshot>> {
  const res = await apiGet<Omit<DocumentVersionSnapshot, 'status'> & { status: string }>(
    `/api/v1/documents/${documentId}/versions/${versionNumber}`
  );
  if (!res.ok) return res;
  return {
    ok: true,
    data: { ...res.data, status: normalizeDocumentStatus(res.data.status) },
  };
}

export async function restoreDocumentVersion(
  documentId: number,
  versionNumber: number
): Promise<ApiResult<DocumentDetails>> {
  const res = await apiMutate<BackendDocumentDetailsDto>(
    `/api/v1/documents/${documentId}/versions/${versionNumber}/restore`,
    { method: 'POST', jsonBody: {} }
  );
  if (!res.ok) return res;
  return { ok: true, data: mapDetails(res.data) };
}

export async function getDocumentAttachments(
  documentId: number,
  params?: { section?: string; fieldId?: string }
): Promise<ApiResult<DocumentAttachmentItem[]>> {
  const query = new URLSearchParams();
  if (params?.section) query.set('section', params.section);
  if (params?.fieldId) query.set('fieldId', params.fieldId);
  const qs = query.toString();
  return apiGet<DocumentAttachmentItem[]>(
    `/api/v1/documents/${documentId}/attachments${qs ? `?${qs}` : ''}`
  );
}

export async function uploadDocumentAttachment(
  documentId: number,
  input: { file: File; section: string; fieldId: string }
): Promise<ApiResult<DocumentAttachmentItem>> {
  const formData = new FormData();
  formData.append('file', input.file);
  formData.append('section', input.section);
  formData.append('fieldId', input.fieldId);

  return apiMutate<DocumentAttachmentItem>(`/api/v1/documents/${documentId}/attachments`, {
    method: 'POST',
    body: formData,
    timeoutMs: 60000,
  });
}

export async function deleteDocumentAttachment(
  documentId: number,
  attachmentId: number
): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/documents/${documentId}/attachments/${attachmentId}`, {
    method: 'DELETE',
  });
}
