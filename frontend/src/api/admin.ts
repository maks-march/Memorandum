import { apiGet, apiMutate, unwrapPaged, type ApiResult, type PagedResponse } from './client';
import { normalizeOrganizationRole, type OrganizationRole } from './auth';
import {
  mapBackendDocument,
  normalizeDocumentStatus,
  type DocumentItem,
} from './documents';
import { clearSchemaCaches } from './schemas';

export interface AdminUserItem {
  id: number;
  fullName: string;
  email: string;
  organizationId: number | null;
  organizationName: string | null;
  role: OrganizationRole | null;
  isActive: boolean;
  isServiceAdmin: boolean;
  createdAt: string;
}

export interface AdminOrganizationItem {
  id: number;
  name: string;
  adminName: string | null;
  isActive: boolean;
  membersCount: number;
  projectsCount: number;
  documentsCount: number;
}

export interface AdminSchemaVersionItem {
  code: string;
  title: string;
  kind: string;
  kindTitle: string;
  effectiveFrom: string;
  effectiveTo: string | null;
  publishedAt: string | null;
  uploadedByName: string | null;
  isActive: boolean;
  isDefault: boolean;
  isPublic: boolean;
  registryCode: string | null;
  isRunnable: boolean;
  compileMessage: string | null;
  documentsCount: number;
}

/** Приводит дату из `<input type="date">` (YYYY-MM-DD) к ISO UTC (timestamptz в PostgreSQL). */
function toUtcDateIso(value: string): string {
  const trimmed = value.trim();
  if (/^\d{4}-\d{2}-\d{2}$/.test(trimmed)) {
    return `${trimmed}T00:00:00Z`;
  }
  return trimmed;
}

export async function getAdminUsers(params?: {
  q?: string;
  orgId?: number;
  role?: string;
  isActive?: boolean;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<PagedResponse<AdminUserItem>>> {
  const query = new URLSearchParams();
  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.orgId !== undefined) query.set('orgId', String(params.orgId));
  if (params?.role && params.role !== 'all') query.set('role', params.role);
  if (params?.isActive !== undefined) query.set('isActive', String(params.isActive));
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));
  const qs = query.toString();

  const res = await apiGet<PagedResponse<AdminUserItem> | AdminUserItem[]>(
    `/api/v1/admin/users${qs ? `?${qs}` : ''}`
  );
  if (!res.ok) return res;
  const paged = unwrapPaged(res.data);
  return {
    ok: true,
    data: {
      ...paged,
      items: paged.items.map((u) => ({
        ...u,
        role: normalizeOrganizationRole(u.role),
        isServiceAdmin: Boolean(u.isServiceAdmin),
      })),
    },
  };
}

export async function setAdminUserActive(
  userId: number,
  isActive: boolean
): Promise<ApiResult<AdminUserItem>> {
  const res = await apiMutate<AdminUserItem>(`/api/v1/admin/users/${userId}`, {
    method: 'PATCH',
    jsonBody: { isActive },
  });
  if (!res.ok) return res;
  return {
    ok: true,
    data: {
      ...res.data,
      role: normalizeOrganizationRole(res.data.role),
      isServiceAdmin: Boolean(res.data.isServiceAdmin),
    },
  };
}

export async function getAdminOrganizations(): Promise<ApiResult<AdminOrganizationItem[]>> {
  const res = await apiGet<AdminOrganizationItem[] | PagedResponse<AdminOrganizationItem>>(
    '/api/v1/admin/organizations'
  );
  if (!res.ok) return res;
  return { ok: true, data: unwrapPaged(res.data).items };
}

export async function getAdminDocuments(params?: {
  q?: string;
  orgId?: number;
  status?: string;
  schemaCode?: string;
  sort?: string;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<PagedResponse<DocumentItem>>> {
  const query = new URLSearchParams();
  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.orgId !== undefined) query.set('orgId', String(params.orgId));
  if (params?.status && params.status !== 'all') {
    query.set('status', normalizeDocumentStatus(params.status));
  }
  if (params?.schemaCode && params.schemaCode !== 'all') {
    query.set('schemaCode', params.schemaCode);
  }
  if (params?.sort) query.set('sort', params.sort);
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));
  const qs = query.toString();

  type RawDoc = Parameters<typeof mapBackendDocument>[0];
  const res = await apiGet<PagedResponse<RawDoc> | RawDoc[]>(
    `/api/v1/admin/documents${qs ? `?${qs}` : ''}`
  );
  if (!res.ok) return res;

  const paged = unwrapPaged(res.data);
  return {
    ok: true,
    data: {
      ...paged,
      items: paged.items.map(mapBackendDocument),
    },
  };
}

