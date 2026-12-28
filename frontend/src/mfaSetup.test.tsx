import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from './api/client';
import App from './App';
import { getMfaSetupState, isAllowedBeforeMfaSetup, saveReturnPath, setMfaSetupState, takeReturnPath } from './lib/mfaSetup';
import { apiError, signInAs } from './test/utils';

const codes = ['AAAA-BBBB-CCCC-DDDD', 'EEEE-FFFF-GGGG-HHHH'];
const originalAdapter = apiClient.defaults.adapter;
let server: { username: string | null; role: string; mustSetUp: boolean; hasPassword: boolean; google: object; requests: string[] };

/** Behaves like the API: refuses everything except the setup with 403 and a code. */
beforeEach(() => {
  server = { username: 'ana', role: 'User', mustSetUp: true, hasPassword: true, google: {}, requests: [] };
  vi.stubGlobal('matchMedia', () => ({ matches: false }));
  apiClient.defaults.adapter = async (config) => {
    const url = config.url!;
    server.requests.push(url);
    const answer = (data: unknown) => ({ data, status: 200, statusText: '', headers: {}, config });
    const user = { username: server.username, role: server.role };
    if (url === '/api/Auth/me') return answer({ ...user, mfaSetupRequired: server.username !== null && server.mustSetUp });
    if (url === '/api/Auth/login') { server.username = 'ana'; return answer({ username: 'ana', role: server.role }); }
    if (url === '/api/Auth/logout') { server.username = null; return answer(''); }
    if (url === '/api/Auth/google/result') return answer(server.google);
    if (url === '/api/Account/mfa') return answer({ enabledAt: server.mustSetUp ? null : '2026-12-28T10:00:00Z', isRequired: true, hasPassword: server.hasPassword, recoveryCodesLeft: 10 });
    if (url === '/api/Account/mfa/setup') return answer({ uri: 'otpauth://totp/x', manualKey: 'ABCDEFGH', expiresAt: '2026-12-28T10:10:00Z' });
    if (url === '/api/Account/mfa/confirm') { server.mustSetUp = false; return answer({ recoveryCodes: codes }); }
    if (url === '/api/Account/deletion') return answer({ deletionDate: '2027-01-26T12:00:00Z', isLastAdministrator: false, hasPassword: true, hasMfa: false, organisations: [] });
    if (server.username !== null && server.mustSetUp) throw apiError(403, { message: 'Your role requires two-factor authentication.', code: 'MfaSetupRequired' });
    return answer(url === '/api/Organisation' ? { items: [], totalCount: 0, page: 1, pageSize: 20, totalPages: 0 } : []);
  };
});
afterEach(() => {
  apiClient.defaults.adapter = originalAdapter;
  window.history.replaceState(null, '', '/');
});

function open(path: string) {
  window.history.replaceState(null, '', path);
  setMfaSetupState('unknown'); // As after loading the page.
  const navigations = vi.spyOn(window.history, 'replaceState');
  return { ...render(<App />), navigations };
}

const click = async (name: string) => userEvent.click(await screen.findByRole('button', { name }));

async function setUp() {
  if (server.hasPassword) {
    await click('Start setup');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
  }
  await userEvent.type(await screen.findByLabelText('Code from the email'), 'abcd2345');
  await click('Continue');
  await userEvent.type(await screen.findByLabelText('Code from the new app'), '123456');
  await click('Confirm');
  expect(await screen.findByText(codes[0])).toBeInTheDocument();
}

const setupNotice = () => screen.findByRole('heading', { name: 'Set this up to continue' });

