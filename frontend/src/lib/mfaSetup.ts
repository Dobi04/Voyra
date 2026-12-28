/** Whether the API refuses everything except the setup of two-factor authentication. Unknown until it has answered. */
export type MfaSetupState = 'unknown' | 'required' | 'notRequired';

export const MFA_SETUP_PATH = '/account/mfa';

// Everything that the setup, a Google confirmation or deleting the account needs.
const allowedPaths = [MFA_SETUP_PATH, '/auth/google', '/account/delete', '/account/deleted'];
const returnPathKey = 'mfaSetupReturnPath';

// Only in memory: the API decides, and an old value in the storage could block or open the wrong pages.
let state: MfaSetupState = 'unknown';
const listeners = new Set<() => void>();

export const getMfaSetupState = () => state;

export function setMfaSetupState(next: MfaSetupState) {
  if (next === state) return;
  state = next;
  listeners.forEach((listener) => listener());
}

export function subscribeToMfaSetup(listener: () => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

export const isAllowedBeforeMfaSetup = (pathname: string) => allowedPaths.includes(pathname.replace(/\/+$/, ''));

/** The page to open after the setup. It is in this tab's storage, because a Google confirmation leaves the application. */
export const saveReturnPath = (path: string) => sessionStorage.setItem(returnPathKey, path);

/** For when nobody is signed in: neither the block nor the address belongs to the next user. */
export function resetMfaSetup() {
  sessionStorage.removeItem(returnPathKey);
  setMfaSetupState('notRequired');
}

export function takeReturnPath(): string | null {
  const path = sessionStorage.getItem(returnPathKey);
  sessionStorage.removeItem(returnPathKey);
  // Two slashes at the start would be another site.
  return path && /^\/(?![/\\])/.test(path) ? path : null;
}
