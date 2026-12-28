import { apiClient } from './client';
import type { PagedResult } from '../types/paged';
import type { AssignableRole, JoinedOrganisation, OrganisationDetails, OrganisationMember, OrganisationPayload, OrganisationSummary } from '../types/organisation';

export async function getTopOrganisations(count = 5): Promise<OrganisationSummary[]> {
  const response = await apiClient.get<OrganisationSummary[]>('/api/Organisation/top', { params: { count } });
  return response.data;
}

export async function getOrganisations(
  filters: { search: string; type: string },
  page: number,
  pageSize: number,
): Promise<PagedResult<OrganisationSummary>> {
  const response = await apiClient.get<PagedResult<OrganisationSummary>>('/api/Organisation', {
    params: {
      search: filters.search || undefined,
      type: filters.type || undefined,
      page,
      pageSize,
    },
  });
  return response.data;
}

export async function getOrganisationById(id: string): Promise<OrganisationDetails> {
  const response = await apiClient.get<OrganisationDetails>(`/api/Organisation/${id}`);
  return response.data;
}

export async function joinOrganisation(id: string): Promise<void> {
  await apiClient.post(`/api/Organisation/${id}/join`);
}

export async function getJoinedOrganisations(): Promise<JoinedOrganisation[]> {
  const response = await apiClient.get<JoinedOrganisation[]>('/api/Organisation/joined');
  return response.data;
}

export async function getOwnedOrganisations(): Promise<OrganisationSummary[]> {
  const response = await apiClient.get<OrganisationSummary[]>('/api/Organisation/owned');
  return response.data;
}

export async function createOrganisation(data: OrganisationPayload): Promise<OrganisationDetails> {
  const response = await apiClient.post<OrganisationDetails>('/api/Organisation', data);
  return response.data;
}

export async function updateOrganisation(id: number, data: OrganisationPayload): Promise<void> {
  await apiClient.put(`/api/Organisation/${id}`, data);
}

export async function deleteOrganisation(id: number): Promise<void> {
  await apiClient.delete(`/api/Organisation/${id}`);
}

export async function leaveOrganisation(id: number): Promise<void> {
  await apiClient.delete(`/api/Organisation/${id}/leave`);
}

export async function getOrganisationMembers(id: number, page: number, pageSize: number): Promise<PagedResult<OrganisationMember>> {
  const response = await apiClient.get<PagedResult<OrganisationMember>>(`/api/Organisation/${id}/members`, { params: { page, pageSize } });
  return response.data;
}

export async function removeOrganisationMember(id: number, memberId: number): Promise<void> {
  await apiClient.delete(`/api/Organisation/${id}/members/${memberId}`);
}

export async function getAssignableRoles(id: number): Promise<AssignableRole[]> {
  const response = await apiClient.get<AssignableRole[]>(`/api/Organisation/${id}/assignable-roles`);
  return response.data;
}

export async function changeMemberRole(id: number, memberId: number, role: string): Promise<void> {
  await apiClient.put(`/api/Organisation/${id}/members/${memberId}/role`, { role });
}

/** Only makes an offer. The member must accept it. */
export async function offerOrganisation(id: number, newOwnerId: number): Promise<void> {
  await apiClient.post(`/api/Organisation/${id}/promote/${newOwnerId}`);
}

export async function uploadOrganisationLogo(file: File): Promise<string> {
  const formData = new FormData();
  formData.append('file', file);
  const response = await apiClient.post<{ url: string }>('/api/Organisation/logo', formData);
  return response.data.url;
}