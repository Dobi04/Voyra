import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { afterEach, beforeEach } from 'vitest';
import { setMfaSetupState } from '../lib/mfaSetup';

beforeEach(() => {
  localStorage.clear();
  sessionStorage.clear();
  setMfaSetupState('unknown');
});
afterEach(cleanup);
