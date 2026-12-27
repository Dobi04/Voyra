import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, renderPage, signInAs } from '../test/utils';
import MyOrganisationsPage from './MyOrganisationsPage';
import PaymentsPage from './PaymentsPage';

describe('PaymentsPage', () => {
  it.each(['User', 'Admin'])('says that payments are not ready and offers no actions to %s', (role) => {
    signInAs(role);
    renderPage(<PaymentsPage />);
    expect(screen.getByText('Coming soon')).toBeInTheDocument();
    expect(screen.queryByText(/role/i)).not.toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});

describe('MyOrganisationsPage', () => {
  it('offers to create the first organisation when empty and shows why creating was refused', async () => {
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: [] });
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(409, { message: 'You can own up to 2 organisations.' }));
    renderPage(<MyOrganisationsPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Create your first organisation' }));
    const dialog = within(screen.getByRole('dialog'));
    await userEvent.type(dialog.getByLabelText('Name'), 'Tours');
    await userEvent.type(dialog.getByLabelText('Description'), 'About');
    await userEvent.click(dialog.getByRole('button', { name: 'Create organisation' }));

    expect(await dialog.findByText('You can own up to 2 organisations.')).toBeInTheDocument();
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<MyOrganisationsPage />);
    expect(await screen.findByText('Server down')).toBeInTheDocument();
  });
});
