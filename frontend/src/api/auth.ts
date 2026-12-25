import { apiClient } from './client';

type MessageResult = { message: string };

export async function requestPasswordReset(email: string): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/forgot-password', { email });
  return response.data.message;
}

export async function resetPassword(data: { email: string; code: string; newPassword: string }): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/reset-password', data);
  return response.data.message;
}