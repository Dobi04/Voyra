import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiError, signInAs } from '../test/utils';
import { getAuditLogs } from './auditLogs';
import { apiClient } from './client';
import { getOrganisations } from './organisations';

const originalAdapter = apiClient.defaults.adapter;
afterEach(() => { apiClient.defaults.adapter = originalAdapter; });

describe('apiClient', () => {
  it('sends cookies', () => expect(apiClient.defaults.withCredentials).toBe(true));

  it.each([[401, null], [403, 'ana'], [500, 'ana']])('after a %s the stored user is %s', async (status, expected) => {
    signInAs('User');
    const changed = vi.fn();
    window.addEventListener('auth:changed', changed);
    apiClient.defaults.adapter = () => Promise.reject(apiError(status, {}));

    await expect(apiClient.get('/x')).rejects.toBeDefined();

    expect(localStorage.getItem('username')).toBe(expected);
    expect(changed).toHaveBeenCalledTimes(expected ? 0 : 1);
    window.removeEventListener('auth:changed', changed);
  });
});

it('omits empty filters from list requests', async () => {
  const get = vi.spyOn(apiClient, 'get').mockResolvedValue({ data: {} });

  await getOrganisations({ search: '', type: 'Hiking' }, 2, 10);
  await getAuditLogs({ entityName: '', action: 'Login', dateFrom: '', dateTo: '' }, 1, 10);

  expect(get.mock.calls[0][1]?.params).toEqual({ search: undefined, type: 'Hiking', page: 2, pageSize: 10 });
  expect(get.mock.calls[1][1]?.params).toMatchObject({ entityName: undefined, action: 'Login' });
});
