import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import * as navigation from '../lib/navigation';
import { apiError, renderPage } from '../test/utils';
import MfaPage from './MfaPage';

const off = { enabledAt: null, isRequired: false, hasPassword: true, recoveryCodesLeft: 0 };
const on = { enabledAt: '2026-12-26T10:00:00Z', isRequired: false, hasPassword: true, recoveryCodesLeft: 9 };
const setup = { uri: 'otpauth://totp/Voyra:ana?secret=ABCDEFGH', manualKey: 'ABCDEFGH', expiresAt: '2026-12-26T10:10:00Z' };
const codes = ['AAAA-BBBB-CCCC-DDDD', 'EEEE-FFFF-GGGG-HHHH'];

const open = async (...statuses: object[]) => openWith(null, ...statuses);

const openWith = async (state: object | null, ...statuses: object[]) => {
  const queue = [...statuses];
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({
    data: url === '/api/Auth/me' ? { username: 'ana', role: 'User', mfaSetupRequired: false } : queue.length > 1 ? queue.shift() : queue[0],
  }));
  renderPage(<MfaPage />, '/', { pathname: '/', state });
  await screen.findByRole('heading', { name: 'Two-factor authentication' });
  return vi.spyOn(apiClient, 'post');
};

const click = (name: string) => userEvent.click(screen.getByRole('button', { name }));

describe('MfaPage', () => {
  it('turns MFA on step by step and shows the recovery codes once', async () => {
    const post = await open(off, on);
    await click('Start setup');
    post.mockResolvedValueOnce({ data: { message: 'Code sent' } });
    await click('Send code');
    expect(await screen.findByRole('status')).toHaveTextContent('Code sent');
    expect(post).toHaveBeenLastCalledWith('/api/Account/mfa/setup/email-code');

    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Code from the email'), 'abcd2345');
    post.mockResolvedValueOnce({ data: setup });
    await click('Continue');

    expect(await screen.findByTitle('QR code for the authenticator app')).toBeInTheDocument();
    expect(screen.getByTestId('manual-key')).toHaveTextContent('ABCD EFGH');
    expect(post).toHaveBeenLastCalledWith('/api/Account/mfa/setup', { password: 'password1', code: 'ABCD2345' });

    post.mockRejectedValueOnce(apiError(400, { message: 'Wrong code' }));
    await userEvent.type(screen.getByLabelText('Code from the new app'), '111111');
    await click('Confirm');
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong code');

    post.mockResolvedValueOnce({ data: { recoveryCodes: codes } });
    await userEvent.type(screen.getByLabelText('Code from the new app'), '123456');
    await click('Confirm');
    for (const code of codes) expect(await screen.findByText(code)).toBeInTheDocument();

    await click('I have saved the codes');
    expect(await screen.findByText('Two-factor authentication is on.')).toBeInTheDocument();
    expect(screen.queryByText(codes[0])).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Turn off' })).toBeInTheDocument();
  });

  it('copies and downloads the recovery codes', async () => {
    const user = userEvent.setup();
    const post = await open(on);
    await click('New recovery codes');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
    post.mockResolvedValueOnce({ data: { recoveryCodes: codes } });
    await click('Create codes');
    await screen.findByText(codes[0]);

    await user.click(screen.getByRole('button', { name: 'Copy' }));
    expect(await navigator.clipboard.readText()).toBe(codes.join('\n'));

    let file: Blob | undefined;
    URL.createObjectURL = vi.fn((blob: Blob) => { file = blob; return 'blob:codes'; });
    URL.revokeObjectURL = vi.fn();
    const clickLink = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    await click('Download');
    expect(clickLink).toHaveBeenCalled();
    expect(file!.size).toBeGreaterThan(codes.join('\n').length);
  });

  it('replaces the app without new recovery codes', async () => {
    const post = await open(on, on);
    await click('Replace app');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
    post.mockResolvedValueOnce({ data: setup });
    await click('Continue');
    post.mockResolvedValueOnce({ data: { recoveryCodes: [] } });
    await userEvent.type(await screen.findByLabelText('Code from the new app'), '654321');
    await click('Confirm');

    expect(await screen.findByText(/new authenticator app is connected/)).toBeInTheDocument();
  });

  it('turns MFA off, and keeps the form open after a wrong code', async () => {
    const post = await open(on, off);
    await click('Turn off');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '000000');
    post.mockRejectedValueOnce(apiError(400, { message: 'Wrong code' }));
    await click('Turn off');
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong code');
    expect(screen.getByLabelText('Password')).toHaveValue('password1');

    post.mockResolvedValueOnce({ data: { message: 'It is off.' } });
    await click('Turn off');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Start setup' })).toBeInTheDocument());
    expect(screen.getByRole('status')).toHaveTextContent('It is off.');
  });

  it('does not offer turning MFA off when the role requires it', async () => {
    await open({ ...on, isRequired: true });
    expect(screen.queryByRole('button', { name: 'Turn off' })).not.toBeInTheDocument();
    expect(screen.getByText(/cannot be turned off/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Replace app' })).toBeInTheDocument();
  });

  describe('without a password', () => {
    it.each([
      ['Replace app', 'MfaReplaceApp'],
      ['New recovery codes', 'MfaNewRecoveryCodes'],
      ['Turn off', 'MfaDisable'],
    ])('asks Google to confirm "%s"', async (button, action) => {
      const openPage = vi.spyOn(navigation, 'openExternalPage').mockImplementation(() => undefined);
      const post = await open({ ...on, hasPassword: false });
      await click(button);
      expect(screen.queryByLabelText('Password')).not.toBeInTheDocument();
      expect(screen.queryByLabelText('Authenticator or recovery code')).not.toBeInTheDocument();

      post.mockResolvedValueOnce({ data: { url: 'https://accounts.google.com/x' } });
      await click('Confirm with Google');
      expect(post).toHaveBeenCalledWith('/api/Account/google/confirm', { action });
      expect(openPage).toHaveBeenCalledWith('https://accounts.google.com/x');
    });

    it('continues the confirmed action with only a code, and asks again for the next one', async () => {
      const passwordless = { ...on, hasPassword: false };
      const post = await openWith({ confirmedAction: 'MfaNewRecoveryCodes' }, passwordless, passwordless);
      expect(screen.getByText(/Confirmed with Google/)).toBeInTheDocument();
      await userEvent.type(screen.getByLabelText('Authenticator or recovery code'), '123456');
      post.mockResolvedValueOnce({ data: { recoveryCodes: codes } });
      await click('Create codes');
      await screen.findByText(codes[0]);
      expect(post).toHaveBeenLastCalledWith('/api/Account/mfa/recovery-codes', { code: '123456' });

      await click('I have saved the codes');
      await userEvent.click(await screen.findByRole('button', { name: 'New recovery codes' }));
      expect(screen.getByRole('button', { name: 'Confirm with Google' })).toBeInTheDocument();
    });

    it('ignores a confirmation of another action', async () => {
      await openWith({ confirmedAction: 'MfaReplaceApp' }, { ...on, hasPassword: false });
      await click('Cancel');
      await click('Turn off');
      expect(screen.getByRole('button', { name: 'Confirm with Google' })).toBeInTheDocument();
    });
  });

  it('shows a loading error', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, { message: 'Server down' }));
    renderPage(<MfaPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Server down');
  });
});
