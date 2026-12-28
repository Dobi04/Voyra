import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import * as navigation from '../lib/navigation';
import { apiError } from '../test/utils';
import AuthModal from './auth/AuthModal';
import CreateOrganisationModal from './organisations/CreateOrganisationModal';

describe('AuthModal', () => {
  const renderModal = (mode: 'signin' | 'login') => {
    const onAuthSuccess = vi.fn();
    render(<AuthModal isOpen mode={mode} isDark={false} onClose={vi.fn()} onModeChange={vi.fn()} onAuthSuccess={onAuthSuccess} />);
    return onAuthSuccess;
  };
  const submit = (name: string) => userEvent.click(screen.getAllByRole('button', { name }).at(-1)!);

  it('logs in and stores only display data', async () => {
    vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { username: 'ana', role: 'Admin', token: 'secret' } });
    const onAuthSuccess = renderModal('login');

    await userEvent.type(screen.getByLabelText('Username'), 'ana');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await submit('Log in');

    await waitFor(() => expect(onAuthSuccess).toHaveBeenCalled());
    expect({ ...localStorage }).toEqual({ username: 'ana', role: 'Admin' });
  });

  const restoreInfo = { data: { username: 'ana', deletionDate: '2027-01-26T12:00:00Z' } };

  it('restores a deleted account only after the user confirms it', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValueOnce({ data: { restoreRequired: true, username: '', role: '' } });
    vi.spyOn(apiClient, 'get').mockImplementation(async (url) => (url === '/api/Auth/restore' ? restoreInfo : { data: { isEnabled: false } }));
    const onAuthSuccess = renderModal('login');
    await userEvent.type(screen.getByLabelText('Username'), 'ana');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await submit('Log in');

    expect(await screen.findByText('Jan 26, 2027')).toBeInTheDocument();
    expect(onAuthSuccess).not.toHaveBeenCalled();
    expect({ ...localStorage }).toEqual({});
    expect(post).toHaveBeenCalledTimes(1);

    post.mockResolvedValueOnce({ data: { username: 'ana', role: 'User' } });
    await submit('Restore account');
    await waitFor(() => expect(onAuthSuccess).toHaveBeenCalled());
    expect(post).toHaveBeenLastCalledWith('/api/Auth/restore');
    expect({ ...localStorage }).toEqual({ username: 'ana', role: 'User' });
  });

  it('returns to the form when the user keeps the account deleted or waits too long', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { restoreRequired: true } });
    vi.spyOn(apiClient, 'get').mockImplementation(async (url) => (url === '/api/Auth/restore' ? restoreInfo : { data: { isEnabled: false } }));
    renderModal('login');
    const logIn = async () => {
      await userEvent.clear(screen.getByLabelText('Username'));
      await userEvent.type(screen.getByLabelText('Username'), 'ana');
      await userEvent.type(screen.getByLabelText('Password'), 'password1');
      await submit('Log in');
      await screen.findByText('Jan 26, 2027');
    };
    await logIn();
    await submit('Keep it deleted');
    expect(screen.getByLabelText('Password')).toHaveValue('');

    await logIn();
    post.mockRejectedValueOnce(apiError(401, { message: 'This confirmation has expired.' }));
    await submit('Restore account');
    expect(await screen.findByText('This confirmation has expired.')).toBeInTheDocument();
    expect(screen.getByLabelText('Password')).toBeInTheDocument();
  });

  it('offers to restore a deleted account after the second step', async () => {
    const { post, onAuthSuccess } = await openSecondStep();
    vi.spyOn(apiClient, 'get').mockResolvedValue(restoreInfo);
    post.mockResolvedValueOnce({ data: { restoreRequired: true, username: '', role: '' } });
    await userEvent.type(screen.getByLabelText('Authenticator code'), '123456');
    await submit('Continue');
    expect(await screen.findByRole('button', { name: 'Restore account' })).toBeInTheDocument();
    expect(onAuthSuccess).not.toHaveBeenCalled();
  });

  const openSecondStep = async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValueOnce({ data: { mfaRequired: true, username: '', role: '' } });
    const onAuthSuccess = renderModal('login');
    await userEvent.type(screen.getByLabelText('Username'), 'ana');
    await userEvent.type(screen.getByLabelText('Password'), 'password1');
    await submit('Log in');
    await screen.findByLabelText('Authenticator code');
    return { post, onAuthSuccess };
  };

  it('asks for a second step and signs in only after it', async () => {
    const { post, onAuthSuccess } = await openSecondStep();
    expect(onAuthSuccess).not.toHaveBeenCalled();
    expect({ ...localStorage }).toEqual({});

    post.mockRejectedValueOnce(apiError(400, { message: 'Wrong code' }));
    await userEvent.type(screen.getByLabelText('Authenticator code'), '12a3456');
    await submit('Continue');
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong code');
    expect(onAuthSuccess).not.toHaveBeenCalled();

    post.mockResolvedValueOnce({ data: { username: 'ana', role: 'User' } });
    await userEvent.click(screen.getByRole('button', { name: 'Use a recovery code' }));
    await userEvent.type(screen.getByLabelText('Recovery code'), 'abcd-2345');
    await submit('Continue');

    await waitFor(() => expect(onAuthSuccess).toHaveBeenCalled());
    expect(post).toHaveBeenLastCalledWith('/api/Auth/login/mfa', { code: 'ABCD-2345' });
    expect({ ...localStorage }).toEqual({ username: 'ana', role: 'User' });
  });

  it('returns to the password when the second step comes too late', async () => {
    const { post } = await openSecondStep();
    post.mockRejectedValueOnce(apiError(401, { message: 'This login has expired.' }));
    await userEvent.type(screen.getByLabelText('Authenticator code'), '123456');
    await submit('Continue');

    expect(await screen.findByText('This login has expired.')).toBeInTheDocument();
    expect(screen.getByLabelText('Password')).toHaveValue('');
  });

  it('shows the API error after a failed login', async () => {
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(401, { message: 'Wrong username or password' }));
    const onAuthSuccess = renderModal('login');

    await userEvent.type(screen.getByLabelText('Username'), 'ana');
    await userEvent.type(screen.getByLabelText('Password'), 'bad');
    await submit('Log in');

    expect(await screen.findByText('Wrong username or password')).toBeInTheDocument();
    expect(onAuthSuccess).not.toHaveBeenCalled();
  });

  it('shows that a username is already in use', async () => {
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(400, { message: 'This username is already in use.' }));
    renderModal('signin');
    for (const [label, value] of [['Name', 'Ana'], ['Surname', 'Anic'], ['Username', 'ana-anic'], ['Email', 'ana@example.test'], ['Password', 'password1']])
      await userEvent.type(screen.getByLabelText(label), value);
    await submit('Create account');

    expect(await screen.findByText('This username is already in use.')).toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toHaveValue('ana-anic');
  });

  it('registers, then verifies the emailed code', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { username: 'ana-anic', role: 'User' } });
    const onAuthSuccess = renderModal('signin');

    for (const [label, value] of [['Name', 'Ana'], ['Surname', 'Anic'], ['Username', 'ana-anic'], ['Email', 'ana@example.test'], ['Password', 'password1']])
      await userEvent.type(screen.getByLabelText(label), value);
    await submit('Create account');
    await userEvent.type(await screen.findByLabelText('Enter your code:'), '12a3456');
    expect(onAuthSuccess).not.toHaveBeenCalled();
    await submit('Verify');

    expect(await screen.findByText('Success!')).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Auth/verify-email', { email: 'ana@example.test', code: '123456' });
  });

  it('pastes only a 6-digit code from the clipboard', async () => {
    vi.spyOn(apiClient, 'post').mockResolvedValue({ data: {} });
    const user = userEvent.setup();
    renderModal('signin');
    for (const [label, value] of [['Name', 'Ana'], ['Surname', 'Anic'], ['Username', 'ana-anic'], ['Email', 'ana@example.test'], ['Password', 'password1']])
      await user.type(screen.getByLabelText(label), value);
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    const input = await screen.findByLabelText('Enter your code:');
    const paste = () => user.click(screen.getByRole('button', { name: 'Paste code' }));

    await navigator.clipboard.writeText('not a code 12');
    await paste();
    expect(await screen.findByText('Copy the 6-digit code from the email first.')).toBeInTheDocument();
    expect(input).toHaveValue('');

    await navigator.clipboard.writeText(' 012 345\n');
    await paste();
    await waitFor(() => expect(input).toHaveValue('012345'));
    expect(screen.queryByText('Copy the 6-digit code from the email first.')).not.toBeInTheDocument();

    vi.spyOn(navigator.clipboard, 'readText').mockRejectedValue(new Error('denied'));
    await paste();
    expect(await screen.findByText('The browser did not allow pasting. Type the code instead.')).toBeInTheDocument();
  });
});

