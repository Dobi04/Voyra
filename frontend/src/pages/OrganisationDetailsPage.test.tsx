import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, renderPage, signInAs } from '../test/utils';
import OrganisationDetailsPage from './OrganisationDetailsPage';

const details = {
  id: 5, organisationName: 'Blue  Tours', organisationLogo: '/api/uploads/logos/old.png', organisationDescription: 'About us', ownerId: 1,
  isMember: false, myRole: null as string | null, isWaitingForMfa: false, ownerUsername: 'olga', visibility: 'Public', status: 'Active', type: 'Hiking',
  subscriptionType: 'Free', monthlyPrice: null, yearlyPrice: null, membersCount: 3, averageRating: 4.5, ratingsCount: 7,
  isSuspended: false, suspendedUntil: null,
  latitude: 44.8, longitude: 20.4, createdAt: '2026-09-05T10:00:00Z',
  pendingTransfer: null as object | null,
};
const members = [
  { memberId: 1, username: 'olga', role: 'Owner', joinedAt: '2026-09-05T10:00:00Z' },
  { memberId: 2, username: 'petar', role: 'Participant', joinedAt: '2026-09-06T10:00:00Z' },
  { memberId: 3, username: 'dina', role: 'Driver', joinedAt: '2026-09-07T10:00:00Z' },
];

/** One more than fits on a page, so the last one is alone on the second. */
const elevenMembers = [members[0], ...Array.from({ length: 10 }, (_, index) => (
  { memberId: index + 2, username: `user${index + 2}`, role: 'Participant', joinedAt: '2026-09-06T10:00:00Z' }))];

const roles = [
  { role: 'Manager', description: 'Can edit and remove.', requiresMfa: true },
  { role: 'Driver', description: 'Marks a driver.', requiresMfa: false },
  { role: 'Participant', description: 'Can see the members.', requiresMfa: false },
];

/** What the fake API answers. Tests change it to simulate the effect of an action. */
let server: { details: object; members: object[] };

beforeEach(() => { server = { details, members }; });

async function open(change: Partial<Record<keyof typeof details, unknown>> = {}, openAuth = vi.fn()) {
  server.details = { ...details, ...change };
  const get = vi.spyOn(apiClient, 'get').mockImplementation(async (url, config) => {
    if (url.endsWith('/assignable-roles')) return { data: roles };
    if (!url.endsWith('/members')) return { data: server.details };
    const { page, pageSize } = config!.params as { page: number; pageSize: number };
    const { length } = server.members;
    const items = server.members.slice((page - 1) * pageSize, page * pageSize);
    return { data: { items, totalCount: length, page, pageSize, totalPages: Math.ceil(length / pageSize) } };
  });
  renderPage(<OrganisationDetailsPage />, '/organisations/:id', '/organisations/5', { theme: 'light', openAuth });
  await screen.findByRole('heading', { level: 1 });
  return { get, openAuth };
}

const openAs = (myRole: string, change = {}) => {
  signInAs('User');
  return open({ myRole, isMember: true, ...change });
};
const click = (name: string | RegExp) => userEvent.click(screen.getByRole('button', { name }));
const dialog = () => within(screen.getByRole('dialog'));
const clickInDialog = (name: string) => userEvent.click(dialog().getByRole('button', { name }));

