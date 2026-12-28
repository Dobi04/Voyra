import axios from 'axios';
import { getCurrentUser, type SignedInUser } from '../api/auth';
import { resetMfaSetup, setMfaSetupState } from './mfaSetup';

function clear() {
  localStorage.removeItem('username');
  localStorage.removeItem('role');
  resetMfaSetup();
}

/**
 * Asks the API who is signed in, and whether they must set up two-factor authentication first. The interface changes
 * only after the answer, so a blocked user never sees another page. Returns false when nobody is signed in.
 */
export async function refreshSession(): Promise<boolean> {
  try {
    const user = await getCurrentUser();
    if (user) {
      localStorage.setItem('username', user.username);
      localStorage.setItem('role', user.role);
      setMfaSetupState(user.mfaSetupRequired ? 'required' : 'notRequired');
    } else {
      clear();
    }
  } catch (error: unknown) {
    // Without an answer, the pages load and the API refuses what it must.
    if (axios.isAxiosError(error) && error.response?.status === 401) clear();
    else setMfaSetupState('notRequired');
  }
  window.dispatchEvent(new Event('auth:changed'));
  return Boolean(localStorage.getItem('username'));
}

/** Stores what the interface shows about the signed-in user. The session itself is in a cookie. */
export async function storeSignedInUser(user: SignedInUser) {
  localStorage.setItem('username', user.username);
  localStorage.setItem('role', user.role);
  await refreshSession();
}

/** For when the API has ended the session. */
export function clearSignedInUser() {
  clear();
  window.dispatchEvent(new Event('auth:changed'));
}

// Another tab has signed in or out. Registered before any component, so none of them shows the new user as not blocked
// while the API has not answered yet.
window.addEventListener('storage', (event) => {
  if (event.key !== 'username') return;
  if (event.newValue) setMfaSetupState('unknown');
  void refreshSession();
});
