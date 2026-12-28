import { useSyncExternalStore } from 'react';
import { getMfaSetupState, subscribeToMfaSetup } from '../lib/mfaSetup';

/** Follows whether the signed-in user must set up two-factor authentication before anything else. */
export function useMfaSetup() {
  const state = useSyncExternalStore(subscribeToMfaSetup, getMfaSetupState);
  return { isKnown: state !== 'unknown', isRequired: state === 'required' };
}
