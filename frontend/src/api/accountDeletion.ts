import { apiClient } from './client';
import type { SignedInUser } from './auth';
import type { AccountDeletionPreview, AccountRestoreInfo, OrganisationChoice } from '../types/accountDeletion';
import type { IdentityConfirmation } from '../types/mfa';

const deletionUrl = '/api/Account/deletion';
const restoreUrl = '/api/Auth/restore';

export async function getDeletionPreview(): Promise<AccountDeletionPreview> {
  return (await apiClient.get<AccountDeletionPreview>(deletionUrl)).data;
}

export async function sendDeletionCode(): Promise<string> {
  return (await apiClient.post<{ message: string }>(`${deletionUrl}/email-code`)).data.message;
}

/** Signs the user out everywhere. Returns the date until which the account can be restored. */
export async function deleteAccount(confirmation: IdentityConfirmation, organisations: OrganisationChoice[]): Promise<string> {
  return (await apiClient.post<{ deletionDate: string }>(deletionUrl, { ...confirmation, organisations })).data.deletionDate;
}

/** Works only right after a login to a deleted account, which leaves a short-lived cookie that the API reads here. */
export async function getRestoreInfo(): Promise<AccountRestoreInfo> {
  return (await apiClient.get<AccountRestoreInfo>(restoreUrl)).data;
}

export async function restoreAccount(): Promise<SignedInUser> {
  return (await apiClient.post<SignedInUser>(restoreUrl)).data;
}