describe('what each role sees', () => {
  const buttons = () => screen.queryAllByRole('button').map((button) => button.getAttribute('aria-label') ?? button.textContent);

  it('a visitor sees the details and the number of members, but not the list', async () => {
    const { get, openAuth } = await open();

    expect(screen.getByText('Hiking · Public · 3 members')).toBeInTheDocument();
    expect(screen.getByText('About us')).toBeInTheDocument();
    expect(buttons()).toEqual(['Log in to join organisation']);
    expect(get).toHaveBeenCalledTimes(1);

    await click('Log in to join organisation');
    expect(openAuth).toHaveBeenCalledWith('login');
  });

  it.each(['User', 'Admin'])('an account with the role %s that is not a member can only join', async (role) => {
    signInAs(role);
    const { get } = await open();
    expect(buttons()).toEqual(['Join organisation']);
    expect(get).toHaveBeenCalledTimes(1);
  });

  it.each(['Participant', 'Driver', 'Guide', 'Organiser', 'SomeNewRole'])('a member with the role %s sees the members and can only leave', async (role) => {
    await openAs(role);
    expect(await screen.findByText('petar')).toBeInTheDocument();
    expect(buttons()).toEqual(['Leave organisation']);
  });

  it('the owner can manage, and is told to transfer or delete instead of leaving', async () => {
    await openAs('Owner');
    await screen.findByText('petar');
    expect(buttons()).toEqual(['Edit organisation', 'Change role of petar', 'Remove petar', 'Change role of dina', 'Remove dina', 'Transfer ownership', 'Delete organisation']);
    expect(screen.getByText(/The owner cannot leave. Transfer the ownership first, or delete/)).toBeInTheDocument();
  });

  it('a manager edits and removes, but not the owner and managers', async () => {
    server.members = [...members, { memberId: 4, username: 'mina', role: 'Manager', joinedAt: '2026-09-08T10:00:00Z' }];
    await openAs('Manager');
    await screen.findByText('mina');
    expect(buttons()).toEqual(['Edit organisation', 'Remove petar', 'Remove dina', 'Leave organisation']);
    expect(screen.queryByRole('link', { name: /two-factor/ })).not.toBeInTheDocument();
  });

  it('a manager without two-factor authentication can do the same as a participant, and is told why', async () => {
    await openAs('Manager', { isWaitingForMfa: true });
    await screen.findByText('petar');
    expect(buttons()).toEqual(['Leave organisation']);
    expect(screen.getByRole('link', { name: 'Set up two-factor authentication' })).toHaveAttribute('href', '/account/mfa');
  });

  it('marks who waits for two-factor authentication when the API says so', async () => {
    server.members = [members[0], { ...members[1], role: 'Manager', isWaitingForMfa: true }, { ...members[2], role: 'Manager' }];
    await openAs('Owner');
    expect(await screen.findAllByText('Waiting for two-factor authentication')).toHaveLength(1);
  });

  it('shows prices, but no rating and no placeholder type', async () => {
    await open({ subscriptionType: 'Paid', monthlyPrice: 10, type: 'NoneAdded', membersCount: 1 });
    expect(screen.getByText('Paid · 10.00 per month')).toBeInTheDocument();
    expect(screen.getByText('Public · 1 member')).toBeInTheDocument();
    expect(screen.queryByText(/4\.5|rating/i)).not.toBeInTheDocument();
  });

  it('shows why the organisation did not load', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(404, { message: 'Organisation not found' }));
    renderPage(<OrganisationDetailsPage />, '/organisations/:id', '/organisations/5');
    expect(await screen.findByRole('alert')).toHaveTextContent('Organisation not found');
  });
});

describe('a suspended organisation', () => {
  const suspended = { isSuspended: true, suspendedUntil: '2027-01-26T12:00:00Z', ownerId: null, ownerUsername: null };

  it.each(['Manager', 'Participant'])('is read-only for a %s, who can only leave', async (role) => {
    server.members = members.slice(1);
    await openAs(role, { ...suspended, isWaitingForMfa: role === 'Manager' });
    expect(screen.getByRole('status')).toHaveTextContent('suspended until it gets a new owner');
    expect(screen.getByRole('status')).toHaveTextContent('Jan 26, 2027');
    expect(screen.getByText('The ownership is being transferred')).toBeInTheDocument();
    expect(await screen.findByText('petar')).toBeInTheDocument();
    expect(screen.getAllByRole('button').map((button) => button.textContent)).toEqual(['Leave organisation']);
    expect(screen.queryAllByRole('link', { name: 'Set up two-factor authentication' })).toHaveLength(role === 'Manager' ? 1 : 0);

    await click('Leave organisation');
    expect(dialog().getByText(/You will not be able to see it or join again while it is suspended/)).toBeInTheDocument();
  });
});

describe('joining', () => {
  it.each([['Free', 'You joined.'], ['Paid', 'You joined. Payment is pending.']])('a %s organisation shows the member view', async (subscriptionType, message) => {
    signInAs('User');
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({});
    await open({ subscriptionType, monthlyPrice: subscriptionType === 'Paid' ? 10 : null });
    server.details = { ...server.details, myRole: 'Participant' };
    await click('Join organisation');

    expect(await screen.findByText('petar')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent(message);
    expect(post).toHaveBeenCalledWith('/api/Organisation/5/join');
  });

  it('shows why it failed', async () => {
    signInAs('User');
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(409, { message: 'Not active.' }));
    await open();
    await click('Join organisation');
    expect(await screen.findByText('Not active.')).toBeInTheDocument();
  });
});

