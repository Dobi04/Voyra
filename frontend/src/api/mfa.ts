import { apiClient } from './client';
import type { IdentityConfirmation, MfaSetup, MfaStatus } from '../types/mfa';

const baseUrl = '/api/Account/mfa';

export async function getMfaStatus(): Promise<MfaStatus> {
  const response = await apiClient.get<MfaStatus>(baseUrl);
  return response.data;
}

export async function sendMfaSetupCode(): Promise<string> {
  const response = await apiClient.post<{ message: string }>(`${baseUrl}/setup/email-code`);
  return response.data.message;
}

export async function startMfaSetup(data: IdentityConfirmation): Promise<MfaSetup> {
  const response = await apiClient.post<MfaSetup>(`${baseUrl}/setup`, data);
  return response.data;
}

export async function startMfaReplacement(data: IdentityConfirmation): Promise<MfaSetup> {
  const response = await apiClient.post<MfaSetup>(`${baseUrl}/replace`, data);
  return response.data;
}

/** Returns the recovery codes after the first setup, and nothing after a replacement. */
export async function confirmMfaApp(code: string): Promise<string[]> {
  const response = await apiClient.post<{ recoveryCodes: string[] }>(`${baseUrl}/confirm`, { code });
  return response.data.recoveryCodes;
}

export async function createRecoveryCodes(data: IdentityConfirmation): Promise<string[]> {
  const response = await apiClient.post<{ recoveryCodes: string[] }>(`${baseUrl}/recovery-codes`, data);
  return response.data.recoveryCodes;
}

export async function disableMfa(data: IdentityConfirmation): Promise<string> {
  const response = await apiClient.post<{ message: string }>(`${baseUrl}/disable`, data);
  return response.data.message;
}
