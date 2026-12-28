import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import UserPanel from '../layouts/sidebar/userPanel';
import { apiError, renderPage } from '../test/utils';
import AccountPage from './AccountPage';

const account = {
  name: 'Ana', surname: 'Anic', username: 'ana', email: 'ana@example.test', role: 'User', createdAt: '2026-09-05T10:00:00Z', hasPassword: true, googleConnectedAt: null,
};

const open = async (mfa: object = { enabledAt: null, isRequired: false, recoveryCodesLeft: 0 }, google: { isEnabled?: boolean; connectedAt?: string } = {}) => {
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({
    data: url === '/api/Account/mfa' ? mfa
      : url === '/api/Auth/google' ? { isEnabled: google.isEnabled ?? false }
        : { ...account, googleConnectedAt: google.connectedAt ?? null },
  }));
  renderPage(<AccountPage />);
  await screen.findByRole('heading', { name: 'My account' });
};

describe('AccountPage', () => {
  it('shows the details, and lets only the names be edited', async () => {
    await open();

    ['ana', 'ana@example.test', 'User'].forEach((text) => expect(screen.getByText(text)).toBeInTheDocument());
    expect(screen.getByText('Your email address cannot be changed.')).toBeInTheDocument();
    expect(screen.getAllByRole('textbox')).toEqual([screen.getByLabelText('Name'), screen.getByLabelText('Surname')]);
  });

  it.each([
    [null, 'Off', 'Set up'],
    ['2026-12-26T10:00:00Z', 'On', 'Manage'],
  ])('links to the two-factor settings (%s)', async (enabledAt, badge, link) => {
    await open({ enabledAt, isRequired: false, recoveryCodesLeft: 10 });
    expect(await screen.findByText(badge)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: link })).toHaveAttribute('href', '/account/mfa');
  });

  it.each([
    [{ isEnabled: true }, 'Connect Google'],
    [{ isEnabled: true, connectedAt: '2026-12-27T10:00:00Z' }, 'Manage Google'],
    [{ isEnabled: false, connectedAt: '2026-12-27T10:00:00Z' }, 'Manage Google'],
  ])('links to the Google settings (%o)', async (google, link) => {
    await open(undefined, google);
    expect(await screen.findByRole('link', { name: link })).toHaveAttribute('href', '/account/google');
  });

  it('links to deleting the account', async () => {
    await open();
    expect(screen.getByRole('link', { name: 'Delete account' })).toHaveAttribute('href', '/account/delete');
  });

  it('hides Google when it is not configured', async () => {
    await open();
    expect(await screen.findByText('Off')).toBeInTheDocument();
    expect(screen.queryByText('Google account')).not.toBeInTheDocument();
  });

  it('saves trimmed names', async () => {
    const put = vi.spyOn(apiClient, 'put').mockResolvedValue({ data: { ...account, name: 'Mina' } });
    await open();
    const save = screen.getByRole('button', { name: 'Save changes' });
    expect(save).toBeDisabled();

    await userEvent.clear(screen.getByLabelText('Name'));
    expect(save).toBeDisabled();
    await userEvent.type(screen.getByLabelText('Name'), ' Mina ');
    await userEvent.click(save);

    expect(await screen.findByText('Your details are saved.')).toBeInTheDocument();
    expect(put).toHaveBeenCalledWith('/api/Account', { name: 'Mina', surname: 'Anic' });
    expect(screen.getByLabelText('Name')).toHaveValue('Mina');
    expect(save).toBeDisabled();
  });

  it('keeps the input when saving fails', async () => {
    vi.spyOn(apiClient, 'put').mockRejectedValue(apiError(500, { message: 'Server down' }));
    await open();

    await userEvent.type(screen.getByLabelText('Surname'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Server down');
    expect(screen.getByLabelText('Surname')).toHaveValue('Anicx');
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled();
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<AccountPage />);
    expect(await screen.findByText('Server down')).toBeInTheDocument();
  });
});

it.each([[true, false], [true, true], [false, false]])('the user panel links to the account only when it can be opened (signed in: %s, must set up MFA: %s)', (isLoggedIn, mustSetUpMfa) => {
  const classes = { subtleText: '', userPanel: '', logoutButton: '', secondaryButton: '' };
  render(
    <MemoryRouter>
      <UserPanel classes={classes} isCollapsed={false} isLoggedIn={isLoggedIn} username="ana" role="User" mustSetUpMfa={mustSetUpMfa} onNavigate={vi.fn()} onLogout={vi.fn()} onOpenAuth={vi.fn()} />
    </MemoryRouter>,
  );
  const link = screen.queryByRole('link', { name: 'My account' });
  if (isLoggedIn) expect(screen.getByRole('button', { name: 'Log out' })).toBeInTheDocument();
  if (isLoggedIn && !mustSetUpMfa) expect(link).toHaveAttribute('href', '/account');
  else expect(link).not.toBeInTheDocument();
});
