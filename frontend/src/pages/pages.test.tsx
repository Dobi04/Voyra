import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, renderPage, signInAs } from '../test/utils';
import MyOrganisationsPage from './MyOrganisationsPage';
import OrganisationDetailsPage from './OrganisationDetailsPage';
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

describe('OrganisationDetailsPage', () => {
  const organisation = {
    id: 5, organisationName: 'Tours', organisationLogo: '', organisationDescription: 'About', ownerId: 1, isMember: false,
    ownerUsername: 'owner', visibility: 'Public', status: 'Active', type: 'Hiking', subscriptionType: 'Free',
    monthlyPrice: null, yearlyPrice: null, membersCount: 1, averageRating: 0, ratingsCount: 0, createdAt: '2026-09-05T10:00:00Z',
  };
  const open = (change: object = {}, openAuth = vi.fn()) => {
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { ...organisation, ...change } });
    renderPage(<OrganisationDetailsPage />, '/organisations/:id', '/organisations/5', { theme: 'light', openAuth });
    return openAuth;
  };

  it('asks visitors to log in', async () => {
    const openAuth = open();
    await userEvent.click(await screen.findByRole('button', { name: 'Log in to join organisation' }));
    expect(openAuth).toHaveBeenCalledWith('login');
  });

  it('opens the workspace after joining a free organisation', async () => {
    signInAs('User');
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({});
    open();
    await userEvent.click(await screen.findByRole('button', { name: 'Join organisation' }));
    expect(await screen.findByText('Other page')).toBeInTheDocument();
    expect(post).toHaveBeenCalledWith('/api/Organisation/5/join');
  });

  it('reports a pending payment after joining a paid organisation', async () => {
    signInAs('User');
    vi.spyOn(apiClient, 'post').mockResolvedValue({});
    open({ subscriptionType: 'Paid', monthlyPrice: 10 });
    await userEvent.click(await screen.findByRole('button', { name: 'Join organisation' }));
    expect(await screen.findByText('You joined. Payment is pending.')).toBeInTheDocument();
  });

  it('shows why a join failed', async () => {
    signInAs('User');
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(409, { message: 'Not active.' }));
    open();
    await userEvent.click(await screen.findByRole('button', { name: 'Join organisation' }));
    expect(await screen.findByText('Not active.')).toBeInTheDocument();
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
