export type MfaStatus = {
  enabledAt: string | null;
  isRequired: boolean;
  /** Without a password, changes need a new Google sign-in instead. */
  hasPassword: boolean;
  recoveryCodesLeft: number;
};

export type MfaSetup = {
  uri: string;
  manualKey: string;
  expiresAt: string;
};

/** An account without a password confirms with Google first, and the API reads that from a cookie. */
export type IdentityConfirmation = {
  password?: string;
  code: string;
};

export type AccountWithoutMfa = {
  id: number;
  username: string;
  name: string;
  surname: string;
  email: string;
  role: string;
};
