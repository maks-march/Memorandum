import { apiGet, apiMutate, unwrapPaged, type ApiResult, type PagedResponse } from './client';
import { formatDateRu } from '@/utils/format';

export const WORK_TYPE_LABELS: Record<string, string> = {
  Construction: 'Строительство',
  Reconstruction: 'Реконструкция',
  MajorRepair: 'Капитальный ремонт',
  CapitalRepair: 'Капитальный ремонт',
  Demolition: 'Снос',
};

const WORK_TYPE_CODES: Record<string, string> = {
  Строительство: 'Construction',
  Реконструкция: 'Reconstruction',
  'Капитальный ремонт': 'MajorRepair',
  Снос: 'Demolition',
};

export const OBJECT_KIND_LABELS: Record<string, string> = {
  NonIndustrial: 'Непроизводственный',
  Industrial: 'Производственный',
  Linear: 'Линейный',
  residential: 'Непроизводственный',
};

export interface ProjectItem {
  id: number;
  name: string;
  objectName: string;
  objectKind?: string;
  addressText: string;
  workType: string;
  workTypeCode?: string;
  responsibleName: string;
  responsibleUserId?: number | null;
  createdAt: string;
  isArchived?: boolean;
  documentsCount?: number;
  code?: string | null;
}

export interface CreateProjectInput {
  name: string;
  objectName: string;
  objectKind?: string;
  addressText: string;
  workType: string;
  responsibleUserId?: number | null;
  responsibleName?: string;
  organizationName?: string;
  createdAt?: string;
  code?: string | null;
}

interface BackendProjectDto {
  id: number;
  name: string;
  objectName: string;
  workType?: string | null;
  objectKind?: string | null;
  addressText?: string | null;
  code?: string | null;
  responsible?: { id: number; fullName: string } | null;
  responsibleUserId?: number | null;
  isArchived: boolean;
  documentsCount: number;
  createdAt?: string;
  updatedAt?: string;
}

function mapBackendProject(p: BackendProjectDto): ProjectItem {
  const responsibleName =
    p.responsible?.fullName ||
    (p.responsibleUserId ? `Сотрудник #${p.responsibleUserId}` : 'Не назначен');

  const workTypeCode = p.workType || 'Construction';
  return {
    id: p.id,
    name: p.name,
    objectName: p.objectName || 'Объект капитального строительства',
    objectKind: p.objectKind || undefined,
    addressText: p.addressText || 'Не указан',
    workType: WORK_TYPE_LABELS[workTypeCode] || workTypeCode,
    workTypeCode,
    responsibleName,
    responsibleUserId: p.responsible?.id ?? p.responsibleUserId ?? null,
    createdAt: formatDateRu(p.createdAt || p.updatedAt || new Date().toISOString()),
    isArchived: p.isArchived,
    documentsCount: p.documentsCount,
    code: p.code || undefined,
  };
}

export async function getProjects(params?: {
  q?: string;
  archived?: boolean;
  workType?: string;
  responsibleId?: number;
  page?: number;
  pageSize?: number;
}): Promise<{ items: ProjectItem[]; total: number; error?: string }> {
  const query = new URLSearchParams();
  if (params?.q?.trim()) query.set('q', params.q.trim());
  if (params?.archived !== undefined) query.set('archived', String(params.archived));
  if (params?.workType?.trim()) query.set('workType', params.workType.trim());
  if (params?.responsibleId !== undefined) query.set('responsibleId', String(params.responsibleId));
  if (params?.page !== undefined) query.set('page', String(params.page));
  if (params?.pageSize !== undefined) query.set('pageSize', String(params.pageSize));
  const qs = query.toString();
  const url = qs ? `/api/v1/projects?${qs}` : '/api/v1/projects';

  const result = await apiGet<PagedResponse<BackendProjectDto> | BackendProjectDto[]>(url);
  if (!result.ok) {
    return {
      items: [],
      total: 0,
      error:
        result.status === 401
          ? 'Необходима авторизация для просмотра проектов'
          : result.error,
    };
  }

  const paged = unwrapPaged(result.data);
  return { items: paged.items.map(mapBackendProject), total: paged.total };
}

export async function getProjectById(projectId: number): Promise<ApiResult<ProjectItem>> {
  const result = await apiGet<{ project: BackendProjectDto } | BackendProjectDto>(
    `/api/v1/projects/${projectId}`
  );
  if (!result.ok) return result;
  const dto = 'project' in result.data ? result.data.project : result.data;
  return { ok: true, data: mapBackendProject(dto) };
}

export async function createProject(input: CreateProjectInput): Promise<ApiResult<ProjectItem>> {
  const body = {
    name: input.name,
    objectName: input.objectName,
    objectKind: input.objectKind || 'NonIndustrial',
    addressText: input.addressText,
    workType: WORK_TYPE_CODES[input.workType] || input.workType,
    responsibleUserId: input.responsibleUserId || null,
    code: input.code || null,
  };

  const res = await apiMutate<{ project: BackendProjectDto } | BackendProjectDto>('/api/v1/projects', {
    method: 'POST',
    jsonBody: body,
  });
  if (!res.ok) return res;

  const dto = res.data && 'project' in res.data ? res.data.project : res.data;
  if (dto && typeof dto.id === 'number') {
    return { ok: true, data: mapBackendProject(dto) };
  }

  return {
    ok: false,
    error: 'Некорректный ответ сервера при создании проекта.',
  };
}

export interface UpdateProjectInput {
  name?: string;
  objectName?: string;
  objectKind?: string;
  addressText?: string;
  workType?: string;
  responsibleUserId?: number | null;
  code?: string | null;
}

export async function updateProject(
  projectId: number,
  input: UpdateProjectInput
): Promise<ApiResult<ProjectItem>> {
  const body: Record<string, unknown> = {};
  if (input.name !== undefined) body.name = input.name.trim();
  if (input.objectName !== undefined) body.objectName = input.objectName.trim();
  if (input.objectKind !== undefined) body.objectKind = input.objectKind;
  if (input.addressText !== undefined) body.addressText = input.addressText.trim();
  if (input.workType !== undefined) {
    body.workType = WORK_TYPE_CODES[input.workType] || input.workType;
  }
  if (input.responsibleUserId !== undefined) body.responsibleUserId = input.responsibleUserId;
  if (input.code !== undefined) body.code = input.code;

  const res = await apiMutate<{ project: BackendProjectDto } | BackendProjectDto>(
    `/api/v1/projects/${projectId}`,
    {
      method: 'PATCH',
      jsonBody: body,
    }
  );
  if (!res.ok) return res;

  const dto = res.data && 'project' in res.data ? res.data.project : res.data;
  if (dto && typeof dto.id === 'number') {
    return { ok: true, data: mapBackendProject(dto) };
  }

  return {
    ok: false,
    error: 'Некорректный ответ сервера при обновлении проекта.',
  };
}

export async function archiveProject(projectId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/projects/${projectId}/archive`, { method: 'POST', jsonBody: {} });
}

export async function unarchiveProject(projectId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/projects/${projectId}/unarchive`, { method: 'POST', jsonBody: {} });
}

export async function deleteProject(projectId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/projects/${projectId}`, { method: 'DELETE' });
}
