import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import App from './App';
import { apiClient } from './api/client';
import { signInAs } from './test/utils';

afterEach(() => window.history.replaceState(null, '', '/'));

function open(path: string, me: { username: string | null; role: string | null }) {
  vi.stubGlobal('matchMedia', () => ({ matches: false }));
  vi.spyOn(apiClient, 'get').mockImplementation(async (url) => ({ data: url === '/api/Auth/me' ? me : [] }));
  window.history.replaceState(null, '', path);
  render(<App />);
}

it('signs out once when the browser still stores the removed Owner role', async () => {
  signInAs('Owner');
  const navigations = vi.spyOn(window.history, 'replaceState');
  open('/my-organisations', { username: null, role: null });

  expect((await screen.findAllByRole('button', { name: 'Log in' })).length).toBeGreaterThan(0);
  await waitFor(() => expect({ ...localStorage }).not.toHaveProperty('role'));
  expect(localStorage.getItem('username')).toBeNull();
  expect(window.location.pathname).toBe('/');
  expect(navigations.mock.calls.length).toBeLessThan(5);
});

it('opens My Organisations for a regular user', async () => {
  signInAs('User');
  open('/my-organisations', { username: 'ana', role: 'User' });

  expect(await screen.findByRole('button', { name: 'Create your first organisation' })).toBeInTheDocument();
  expect(screen.getAllByRole('link', { name: 'My Organisations' }).length).toBeGreaterThan(0);
});
