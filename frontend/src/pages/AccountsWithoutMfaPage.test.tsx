import { screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import AdminMfaCard from '../features/admin/AdminMfaCard';
import { apiError, renderPage } from '../test/utils';
import AccountsWithoutMfaPage from './AccountsWithoutMfaPage';

const account = { id: 1, username: 'mina-admin', name: 'Mina', surname: 'Minic', email: 'mina@example.test', role: 'Admin' };

it('lists the administrators without MFA', async () => {
  vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: [account], totalCount: 1, totalPages: 1 } });
  renderPage(<AccountsWithoutMfaPage />);
  expect(await screen.findByText('mina-admin')).toBeInTheDocument();
  expect(screen.getByText(/mina@example.test/)).toBeInTheDocument();
});

it('says when every administrator uses MFA', async () => {
  vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: [], totalCount: 0, totalPages: 0 } });
  renderPage(<AccountsWithoutMfaPage />);
  expect(await screen.findByText('Every administrator uses two-factor authentication.')).toBeInTheDocument();
});

it('shows the number in the admin panel, with a link to the list', async () => {
  vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: [account], totalCount: 3, totalPages: 3 } });
  renderPage(<AdminMfaCard isDark={false} />);
  expect(await screen.findByText('3')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'View list' })).toHaveAttribute('href', '/admin/mfa');
});

it('does not show a number when loading fails', async () => {
  vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
  renderPage(<AdminMfaCard isDark={false} />);
  expect(await screen.findByRole('alert')).toHaveTextContent('Server down');
});
