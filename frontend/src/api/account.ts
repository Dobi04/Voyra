import { apiClient } from './client';
import type { Account, UpdateAccountPayload } from '../types/account';

export async function getAccount(): Promise<Account> {
  const response = await apiClient.get<Account>('/api/Account');
  return response.data;
}

export async function updateAccount(data: UpdateAccountPayload): Promise<Account> {
  const response = await apiClient.put<Account>('/api/Account', data);
  return response.data;
}
