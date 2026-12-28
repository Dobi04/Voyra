import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, renderPage, signInAs } from '../test/utils';
import { AUDIT_ACTION_OPTIONS, formatAuditAction } from '../types/auditLog';
import HomePage from './HomePage';
import JoinedOrganisationsPage from './JoinedOrganisationsPage';
import MyOrganisationsPage from './MyOrganisationsPage';
import OrganisationsPage from './OrganisationsPage';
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
    vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({ data: url === '/api/Account/mfa' ? { enabledAt: 'x' } : [] }));
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(409, { message: 'You can own up to 2 organisations.' }));
    renderPage(<MyOrganisationsPage />);

    await userEvent.click(await screen.findByRole('button', { name: 'Create your first organisation' }));
    const dialog = within(screen.getByRole('dialog'));
    await userEvent.type(await dialog.findByLabelText('Name'), 'Tours');
    await userEvent.type(dialog.getByLabelText('Description'), 'About');
    await userEvent.click(dialog.getByRole('button', { name: 'Create organisation' }));

    expect(await dialog.findByText('You can own up to 2 organisations.')).toBeInTheDocument();
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<MyOrganisationsPage />);
    expect(await screen.findByText('Server down')).toBeInTheDocument();
  });

  describe('offers to take over an organisation', () => {
    const offer = { id: 9, kind: 'OwnerLeft', organisationId: 5, organisationName: 'Tours', organisationLogo: null, expiresAt: '2027-01-02T10:00:00Z' };
    const owned = { id: 5, organisationName: 'Tours', visibility: 'Public', membersCount: 2, type: 'Hiking' };

    const open = async (isMfaOn = true, kind = 'OwnerLeft') => {
      const data = { offers: [{ ...offer, kind }] as object[], owned: [] as object[] };
      vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({
        data: url.endsWith('/offers') ? data.offers : url.endsWith('/owned') ? data.owned : { enabledAt: isMfaOn ? '2026-12-26T10:00:00Z' : null },
      }));
      renderPage(<MyOrganisationsPage />);
      await userEvent.click(await screen.findByRole('button', { name: 'Answer the offer for Tours' }));
      return { data, post: vi.spyOn(apiClient, 'post'), dialog: within(screen.getByRole('dialog')) };
    };

    it('without two-factor authentication it can be declined, but not accepted', async () => {
      const { data, post, dialog } = await open(false);
      const card = screen.getByRole('heading', { name: 'Tours needs a new owner' }).closest('article')!;
      expect(within(card).getByRole('link', { name: 'Set up two-factor authentication' })).toHaveAttribute('href', '/account/mfa');
      expect(await dialog.findByRole('link', { name: 'Set up two-factor authentication' })).toHaveAttribute('href', '/account/mfa');
      expect(dialog.queryByRole('button', { name: 'Accept' })).not.toBeInTheDocument();

      post.mockImplementationOnce(async () => { data.offers = []; return { data: '' }; });
      await userEvent.click(dialog.getByRole('button', { name: 'Decline' }));
      expect(await screen.findByText('You declined to take over Tours.')).toBeInTheDocument();
      expect(post).toHaveBeenCalledExactlyOnceWith('/api/Organisation/offers/9/decline');
    });

    it('says who offers it, what an owner is responsible for and that it can be passed on', async () => {
      const { dialog } = await open(true, 'Transfer');
      expect(screen.getByRole('heading', { name: 'Tours is offered to you' })).toBeInTheDocument();
      expect(dialog.getByText(/^Its owner wants to transfer it to you/)).toHaveTextContent('responsible for its costs, such as a subscription');
      expect(dialog.getByText(/offer it to another member, who must accept it too/)).toBeInTheDocument();
      expect(dialog.getByText(/stays with its current owner/)).toBeInTheDocument();
      expect(dialog.queryByText(/has left Voyra/)).not.toBeInTheDocument();
    });

    it('does not promise that an organisation without an owner stays with someone', async () => {
      const { dialog } = await open();
      expect(dialog.getByText(/has left Voyra/)).toBeInTheDocument();
      expect(dialog.queryByText(/stays with its current owner/)).not.toBeInTheDocument();
    });

    it('accepts, and shows the organisation', async () => {
      const { data, post, dialog } = await open();
      post.mockImplementationOnce(async () => { data.offers = []; data.owned = [owned]; return { data: '' }; });
      await userEvent.click(dialog.getByRole('button', { name: 'Accept' }));

      expect(await screen.findByText('You are now the owner of Tours.')).toBeInTheDocument();
      expect(post).toHaveBeenCalledWith('/api/Organisation/offers/9/accept');
      expect(await screen.findByRole('button', { name: /2 members/ })).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: /Answer the offer/ })).not.toBeInTheDocument();
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('"Not now" sends nothing and keeps the offer', async () => {
      const { post, dialog } = await open();
      expect(dialog.queryByRole('link')).not.toBeInTheDocument();
      await userEvent.click(dialog.getByRole('button', { name: 'Not now' }));
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Answer the offer for Tours' })).toBeInTheDocument();
      expect(post).not.toHaveBeenCalled();
    });

    it('declines, and says why an answer was refused', async () => {
      const { data, post, dialog } = await open();
      post.mockRejectedValueOnce(apiError(409, { message: 'This offer is no longer open.' }));
      await userEvent.click(dialog.getByRole('button', { name: 'Accept' }));
      expect(await dialog.findByRole('alert')).toHaveTextContent('This offer is no longer open.');

      post.mockImplementationOnce(async () => { data.offers = []; return { data: '' }; });
      await userEvent.click(dialog.getByRole('button', { name: 'Decline' }));
      expect(await screen.findByText('You declined to take over Tours.')).toBeInTheDocument();
      expect(post).toHaveBeenLastCalledWith('/api/Organisation/offers/9/decline');
    });
  });
});

