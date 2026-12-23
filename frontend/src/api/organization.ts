import { apiGet, apiMutate, type ApiResult } from './client';
import { normalizeOrganizationRole, type OrganizationRole } from './auth';

export interface OrganizationInfo {
  id: number;
  name: string;
  inn: string | null;
  kpp: string | null;
  ogrn: string | null;
  address: string | null;
  isForeign: boolean;
  nrsNopriz: string | null;
  selfRegulatoryOrganization: string | null;
  isActive: boolean;
}

export interface OrganizationMember {
  userId: number;
  fullName: string;
  email: string;
  role: OrganizationRole;
  position: string | null;
  isActive: boolean;
}

export async function getCurrentOrganization(): Promise<ApiResult<OrganizationInfo>> {
  return apiGet<OrganizationInfo>('/api/v1/organizations/current');
}

export async function updateCurrentOrganization(patch: Partial<Pick<OrganizationInfo, 'name' | 'inn' | 'kpp' | 'ogrn' | 'address' | 'isForeign' | 'nrsNopriz' | 'selfRegulatoryOrganization'>>): Promise<ApiResult<OrganizationInfo>> {
  return apiMutate<OrganizationInfo>('/api/v1/organizations/current', {
    method: 'PATCH', jsonBody: patch,
  });
}

export async function getOrganizationMembers(): Promise<ApiResult<OrganizationMember[]>> {
  const res = await apiGet<OrganizationMember[]>('/api/v1/organizations/current/members');
  if (!res.ok) return res;
  return {
    ok: true,
    data: res.data.map((m) => ({
      ...m,
      role: normalizeOrganizationRole(m.role) ?? 'Editor',
    })),
  };
}

export async function updateOrganizationMember(
  userId: number,
  patch: { role?: OrganizationRole; position?: string | null }
): Promise<ApiResult<OrganizationMember>> {
  const res = await apiMutate<OrganizationMember>(
    `/api/v1/organizations/current/members/${userId}`,
    { method: 'PATCH', jsonBody: patch }
  );
  if (!res.ok) return res;
  return {
    ok: true,
    data: {
      ...res.data,
      role: normalizeOrganizationRole(res.data.role) ?? 'Editor',
    },
  };
}

export async function removeOrganizationMember(userId: number): Promise<ApiResult<void>> {
  return apiMutate<void>(`/api/v1/organizations/current/members/${userId}`, {
    method: 'DELETE',
  });
}
