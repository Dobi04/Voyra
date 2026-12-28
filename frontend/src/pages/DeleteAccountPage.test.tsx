import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import * as navigation from '../lib/navigation';
import { apiError, signInAs } from '../test/utils';
import { setMfaSetupState } from '../lib/mfaSetup';
import AccountDeletedPage from './AccountDeletedPage';
import DeleteAccountPage from './DeleteAccountPage';

const tours = { organisationId: 5, organisationName: 'Tours', otherMembersCount: 2, firstCandidate: 'mira' };
const lonely = { organisationId: 6, organisationName: 'Lonely', otherMembersCount: 0, firstCandidate: null };
const hopeless = { organisationId: 7, organisationName: 'Hopeless', otherMembersCount: 1, firstCandidate: null };
const members = [
  { memberId: 1, username: 'olga', role: 'Owner', joinedAt: '2026-09-05T10:00:00Z' },
  { memberId: 2, username: 'petar', role: 'Participant', joinedAt: '2026-09-06T10:00:00Z' },
];
const preview = { deletionDate: '2027-01-26T12:00:00Z', isLastAdministrator: false, hasPassword: true, hasMfa: false, organisations: [] as object[] };

let server: { preview: object };
beforeEach(() => { sessionStorage.clear(); signInAs('User'); });

const open = async (change: Partial<typeof preview> = {}, state: object | null = null) => {
  server = { preview: { ...preview, ...change } };
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({
    data: url.endsWith('/members') ? { items: members, totalCount: 2, page: 1, pageSize: 10, totalPages: 1 } : server.preview,
  }));
  render(
    <MemoryRouter initialEntries={[{ pathname: '/account/delete', state }]}>
      <Routes>
        <Route element={<Outlet context={{ theme: 'light' }} />}>
          <Route path="/account/delete" element={<DeleteAccountPage />} />
          <Route path="/account/deleted" element={<AccountDeletedPage />} />
          <Route path="*" element={<p>Other page</p>} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
  await screen.findByRole('heading', { name: 'Delete account' });
  return vi.spyOn(apiClient, 'post');
};
const click = (name: string) => userEvent.click(screen.getByRole('button', { name }));