describe('editing', () => {
  it('starts with the current values and keeps the logo and the location', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({});
    const post = vi.spyOn(apiClient, 'post');
    await openAs('Owner');
    await click('Edit organisation');

    const name = dialog().getByLabelText('Name');
    await userEvent.clear(name);
    await userEvent.type(name, 'Red Tours');
    server.details = { ...server.details, organisationName: 'Red Tours' };
    await clickInDialog('Save changes');

    expect(await screen.findByRole('heading', { name: 'Red Tours' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(put).toHaveBeenCalledWith('/api/Organisation/5', {
      organisationName: 'Red Tours', organisationLogo: '/api/uploads/logos/old.png', organisationDescription: 'About us',
      visibility: 'Public', type: 'Hiking', subscriptionType: 'Free', latitude: 44.8, longitude: 20.4,
    });
    expect(post).not.toHaveBeenCalled();
  });

  it('a manager does not see the visibility, plan and prices, and sends them unchanged', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({});
    await openAs('Manager', { visibility: 'Private', subscriptionType: 'Paid', monthlyPrice: 10.5, yearlyPrice: null });
    await click('Edit organisation');

    expect(dialog().getAllByRole('textbox').map((field) => field.id)).toEqual(['organisationName', 'organisationDescription', 'type']);
    expect(dialog().queryByRole('combobox')).not.toBeInTheDocument();
    expect(dialog().queryByRole('spinbutton')).not.toBeInTheDocument();
    expect(dialog().getByText(/Only the owner can change the visibility/)).toBeInTheDocument();
    await clickInDialog('Save changes');

    await waitFor(() => expect(put.mock.lastCall![1]).toMatchObject({ visibility: 'Private', subscriptionType: 'Paid', monthlyPrice: 10.5, yearlyPrice: null }));
  });

  it('uploads a new logo once, even when saving has to be repeated', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { url: '/api/uploads/logos/new.png' } });
    const put = vi.spyOn(apiClient, 'put').mockRejectedValueOnce(apiError(403, { message: 'Not allowed.' })).mockResolvedValue({});
    await openAs('Owner');
    await click('Edit organisation');
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: () => 'blob:logo', revokeObjectURL: () => undefined }));
    await userEvent.upload(document.querySelector<HTMLInputElement>('input[type="file"]')!, new File(['x'], 'new.png', { type: 'image/png' }));

    await clickInDialog('Save changes');
    expect(await dialog().findByRole('alert')).toHaveTextContent('Not allowed.');
    await clickInDialog('Save changes');

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(post).toHaveBeenCalledTimes(1);
    expect(put.mock.lastCall![1]).toMatchObject({ organisationLogo: '/api/uploads/logos/new.png' });
  });

  it.each([[500, true], [404, false]])('when refreshing after a save fails with %i, keeping the page is %s', async (status, keeps) => {
    vi.spyOn(apiClient, 'put').mockResolvedValue({});
    const { get } = await openAs('Owner');
    await click('Edit organisation');
    get.mockRejectedValue(apiError(status, { message: 'Refused' }));
    await clickInDialog('Save changes');

    expect(await screen.findByText(keeps ? /could not be refreshed/ : 'Refused')).toBeInTheDocument();
    expect(screen.queryByText('Changes saved.') !== null).toBe(keeps);
    expect(screen.queryByText('About us') !== null).toBe(keeps);
  });

  it('can remove the logo', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({});
    await openAs('Owner');
    await click('Edit organisation');
    await clickInDialog('Remove');
    await clickInDialog('Save changes');
    await waitFor(() => expect(put.mock.lastCall![1]).toMatchObject({ organisationLogo: '' }));
  });
});