export async function getAdminSchemaVersions(params?: {
  kind?: string;
  isActive?: boolean;
}): Promise<ApiResult<AdminSchemaVersionItem[]>> {
  const query = new URLSearchParams();
  if (params?.kind) query.set('kind', params.kind);
  if (params?.isActive !== undefined) query.set('isActive', String(params.isActive));
  const qs = query.toString();

  const res = await apiGet<AdminSchemaVersionItem[] | PagedResponse<AdminSchemaVersionItem>>(
    `/api/v1/admin/schema-versions${qs ? `?${qs}` : ''}`
  );
  if (!res.ok) return res;
  return { ok: true, data: unwrapPaged(res.data).items };
}

export async function uploadAdminSchemaVersion(input: {
  xsd: File;
  code: string;
  title: string;
  effectiveFrom: string;
  effectiveTo?: string;
  isPublic: boolean;
  isDefault?: boolean;
  kind?: string;
  kindTitle?: string;
  rootSection?: string;
}): Promise<ApiResult<AdminSchemaVersionItem>> {
  const formData = new FormData();
  formData.append('xsd', input.xsd);
  formData.append('code', input.code.trim());
  formData.append('title', input.title.trim());
  formData.append('effectiveFrom', toUtcDateIso(input.effectiveFrom));
  if (input.effectiveTo) formData.append('effectiveTo', toUtcDateIso(input.effectiveTo));
  formData.append('isPublic', String(input.isPublic));
  formData.append('isActive', 'true');
  if (input.isDefault !== undefined) formData.append('isDefault', String(input.isDefault));
  if (input.kind?.trim()) formData.append('kind', input.kind.trim());
  if (input.kindTitle?.trim()) formData.append('kindTitle', input.kindTitle.trim());
  if (input.rootSection?.trim()) formData.append('rootSection', input.rootSection.trim());

  const res = await apiMutate<AdminSchemaVersionItem>('/api/v1/admin/schema-versions', {
    method: 'POST',
    body: formData,
    timeoutMs: 60000,
  });
  if (res.ok) clearSchemaCaches();
  return res;
}

export async function updateAdminSchemaVersion(
  code: string,
  input: {
    kind?: string;
    isPublic?: boolean;
    effectiveTo?: string | null;
    registryCode?: string | null;
  }
): Promise<ApiResult<AdminSchemaVersionItem>> {
  const formData = new FormData();
  if (input.kind) formData.append('kind', input.kind);
  if (input.isPublic !== undefined) formData.append('isPublic', String(input.isPublic));
  if (input.effectiveTo && input.effectiveTo.trim()) {
    formData.append('effectiveTo', toUtcDateIso(input.effectiveTo));
  }
  if (input.registryCode !== undefined) formData.append('registryCode', input.registryCode ?? '');

  const res = await apiMutate<AdminSchemaVersionItem>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}`,
    { method: 'PATCH', body: formData }
  );
  if (res.ok) clearSchemaCaches();
  return res;
}

export interface AdminErrorItem {
  id: number;
  level: string;
  code: string;
  message: string;
  path: string | null;
  traceId: string | null;
  repeatCount: number;
  lastOccurredAt: string;
}

export async function getAdminErrors(params?: {
  level?: string;
  page?: number;
  pageSize?: number;
}): Promise<ApiResult<PagedResponse<AdminErrorItem>>> {
  const query = new URLSearchParams();
  if (params?.level && params.level !== 'all') query.set('level', params.level);
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));
  const qs = query.toString();

  const res = await apiGet<PagedResponse<AdminErrorItem> | AdminErrorItem[]>(
    `/api/v1/admin/errors${qs ? `?${qs}` : ''}`
  );
  if (!res.ok) return res;
  return { ok: true, data: unwrapPaged(res.data) };
}

export async function compileAdminSchemaVersion(
  code: string,
  kind?: string
): Promise<ApiResult<{ ok: boolean; compileMessage: string | null }>> {
  const qs = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const res = await apiMutate<{ ok: boolean; compileMessage: string | null }>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/compile${qs}`,
    { method: 'POST', jsonBody: {}, timeoutMs: 30000 }
  );
  if (res.ok) clearSchemaCaches();
  return res;
}

export async function setAdminSchemaVersionDefault(
  code: string,
  kind: string
): Promise<ApiResult<unknown>> {
  const res = await apiMutate<unknown>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}/default?kind=${encodeURIComponent(kind)}`,
    { method: 'POST', jsonBody: {} }
  );
  if (res.ok) clearSchemaCaches();
  return res;
}

export async function deleteAdminSchemaVersion(
  code: string,
  kind?: string
): Promise<ApiResult<void>> {
  const qs = kind ? `?kind=${encodeURIComponent(kind)}` : '';
  const res = await apiMutate<void>(
    `/api/v1/admin/schema-versions/${encodeURIComponent(code)}${qs}`,
    { method: 'DELETE' }
  );
  if (res.ok) clearSchemaCaches();
  return res;
}