describe('DeleteAccountPage', () => {
  it('before a required two-factor setup, Voyra decides who takes over', async () => {
    setMfaSetupState('required');
    const get = vi.spyOn(apiClient, 'get');
    const post = await open({ organisations: [tours] });
    expect(screen.getByText(/turn on two-factor authentication first/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Choose a member/ })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Back to two-factor authentication' })).toHaveAttribute('href', '/account/mfa');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Code from the email'), 'abcd2345');
    post.mockResolvedValueOnce({ data: { deletionDate: '2027-01-27T12:00:00Z' } });
    await click('Delete account');
    expect(await screen.findByText(/Jan 27, 2027/)).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Account/deletion', expect.objectContaining({ organisations: [{ organisationId: tours.organisationId, successorId: null, acceptsDeletion: false }] }));
    expect(get.mock.calls.every(([url]) => !url.endsWith('/members'))).toBe(true);
  });

  it('shows the date, and signs out only after the account is deleted', async () => {
    const post = await open();
    expect(screen.getByText('Jan 26, 2027')).toBeInTheDocument();
    expect(screen.queryByText('Your organisations')).not.toBeInTheDocument();

    post.mockResolvedValueOnce({ data: { message: 'Code sent' } });
    await click('Send code');
    expect(post).toHaveBeenLastCalledWith('/api/Account/deletion/email-code');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Code from the email'), 'abcd2345');
    post.mockRejectedValueOnce(apiError(400, { message: 'Wrong code' }));
    await click('Delete account');
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong code');
    expect(localStorage.getItem('username')).toBe('ana');

    post.mockResolvedValueOnce({ data: { deletionDate: '2027-01-27T12:00:00Z' } });
    await click('Delete account');
    expect(await screen.findByRole('heading', { name: 'Your account is deleted' })).toBeInTheDocument();
    expect(screen.getByText('Jan 27, 2027')).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Account/deletion', { password: 'password1', code: 'ABCD2345', organisations: [] });
    await waitFor(() => expect({ ...localStorage }).toEqual({}));
  });

  it('lets Voyra decide by default, and warns about organisations that will be deleted', async () => {
    const post = await open({ hasMfa: true, organisations: [tours, lonely, hopeless] });
    expect(screen.getByText(/Voyra decides/)).toHaveTextContent('mira gets the first offer');
    expect(screen.getByText(/You are the only member/)).toHaveTextContent('will be deleted on Jan 26, 2027');
    expect(screen.getByText(/There is no Manager who could take over/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Choose a member of Lonely' })).not.toBeInTheDocument();

    expect(screen.queryByRole('button', { name: 'Send code' })).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
    post.mockResolvedValueOnce({ data: { deletionDate: preview.deletionDate } });
    await click('Delete account');
    await screen.findByRole('heading', { name: 'Your account is deleted' });
    expect(post).toHaveBeenLastCalledWith('/api/Account/deletion', { password: 'password1', code: '123456', organisations: [
      { organisationId: 5, successorId: null, acceptsDeletion: false },
      { organisationId: 6, successorId: null, acceptsDeletion: true },
      { organisationId: 7, successorId: null, acceptsDeletion: true },
    ] });
  });

  it('keeps the chosen member while the user confirms with Google', async () => {
    const openPage = vi.spyOn(navigation, 'openExternalPage').mockImplementation(() => undefined);
    const post = await open({ hasPassword: false, organisations: [hopeless] });
    await click('Choose a member of Hopeless');
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByRole('button', { name: 'Choose' })).toBeDisabled();
    await userEvent.click(await dialog.findByRole('radio', { name: /petar/ }));
    expect(dialog.queryByRole('radio', { name: /olga/ })).not.toBeInTheDocument();
    await userEvent.click(dialog.getByRole('button', { name: 'Choose' }));
    expect(screen.getByText('petar')).toBeInTheDocument();
    expect(screen.queryByText(/will be deleted on/)).not.toBeInTheDocument();

    expect(screen.queryByRole('button', { name: 'Delete account' })).not.toBeInTheDocument();
    post.mockResolvedValueOnce({ data: { url: 'https://accounts.google.com/x' } });
    await click('Confirm with Google');
    expect(post).toHaveBeenLastCalledWith('/api/Account/google/confirm', { action: 'AccountDelete' });
    expect(openPage).toHaveBeenCalled();
  });

  it('continues after Google without asking for a code', async () => {
    sessionStorage.setItem('accountDeletionChoices', JSON.stringify({ 7: { memberId: 2, username: 'petar' } }));
    const post = await open({ hasPassword: false, organisations: [hopeless] }, { confirmedAction: 'AccountDelete' });
    expect(screen.getByText('petar')).toBeInTheDocument();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();
    post.mockResolvedValueOnce({ data: { deletionDate: preview.deletionDate } });
    await click('Delete account');
    await screen.findByRole('heading', { name: 'Your account is deleted' });
    expect(post).toHaveBeenLastCalledWith('/api/Account/deletion', { code: '', organisations: [{ organisationId: 7, successorId: 2, acceptsDeletion: false }] });
    expect(sessionStorage.getItem('accountDeletionChoices')).toBeNull();
  });

  it('forgets earlier choices on a new visit, and ignores a confirmation of another action', async () => {
    sessionStorage.setItem('accountDeletionChoices', JSON.stringify({ 7: { memberId: 2, username: 'petar' } }));
    await open({ hasPassword: false, organisations: [hopeless] }, { confirmedAction: 'MfaDisable' });
    expect(screen.queryByText('petar')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Confirm with Google' })).toBeInTheDocument();
  });

  it('shows the new state when something has changed', async () => {
    const post = await open({ hasMfa: true, organisations: [tours] });
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
    server.preview = { ...preview, hasMfa: true, organisations: [{ ...tours, firstCandidate: null }] };
    post.mockRejectedValueOnce(apiError(409, { message: 'Your organisations have just changed.' }));
    await click('Delete account');
    expect(await screen.findByRole('alert')).toHaveTextContent('Your organisations have just changed.');
    await waitFor(() => expect(screen.getByText(/There is no Manager/)).toBeInTheDocument());
    expect(localStorage.getItem('username')).toBe('ana');
  });

  it('does not let the only administrator continue', async () => {
    await open({ isLastAdministrator: true });
    expect(screen.getByRole('alert')).toHaveTextContent('You are the only administrator');
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});