describe('changing a role', () => {
  const openDialog = async () => {
    await openAs('Owner');
    await userEvent.click(await screen.findByRole('button', { name: 'Change role of petar' }));
    await dialog().findAllByRole('radio');
  };

  it('shows what each role means and saves only after a confirmation', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({});
    await openDialog();

    expect(dialog().getByRole('radio', { name: /Participant \(current\)/ })).toBeChecked();
    expect(dialog().getByText('Marks a driver.')).toBeInTheDocument();
    expect(dialog().getAllByText(/only after the member turns on two-factor/)).toHaveLength(1);
    expect(dialog().getByRole('button', { name: 'Change role' })).toBeDisabled();

    await userEvent.click(dialog().getByRole('radio', { name: /Manager/ }));
    expect(dialog().getByText(/will change from Participant to/)).toBeInTheDocument();
    expect(put).not.toHaveBeenCalled();
    server.members = [members[0], { ...members[1], role: 'Manager', isWaitingForMfa: true }, members[2]];
    await clickInDialog('Change role');

    expect(await screen.findByText('Waiting for two-factor authentication')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('petar now has the role Manager.');
    expect(put).toHaveBeenCalledWith('/api/Organisation/5/members/2/role', { role: 'Manager' });
  });

  it('stays open and says why the API refused', async () => {
    vi.spyOn(apiClient, 'put').mockRejectedValue(apiError(429, { message: 'You can change up to 30 roles per hour.' }));
    await openDialog();
    await userEvent.click(dialog().getByRole('radio', { name: /Driver/ }));
    await clickInDialog('Change role');
    expect(await dialog().findByRole('alert')).toHaveTextContent('up to 30 roles per hour');
  });

  it('says when the roles did not load', async () => {
    const { get } = await openAs('Owner');
    await screen.findByText('petar');
    get.mockRejectedValue(apiError(403, { message: 'You do not have permission.' }));
    await click('Change role of petar');
    expect(await dialog().findByRole('alert')).toHaveTextContent('You do not have permission.');
    expect(dialog().getByRole('button', { name: 'Change role' })).toBeDisabled();
  });
});