describe('Continue with Google', () => {
  const open = (mode: 'signin' | 'login', isEnabled: boolean) => {
    const get = vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { isEnabled } });
    render(<AuthModal isOpen mode={mode} isDark={false} onClose={vi.fn()} onModeChange={vi.fn()} />);
    return get;
  };

  it.each(['signin', 'login'] as const)('opens Google from the %s form and returns to this page', async (mode) => {
    const openPage = vi.spyOn(navigation, 'openExternalPage').mockImplementation(() => undefined);
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { url: 'https://accounts.google.com/x' } });
    window.history.replaceState(null, '', '/organisations/5?tab=1');
    open(mode, true);

    await userEvent.click(await screen.findByRole('button', { name: 'Continue with Google' }));

    expect(post).toHaveBeenCalledWith('/api/Auth/google/start', { returnPath: '/organisations/5?tab=1' });
    expect(openPage).toHaveBeenCalledWith('https://accounts.google.com/x');
    window.history.replaceState(null, '', '/');
  });

  it('is hidden when Google is not configured', async () => {
    const get = open('login', false);
    await waitFor(() => expect(get).toHaveBeenCalled());
    expect(screen.queryByRole('button', { name: 'Continue with Google' })).not.toBeInTheDocument();
  });

  it('shows why Google could not be opened', async () => {
    vi.spyOn(apiClient, 'post').mockRejectedValue(apiError(400, { message: 'Not available.' }));
    open('login', true);
    await userEvent.click(await screen.findByRole('button', { name: 'Continue with Google' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Not available.');
    expect(screen.getByRole('button', { name: 'Continue with Google' })).toBeEnabled();
  });
});

describe('password reset', () => {
  const requested = 'If an account with this email exists, we have sent a code to it.';
  const click = (name: string) => userEvent.click(screen.getByRole('button', { name }));

  const requestCode = async () => {
    render(<AuthModal isOpen mode="login" isDark={false} onClose={vi.fn()} onModeChange={vi.fn()} />);
    await click('Forgot password?');
    await userEvent.type(screen.getByLabelText('Email'), 'ana@example.test');
    await click('Send code');
    await screen.findByText(requested);
  };
  const fill = async (repeated: string) => {
    await userEvent.type(screen.getByLabelText('Code'), 'abcd2345');
    await userEvent.type(screen.getByLabelText('New password'), 'new-password');
    await userEvent.type(screen.getByLabelText('Repeat the new password'), repeated);
    await click('Change password');
  };

  it('sends a code, changes the password and returns to the login form', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { message: requested } });
    await requestCode();
    expect(post).toHaveBeenLastCalledWith('/api/Auth/forgot-password', { email: 'ana@example.test' });

    post.mockResolvedValue({ data: { message: 'Your password has been changed.' } });
    await fill('new-password');

    expect(await screen.findByText('Your password has been changed.')).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Auth/reset-password', { email: 'ana@example.test', code: 'ABCD2345', newPassword: 'new-password' });
    expect(screen.getByLabelText('Username')).toBeInTheDocument();
    expect({ ...localStorage }).toEqual({});
  });

  it('does not send passwords that do not match', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { message: requested } });
    await requestCode();
    await fill('something-else');

    expect(await screen.findByText('The passwords do not match.')).toBeInTheDocument();
    expect(post).toHaveBeenCalledTimes(1);
  });

  it('keeps the form open after a wrong code', async () => {
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: { message: requested } });
    await requestCode();
    post.mockRejectedValue(apiError(400, { message: 'The code is wrong or has expired.' }));
    await fill('new-password');

    expect(await screen.findByRole('alert')).toHaveTextContent('The code is wrong or has expired.');
    expect(screen.getByLabelText('Code')).toHaveValue('ABCD2345');
  });
});

