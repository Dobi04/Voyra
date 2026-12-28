import { apiClient } from './client';

type MessageResult = { message: string };
export type SignedInUser = { username: string; role: string };

/** A correct login may still need a second step, or a decision to restore a deleted account. Then nobody is signed in yet. */
export type LoginResult = SignedInUser & { mfaRequired: boolean; restoreRequired: boolean };

/** The second step of a login. The first one leaves a short-lived cookie that the API reads here. */
export async function loginWithMfa(code: string): Promise<LoginResult> {
  const response = await apiClient.post<LoginResult>('/api/Auth/login/mfa', { code });
  return response.data;
}

export async function requestPasswordReset(email: string): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/forgot-password', { email });
  return response.data.message;
}

export async function resetPassword(data: { email: string; code: string; newPassword: string }): Promise<string> {
  const response = await apiClient.post<MessageResult>('/api/Auth/reset-password', data);
  return response.data.message;
}

/** With mfaSetupRequired, the API refuses everything except the setup of two-factor authentication. */
export type CurrentUser = SignedInUser & { mfaSetupRequired: boolean };

/** Null when nobody is signed in. */
export async function getCurrentUser(): Promise<CurrentUser | null> {
  const { username, role, mfaSetupRequired } = (await apiClient.get<{ username: string | null; role: string | null; mfaSetupRequired: boolean }>('/api/Auth/me')).data;
  return username && role ? { username, role, mfaSetupRequired } : null;
}
