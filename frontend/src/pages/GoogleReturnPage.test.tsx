import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Outlet, Route, Routes, useLocation } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError } from '../test/utils';
import GoogleReturnPage from './GoogleReturnPage';

const Destination = () => {
  const { pathname, state } = useLocation();
  return <p>{`Opened ${pathname} ${JSON.stringify(state)}`}</p>;
};

const open = (result: object, me: object = { username: 'ana', role: 'User' }) => {
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({
    data: url === '/api/Auth/me' ? me : { message: null, returnPath: '/organisations', email: 'ana@example.test', name: null, surname: null, suggestedUsername: null, action: null, ...result },
  }));
  render(
    <MemoryRouter initialEntries={['/auth/google']}>
      <Routes>
        <Route element={<Outlet context={{ theme: 'light' }} />}>
          <Route path="/auth/google" element={<GoogleReturnPage />} />
          <Route path="*" element={<Destination />} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
  return vi.spyOn(apiClient, 'post');
};

const click = (name: string) => userEvent.click(screen.getByRole('button', { name }));

describe('GoogleReturnPage', () => {
  it('signs in and opens the page where the user started', async () => {
    const changed = vi.fn();
    window.addEventListener('auth:changed', changed);
    open({ step: 'SignedIn' });
    expect(await screen.findByText(/Opened \/organisations/)).toBeInTheDocument();
    expect({ ...localStorage }).toEqual({ username: 'ana', role: 'User' });
    expect(changed).toHaveBeenCalled();
    window.removeEventListener('auth:changed', changed);
  });

  it.each(['RestoreRequired', 'EnterPassword', 'MfaRequired'])('offers to restore a deleted account (%s)', async (step) => {
    const post = open({ step, username: 'ana', deletionDate: '2027-01-26T12:00:00Z' });
    if (step === 'EnterPassword') {
      await userEvent.type(await screen.findByLabelText('Voyra password'), 'password1');
      post.mockResolvedValueOnce({ data: { restoreRequired: true } });
      await click('Connect and sign in');
    } else if (step === 'MfaRequired') {
      await userEvent.type(await screen.findByLabelText('Authenticator code'), '123456');
      post.mockResolvedValueOnce({ data: { restoreRequired: true } });
      await click('Continue');
    }
    const restore = await screen.findByRole('button', { name: 'Restore account' });
    expect({ ...localStorage }).toEqual({});

    post.mockResolvedValueOnce({ data: { username: 'ana', role: 'User' } });
    await userEvent.click(restore);
    expect(await screen.findByText(/Opened \/organisations/)).toBeInTheDocument();
    expect({ ...localStorage }).toEqual({ username: 'ana', role: 'User' });
  });

  it('does not show a session that the API does not confirm', async () => {
    open({ step: 'SignedIn' }, { username: null, role: null });
    expect(await screen.findByRole('alert')).toHaveTextContent('could not be finished');
    expect({ ...localStorage }).toEqual({});
  });

  it('lets a new user choose a username, and another one when it is in use', async () => {
    const post = open({ step: 'ChooseUsername', name: 'Ana', surname: null, suggestedUsername: 'ana' }, { username: 'ana2', role: 'User' });
    expect(await screen.findByLabelText(/^Username/)).toHaveValue('ana');
    expect(screen.getByText('ana@example.test')).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Surname'), 'Anic');

    post.mockRejectedValueOnce(apiError(400, { message: 'This username is already in use.' }));
    await click('Create account');
    expect(await screen.findByRole('alert')).toHaveTextContent('This username is already in use.');
    expect({ ...localStorage }).toEqual({});

    await userEvent.type(screen.getByLabelText(/^Username/), '2');
    post.mockResolvedValueOnce({ data: { username: 'ana2', role: 'User' } });
    await click('Create account');
    expect(await screen.findByText(/Opened \/organisations/)).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Auth/google/register', { name: 'Ana', surname: 'Anic', username: 'ana2' });
    expect(localStorage.getItem('username')).toBe('ana2');
  });

  it('connects an existing account after its password and the second step', async () => {
    const post = open({ step: 'EnterPassword' });
    await userEvent.type(await screen.findByLabelText('Voyra password'), 'wrong');
    post.mockRejectedValueOnce(apiError(400, { message: 'The password is wrong.' }));
    await click('Connect and sign in');
    expect(await screen.findByRole('alert')).toHaveTextContent('The password is wrong.');

    await userEvent.type(screen.getByLabelText('Voyra password'), 'password1');
    post.mockResolvedValueOnce({ data: { mfaRequired: true, username: '', role: '' } });
    await click('Connect and sign in');
    await userEvent.type(await screen.findByLabelText('Authenticator code'), '123456');
    expect({ ...localStorage }).toEqual({});

    post.mockResolvedValueOnce({ data: { username: 'ana', role: 'User' } });
    await click('Continue');
    expect(await screen.findByText(/Opened \/organisations/)).toBeInTheDocument();
    expect(post).toHaveBeenLastCalledWith('/api/Auth/login/mfa', { code: '123456' });
  });

  it('asks for the second step before signing in', async () => {
    const post = open({ step: 'MfaRequired' });
    await userEvent.type(await screen.findByLabelText('Authenticator code'), '123456');
    expect({ ...localStorage }).toEqual({});
    post.mockRejectedValueOnce(apiError(401, { message: 'This login has expired.' }));
    await click('Continue');
    expect(await screen.findByRole('alert')).toHaveTextContent('This login has expired.');
    expect({ ...localStorage }).toEqual({});
  });

  it.each([
    [{ step: 'Connect', returnPath: '/account/google' }, 'Opened /account/google {"connectingEmail":"ana@example.test"}'],
    [{ step: 'Confirmed', returnPath: '/account/mfa', action: 'MfaDisable' }, 'Opened /account/mfa {"confirmedAction":"MfaDisable"}'],
  ])('continues on the page that started it (%o)', async (result, expected) => {
    open(result);
    expect(await screen.findByText(expected)).toBeInTheDocument();
    expect({ ...localStorage }).toEqual({});
  });

  it('shows the reason and a way back after an error', async () => {
    open({ step: 'Error', message: 'You cancelled the Google sign-in. Nothing has changed.' });
    expect(await screen.findByRole('alert')).toHaveTextContent('You cancelled the Google sign-in.');
    await userEvent.click(screen.getByRole('link', { name: 'Back' }));
    expect(screen.getByText(/Opened \/organisations/)).toBeInTheDocument();
  });
});