describe('required two-factor authentication', () => {
  it.each([
    ['User', '/'], ['User', '/organisations?search=x'], ['User', '/organisations/5'], ['User', '/my-organisations'], ['User', '/joined-organisations'],
    ['User', '/payments'], ['User', '/account'], ['User', '/account/google'], ['Admin', '/admin'], ['Admin', '/admin/mfa'],
  ])('a direct address opens the setup instead (%s, %s)', async (role, path) => {
    signInAs(role);
    server.role = role;
    const { navigations } = open(path);

    await setupNotice();
    expect(window.location.pathname).toBe('/account/mfa');
    expect(navigations.mock.calls.length).toBeLessThan(5); // No loop.
    // The refused page never started loading.
    expect(new Set(server.requests)).toEqual(new Set(['/api/Auth/me', '/api/Account/mfa']));
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Back to my account' })).not.toBeInTheDocument();
    expect(JSON.stringify({ ...localStorage })).not.toMatch(/mfa/i); // Only in memory.
  });

  it('opens the requested page only after the recovery codes are saved, in the same session', async () => {
    signInAs('User');
    open('/organisations?search=x');
    await setUp();

    // Still here with the codes, also when the window gets the focus again.
    act(() => { window.dispatchEvent(new Event('focus')); });
    await waitFor(() => expect(getMfaSetupState()).toBe('notRequired'));
    expect(screen.getByText(codes[0])).toBeInTheDocument();
    expect(window.location.pathname).toBe('/account/mfa');

    await click('I have saved the codes');
    expect(await screen.findByRole('heading', { name: 'Organisations' })).toBeInTheDocument();
    expect(window.location.pathname + window.location.search).toBe('/organisations?search=x');
    expect(screen.getByRole('navigation')).toBeInTheDocument();
    expect(server.requests).toContain('/api/Organisation');
  });

  it('stays on the page after the setup when it was opened directly', async () => {
    signInAs('User');
    open('/account/mfa');
    await setUp();
    await click('I have saved the codes');
    expect(await screen.findByText('Two-factor authentication is on.')).toBeInTheDocument();
    expect(await screen.findByRole('navigation')).toBeInTheDocument();
    expect(screen.queryByText('Set this up to continue')).not.toBeInTheDocument();
  });

  it('asks again after a refresh, and is gone after a refresh with the setup finished', async () => {
    signInAs('User');
    const first = open('/my-organisations');
    await setupNotice();
    first.unmount();
    const second = open(window.location.pathname);
    await setupNotice();
    second.unmount();

    server.mustSetUp = false;
    open('/my-organisations');
    expect(await screen.findByRole('heading', { name: 'My Organisations' })).toBeInTheDocument();
  });

  it('opens the setup right after a login, without showing another page', async () => {
    server.username = null;
    open('/');
    await screen.findByText('No organisations found.');
    server.requests = [];
    await userEvent.click((await screen.findAllByRole('button', { name: 'Log in' }))[0]);
    await userEvent.type(screen.getByLabelText('Username'), 'ana');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await userEvent.click(screen.getAllByRole('button', { name: 'Log in' }).at(-1)!);

    await setupNotice();
    expect(server.requests.filter((url) => url !== '/api/Auth/google')).toEqual(['/api/Auth/login', '/api/Auth/me', '/api/Account/mfa']);
    await setUp();
    await click('I have saved the codes');
    await waitFor(() => expect(window.location.pathname).toBe('/'));
  });

  it('opens the setup after a Google sign-in, and lets Google confirm it', async () => {
    server.hasPassword = false;
    server.google = { step: 'SignedIn', returnPath: '/my-organisations' };
    const first = open('/auth/google');
    await setupNotice();
    first.unmount();

    // The browser has left the application and returned.
    server.google = { step: 'Confirmed', returnPath: '/account/mfa', action: 'MfaSetup' };
    open('/auth/google');
    await screen.findByText(/Confirmed with Google/);
    await setUp();
    await click('I have saved the codes');
    expect(await screen.findByRole('heading', { name: 'My Organisations' })).toBeInTheDocument();
  });

  it('follows a refusal in an open session, when the user has just become an owner', async () => {
    signInAs('User');
    server.mustSetUp = false;
    open('/');
    await screen.findByText('No organisations found.');

    server.mustSetUp = true;
    await userEvent.click(screen.getByRole('link', { name: 'Joined Organisations' }));
    await setupNotice();
    expect(window.location.pathname).toBe('/account/mfa');
  });

  it('follows the end of the rule when the window gets the focus', async () => {
    signInAs('User');
    open('/payments');
    await setupNotice();
    server.mustSetUp = false; // For example, someone else has taken over the last organisation.
    act(() => { window.dispatchEvent(new Event('focus')); });
    await waitFor(() => expect(window.location.pathname).toBe('/payments'));
    expect(await screen.findByRole('navigation')).toBeInTheDocument();
  });

  it('shows the new state when another tab has finished the setup and no page was asked for', async () => {
    signInAs('User');
    open('/account/mfa');
    await setupNotice();
    server.mustSetUp = false;
    act(() => { window.dispatchEvent(new Event('focus')); });
    expect(await screen.findByRole('button', { name: 'Replace app' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Start setup' })).not.toBeInTheDocument();
  });

  it('never shows a page of the signed-in user before the answer when another tab signs in', async () => {
    server.username = null;
    open('/');
    await screen.findByText('No organisations found.');
    server.username = 'ana';
    server.requests = [];
    signInAs('User');
    act(() => { window.dispatchEvent(new StorageEvent('storage', { key: 'username', newValue: 'ana' })); });
    expect(screen.getByRole('status')).toHaveTextContent('Loading...');
    await setupNotice();
    expect(server.requests).toEqual(['/api/Auth/me', '/api/Account/mfa']);
  });

  it('allows logging out and deleting the account', async () => {
    signInAs('User');
    open('/organisations');
    await userEvent.click(await screen.findByRole('link', { name: 'Delete my account instead' }));
    expect(await screen.findByRole('heading', { name: 'Delete account' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('link', { name: 'Back to two-factor authentication' }));

    await setupNotice();
    await userEvent.click(screen.getAllByRole('button', { name: 'Log out' }).at(-1)!);
    await waitFor(() => expect(window.location.pathname).toBe('/'));
    expect(await screen.findByText('No organisations found.')).toBeInTheDocument();
    expect(takeReturnPath()).toBeNull(); // Not for the next user of this tab.
  });

  it('does not block when the state cannot be loaded, because the API decides', async () => {
    signInAs('User');
    server.mustSetUp = false;
    const adapter = apiClient.defaults.adapter as (config: object) => Promise<never>;
    apiClient.defaults.adapter = (config) => config.url === '/api/Auth/me' ? Promise.reject(apiError(500, {})) : adapter(config);
    open('/my-organisations');
    expect(await screen.findByRole('heading', { name: 'My Organisations' })).toBeInTheDocument();
  });
});

describe('the paths of the setup', () => {
  it.each(['/account/mfa', '/account/mfa/', '/auth/google', '/account/delete', '/account/deleted'])('%s is allowed', (path) => expect(isAllowedBeforeMfaSetup(path)).toBe(true));
  it.each(['/', '/account', '/account/mfa/x', '/account/google', '/admin/mfa'])('%s is not allowed', (path) => expect(isAllowedBeforeMfaSetup(path)).toBe(false));

  it.each([['/organisations?x=1', '/organisations?x=1'], ['//evil.test', null], ['/\\evil.test', null], ['https://evil.test', null]])('returns once, and only inside the application (%s)', (path, expected) => {
    saveReturnPath(path);
    expect(takeReturnPath()).toBe(expected);
    expect(takeReturnPath()).toBeNull();
  });
});