describe('JoinedOrganisationsPage', () => {
  it('marks suspended organisations', async () => {
    const joined = { organisationName: 'Tours', myRole: 'Guide', memberCount: 2, paymentStatus: 'Free' };
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data: [
      { ...joined, organisationId: 1, suspendedUntil: '2027-01-26T12:00:00Z' }, { ...joined, organisationId: 2, organisationName: 'Active', suspendedUntil: null }] });
    renderPage(<JoinedOrganisationsPage />);
    expect(await screen.findByRole('button', { name: /Tours/ })).toHaveTextContent('Suspended until it gets a new owner, by Jan 26, 2027');
    expect(screen.getByRole('button', { name: /Active/ })).not.toHaveTextContent('Suspended');
  });
});

describe('the reminder for Managers without two-factor authentication', () => {
  const organisation = { organisationLogo: null, organisationDescription: '', type: 'Hiking', visibility: 'Public', membersCount: 2, averageRating: 0, ratingsCount: 0, distanceKm: null };
  const summaries = [{ ...organisation, id: 1, organisationName: 'Managed', isWaitingForMfa: true }, { ...organisation, id: 2, organisationName: 'Other', isWaitingForMfa: false }];
  const joined = summaries.map(({ id, ...summary }) => ({ ...summary, organisationId: id, myRole: id === 1 ? 'Manager' : 'Guide', memberCount: 2, paymentStatus: 'Free', suspendedUntil: null }));

  it.each([
    ['Home', <HomePage key="home" />, summaries],
    ['Organisations', <OrganisationsPage key="all" />, { items: summaries, totalCount: 2, page: 1, pageSize: 20, totalPages: 1 }],
    ['Joined Organisations', <JoinedOrganisationsPage key="joined" />, joined],
  ])('is shown once on %s, with a link and no way to close it', async (_, page, data) => {
    vi.spyOn(apiClient, 'get').mockResolvedValue({ data });
    renderPage(page);
    const link = await screen.findByRole('link', { name: 'Set up two-factor authentication' });
    expect(link).toHaveAttribute('href', '/account/mfa');
    expect(link.closest('button')).toBeNull();
    expect(within(link.parentElement!).queryByRole('button')).not.toBeInTheDocument();
    expect(screen.getByText('Other')).toBeInTheDocument();
  });
});

describe('the lists after signing in on the same page', () => {
  it.each([['Home', <HomePage key="home" />], ['Organisations', <OrganisationsPage key="all" />]])('%s loads again', async (_, page) => {
    const get = vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { items: [], totalCount: 0, page: 1, pageSize: 20, totalPages: 0 } });
    renderPage(page);
    await waitFor(() => expect(get).toHaveBeenCalledTimes(1));
    act(() => { signInAs('User'); window.dispatchEvent(new Event('auth:changed')); });
    await waitFor(() => expect(get).toHaveBeenCalledTimes(2));
  });
});

describe('audit log actions', () => {
  it('has a text for every action, in the order of the API', () => {
    expect(AUDIT_ACTION_OPTIONS).toHaveLength(25);
    expect(AUDIT_ACTION_OPTIONS.map((_, index) => formatAuditAction(index).replaceAll(' ', '').replace('Permanently', '').toLowerCase())).toEqual(AUDIT_ACTION_OPTIONS.map((action) => action.toLowerCase()));
    expect(formatAuditAction(25)).toBe('Unknown');
  });
});
