import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import * as navigation from '../lib/navigation';
import { apiError, renderPage } from '../test/utils';
import GooglePage from './GooglePage';

const connected = { hasPassword: true, googleConnectedAt: '2026-12-27T10:00:00Z' };
const notConnected = { hasPassword: true, googleConnectedAt: null };

const open = async (account: object, { isMfaOn = false, isEnabled = true, state = null as object | null } = {}) => {
  const data: Record<string, object> = {
    '/api/Account': account,
    '/api/Account/mfa': { enabledAt: isMfaOn ? '2026-12-26T10:00:00Z' : null },
    '/api/Auth/google': { isEnabled },
  };
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({ data: data[url] }));
  renderPage(<GooglePage />, '/', { pathname: '/', state });
  await screen.findByRole('heading', { name: 'Google account' });
  return { post: vi.spyOn(apiClient, 'post'), data };
};

const click = (name: string) => userEvent.click(screen.getByRole('button', { name }));

describe('GooglePage', () => {
  it('opens Google to connect an account', async () => {
    const openPage = vi.spyOn(navigation, 'openExternalPage').mockImplementation(() => undefined);
    const { post } = await open(notConnected);
    post.mockResolvedValueOnce({ data: { url: 'https://accounts.google.com/x' } });
    await userEvent.click(await screen.findByRole('button', { name: 'Connect Google' }));
    expect(post).toHaveBeenCalledWith('/api/Account/google/connect/start', undefined);
    expect(openPage).toHaveBeenCalledWith('https://accounts.google.com/x');
  });

  it('connects after the password and an emailed code', async () => {
    const { post, data } = await open(notConnected, { state: { connectingEmail: 'ana@gmail.com' } });
    expect(screen.getByText('ana@gmail.com')).toBeInTheDocument();
    post.mockResolvedValueOnce({ data: { message: 'Code sent' } });
    await click('Send code');
    expect(await screen.findByRole('status')).toHaveTextContent('Code sent');
    expect(post).toHaveBeenLastCalledWith('/api/Account/google/connect/email-code', undefined);

    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Code from the email'), 'abcd2345');
    post.mockRejectedValueOnce(apiError(400, { message: 'Wrong code' }));
    await click('Connect Google');
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong code');

    post.mockResolvedValueOnce({ data: { message: 'Google is connected.' } });
    data['/api/Account'] = connected;
    await click('Connect Google');
    expect(await screen.findByText('Google is connected.')).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Account/google/connect', { password: 'password1', code: 'ABCD2345' });
    expect(screen.getByText('Connected')).toBeInTheDocument();
  });

  it('disconnects with a code from the app when MFA is on', async () => {
    const { post, data } = await open(connected, { isMfaOn: true });
    await click('Disconnect Google');
    expect(screen.queryByRole('button', { name: 'Send code' })).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
    post.mockResolvedValueOnce({ data: { message: 'Google is disconnected.' } });
    data['/api/Account'] = notConnected;
    await click('Disconnect Google');
    expect(await screen.findByText('Google is disconnected.')).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Account/google/disconnect', { password: 'password1', code: '123456' });
  });

  it('explains how to add a password when Google is the only way to sign in', async () => {
    await open({ ...connected, hasPassword: false });
    expect(screen.queryByRole('button', { name: 'Disconnect Google' })).not.toBeInTheDocument();
    expect(screen.getByText(/Forgot password/)).toBeInTheDocument();
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<GooglePage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Server down');
  });
});
