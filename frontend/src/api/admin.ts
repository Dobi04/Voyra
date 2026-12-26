import { apiClient } from './client';
import type { AccountWithoutMfa } from '../types/mfa';
import type { PagedResult } from '../types/paged';

export async function getAccountsWithoutMfa(page: number, pageSize: number): Promise<PagedResult<AccountWithoutMfa>> {
  const response = await apiClient.get<PagedResult<AccountWithoutMfa>>('/api/Admin/accounts-without-mfa', { params: { page, pageSize } });
  return response.data;
}
