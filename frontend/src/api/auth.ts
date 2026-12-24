import { apiClient } from './client';

export type ChangeRoleResult = { username: string; role: string };

export async function changeRole(role: string): Promise<ChangeRoleResult> {
  const response = await apiClient.post<ChangeRoleResult>('/api/Auth/change-role', { role });
  return response.data;
}

type MessageResult = { message: string };

export async function requestPasswordReset(email: string): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/forgot-password', { email });
  return response.data.message;
}

export async function resetPassword(data: { email: string; code: string; newPassword: string }): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/reset-password', data);
  return response.data.message;
}