describe('actions that ask first', () => {
  it('removes a member only after a confirmation', async () => {
    const remove = vi.spyOn(apiClient, 'delete').mockResolvedValue({});
    await openAs('Owner');
    await screen.findByText('petar');

    await click('Remove petar');
    await clickInDialog('Cancel');
    expect(remove).not.toHaveBeenCalled();

    await click('Remove petar');
    expect(dialog().getByText('petar')).toBeInTheDocument();
    server.members = [members[0], members[2]];
    server.details = { ...server.details, membersCount: 2 };
    await clickInDialog('Remove member');

    expect(await screen.findByText('Hiking · Public · 2 members')).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByText('petar')).not.toBeInTheDocument());
    expect(remove).toHaveBeenCalledWith('/api/Organisation/5/members/2');
  });

  it('returns to the previous page after removing the only member on the last one', async () => {
    vi.spyOn(apiClient, 'delete').mockResolvedValue({});
    server.members = elevenMembers;
    await openAs('Owner');
    await userEvent.click(await screen.findByRole('button', { name: 'Next' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Remove user11' }));
    server.members = elevenMembers.slice(0, 10);
    await clickInDialog('Remove member');

    expect(await screen.findByText('user10')).toBeInTheDocument();
    expect(screen.queryByText('user11')).not.toBeInTheDocument();
  });

  it('offers it to a member from a later page', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({});
    server.members = elevenMembers;
    await openAs('Owner');
    await click('Transfer ownership');
    await userEvent.click(await dialog().findByRole('button', { name: 'Next' }));
    await userEvent.click(await dialog().findByRole('radio', { name: /user11/ }));
    await clickInDialog('Send offer');
    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/Organisation/5/promote/11'));
  });

  it('a member leaves after a confirmation', async () => {
    const leave = vi.spyOn(apiClient, 'delete').mockResolvedValue({});
    await openAs('Participant', { visibility: 'Private' });
    await click('Leave organisation');
    expect(dialog().getByText(/will not be able to see it or join again/)).toBeInTheDocument();
    expect(leave).not.toHaveBeenCalled();
    await clickInDialog('Leave organisation');

    expect(await screen.findByText('Other page')).toBeInTheDocument();
    expect(leave).toHaveBeenCalledWith('/api/Organisation/5/leave');
  });

  it('sends an offer to a chosen member, stays the owner and can withdraw it', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({});
    await openAs('Owner');
    await click('Transfer ownership');

    expect(await dialog().findAllByRole('radio')).toHaveLength(2); // Not the owner.
    expect(dialog().getByText('you become a regular participant')).toBeInTheDocument();
    expect(dialog().getByRole('button', { name: 'Send offer' })).toBeDisabled();
    await userEvent.click(dialog().getByRole('radio', { name: /petar/ }));
    server.details = { ...server.details, pendingTransfer: { offerId: 9, candidateUsername: 'petar', expiresAt: '2027-01-04T10:00:00Z' } };
    await clickInDialog('Send offer');

    expect(await screen.findByText(/^Offered to petar, who can answer until/)).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('The offer was sent to petar. You stay the owner until they accept it.');
    expect(post).toHaveBeenCalledExactlyOnceWith('/api/Organisation/5/promote/2');
    expect(screen.queryByRole('button', { name: 'Transfer ownership' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Delete organisation' })).toBeInTheDocument();

    post.mockRejectedValueOnce(apiError(500, { message: 'Server down' }));
    await click('Withdraw offer');
    await clickInDialog('Withdraw offer');
    expect(await dialog().findByRole('alert')).toHaveTextContent('Server down');

    server.details = { ...server.details, pendingTransfer: null };
    await clickInDialog('Withdraw offer');
    expect(await screen.findByRole('button', { name: 'Transfer ownership' })).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Organisation/offers/9/withdraw');
    expect(screen.getByRole('status')).toHaveTextContent('The offer was withdrawn. You are still the owner.');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it.each([
    ['accepted', 404, { ownerId: 2, myRole: 'Participant' }, 'The offer can no longer be withdrawn.', 'Leave organisation'],
    ['declined', 409, {}, 'This offer is no longer open.', 'Transfer ownership'],
  ])('shows the current state when the offer was %s before withdrawing', async (_, status, change, text, button) => {
    await openAs('Owner', { pendingTransfer: { offerId: 9, candidateUsername: 'petar', expiresAt: '2027-01-04T10:00:00Z' } });
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(status, { message: 'This offer is no longer open.' }));
    await click('Withdraw offer');
    server.details = { ...server.details, ...change, pendingTransfer: null };
    await clickInDialog('Withdraw offer');

    expect(await screen.findByRole('button', { name: button })).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(text);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByText(/^Offered to/)).not.toBeInTheDocument();
  });

  it('says that there is nobody to transfer to', async () => {
    server.members = [members[0]];
    await openAs('Owner');
    await click('Transfer ownership');
    expect(await dialog().findByText(/There is nobody to transfer to/)).toBeInTheDocument();
    expect(dialog().getByRole('button', { name: 'Send offer' })).toBeDisabled();
  });

  it('deletes only after the name is typed', async () => {
    const remove = vi.spyOn(apiClient, 'delete').mockResolvedValue({});
    await openAs('Owner');
    await click('Delete organisation');

    expect(dialog().getByText('all memberships (3), including yours')).toBeInTheDocument();
    expect(dialog().getByText('all its excursions and notifications')).toBeInTheDocument();
    const input = dialog().getByRole('textbox');
    await userEvent.type(input, 'blue tours{Enter}');
    expect(dialog().getByRole('button', { name: 'Delete permanently' })).toBeDisabled();
    expect(remove).not.toHaveBeenCalled();

    await userEvent.clear(input);
    await userEvent.type(input, 'Blue Tours'); // The stored name has two spaces, which the browser shows as one.
    await clickInDialog('Delete permanently');
    expect(await screen.findByText('Other page')).toBeInTheDocument();
    expect(remove).toHaveBeenCalledWith('/api/Organisation/5');
  });

  it('stays open and says why the API refused', async () => {
    vi.spyOn(apiClient, 'delete').mockRejectedValue(apiError(403, { message: 'You do not have permission to do this in this organisation.' }));
    await openAs('Owner');
    await screen.findByText('petar');
    await click('Remove petar');
    await clickInDialog('Remove member');
    expect(await dialog().findByRole('alert')).toHaveTextContent('You do not have permission');
  });

  it('keeps the focus inside, closes with Escape and returns the focus', async () => {
    await openAs('Participant');
    await click('Leave organisation');
    for (let i = 0; i < 4; i++) await userEvent.tab();
    expect(screen.getByRole('dialog')).toContainElement(document.activeElement as HTMLElement);

    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Leave organisation' })).toHaveFocus();
  });
});
