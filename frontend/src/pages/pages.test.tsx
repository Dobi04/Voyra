import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, renderPage, signInAs } from '../test/utils';
import MyOrganisationsPage from './MyOrganisationsPage';
import OrganisationDetailsPage from './OrganisationDetailsPage';
import PaymentsPage from './PaymentsPage';

describe('PaymentsPage', () => {
  it.each(['User', 'Owner', 'Admin'])('never offers the Admin role to %s', (role) => {
    signInAs(role);
    renderPage(<PaymentsPage />);
    expect(screen.queryByRole('button', { name: /admin/i })).not.toBeInTheDocument();
    expect(screen.queryAllByRole('button')).toHaveLength(role === 'Admin' ? 0 : 2);
  });

  it('says that payments are not ready and that the role buttons are a demonstration', () => {
    signInAs('User');
    renderPage(<PaymentsPage />);
    expect(screen.getByText('Coming soon')).toBeInTheDocument();
    expect(screen.getByText(/only here to demonstrate how roles work/)).toBeInTheDocument();
  });

  it('switches to Owner', async () => {
    signInAs('User');
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { username: 'ana', role: 'Owner' } });
    renderPage(<PaymentsPage />);

    await userEvent.click(screen.getByRole('button', { name: 'Become Organizer' }));

    expect(await screen.findByText('Current role: Owner')).toBeInTheDocument();
    expect(post).toHaveBeenCalledWith('/api/Auth/change-role', { role: 'Owner' });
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
  it('shows the empty state', async () => {
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: [] });
    renderPage(<MyOrganisationsPage />);
    expect(await screen.findByText('No organisations you created yet.')).toBeInTheDocument();
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<MyOrganisationsPage />);
    expect(await screen.findByText('Server down')).toBeInTheDocument();
  });
});