describe('CreateOrganisationModal', () => {
  const mfa = (enabledAt: string | null) => vi.spyOn(apiClient, 'get').mockResolvedValue({ data: { enabledAt } });

  it('offers the setup of two-factor authentication instead of the form when it is off', async () => {
    mfa(null);
    render(<MemoryRouter><CreateOrganisationModal isDark={false} onClose={vi.fn()} onCreated={vi.fn()} /></MemoryRouter>);
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument(); // Not even before the answer.
    expect(await screen.findByRole('link', { name: 'Set up two-factor authentication' })).toHaveAttribute('href', '/account/mfa');
    expect(screen.queryByLabelText('Name')).not.toBeInTheDocument();
  });

  it('shows the form when the state of two-factor authentication is not available', async () => {
    vi.spyOn(apiClient, 'get').mockRejectedValue(apiError(500, {}));
    render(<CreateOrganisationModal isDark={false} onClose={vi.fn()} onCreated={vi.fn()} />);
    expect(await screen.findByLabelText('Name')).toBeInTheDocument();
  });

  it('creates a free organisation without prices', async () => {
    mfa('2026-12-26T10:00:00Z');
    const post = vi.spyOn(apiClient, 'post').mockResolvedValue({ data: {} });
    const onCreated = vi.fn();
    render(<CreateOrganisationModal isDark={false} onClose={vi.fn()} onCreated={onCreated} />);

    await userEvent.type(await screen.findByLabelText('Name'), '  Tours ');
    await userEvent.type(screen.getByLabelText('Description'), 'About');
    await userEvent.click(screen.getByRole('button', { name: /^Create/ }));

    await waitFor(() => expect(onCreated).toHaveBeenCalled());
    const payload = post.mock.calls[0][1];
    expect(payload).toMatchObject({ organisationName: 'Tours', type: 'NoneAdded', subscriptionType: 'Free' });
    expect(payload).not.toHaveProperty('monthlyPrice');
  });

  it('requires a price for a paid organisation', async () => {
    mfa('2026-12-26T10:00:00Z');
    const post = vi.spyOn(apiClient, 'post');
    render(<CreateOrganisationModal isDark={false} onClose={vi.fn()} onCreated={vi.fn()} />);

    await userEvent.type(await screen.findByLabelText('Name'), 'Tours');
    await userEvent.type(screen.getByLabelText('Description'), 'About');
    const plan = screen.getAllByRole('combobox').find((select) => select.querySelector('option[value="Paid"]'))!;
    await userEvent.selectOptions(plan, 'Paid');
    await userEvent.click(screen.getByRole('button', { name: /^Create/ }));

    expect(await screen.findByText('Enter a monthly or yearly price greater than zero.')).toBeInTheDocument();
    expect(post).not.toHaveBeenCalled();
  });
});
