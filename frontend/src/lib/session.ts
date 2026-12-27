import type { SignedInUser } from '../api/auth';

/** Stores what the interface shows about the signed-in user. The session itself is in a cookie. */
export function storeSignedInUser(user: SignedInUser) {
  localStorage.setItem('username', user.username);
  localStorage.setItem('role', user.role);
  window.dispatchEvent(new Event('auth:changed'));
}
