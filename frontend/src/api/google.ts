import { apiClient } from './client';
import type { SignedInUser } from './auth';
import type { GoogleAction, GoogleRegistration, GoogleResult } from '../types/google';
import type { IdentityConfirmation } from '../types/mfa';

const authUrl = '/api/Auth/google';
const accountUrl = '/api/Account/google';

const postForUrl = async (path: string, data?: object): Promise<string> =>
  (await apiClient.post<{ url: string }>(path, data)).data.url;

const postForMessage = async (path: string, data?: object): Promise<string> =>
  (await apiClient.post<{ message: string }>(path, data)).data.message;

export async function isGoogleEnabled(): Promise<boolean> {
  return (await apiClient.get<{ isEnabled: boolean }>(authUrl)).data.isEnabled;
}

/** These three return the Google page to open. */
export const startGoogleSignIn = (returnPath: string) => postForUrl(`${authUrl}/start`, { returnPath });
export const startGoogleConnect = () => postForUrl(`${accountUrl}/connect/start`);
export const startGoogleConfirmation = (action: GoogleAction) => postForUrl(`${accountUrl}/confirm`, { action });

/** What to show after the return from Google. The API reads it from a cookie. */
export async function getGoogleResult(): Promise<GoogleResult> {
  return (await apiClient.get<GoogleResult>(`${authUrl}/result`)).data;
}

export async function registerWithGoogle(data: GoogleRegistration): Promise<SignedInUser> {
  return (await apiClient.post<SignedInUser>(`${authUrl}/register`, data)).data;
}

/** Connects Google to the account with the same email. With MFA, nothing is connected before the second step. */
export async function linkGoogle(password: string): Promise<SignedInUser & { mfaRequired: boolean }> {
  return (await apiClient.post<SignedInUser & { mfaRequired: boolean }>(`${authUrl}/link`, { password })).data;
}

export const sendGoogleConnectCode = () => postForMessage(`${accountUrl}/connect/email-code`);
export const connectGoogle = (data: IdentityConfirmation) => postForMessage(`${accountUrl}/connect`, data);
export const sendGoogleDisconnectCode = () => postForMessage(`${accountUrl}/disconnect/email-code`);
export const disconnectGoogle = (data: IdentityConfirmation) => postForMessage(`${accountUrl}/disconnect`, data);
