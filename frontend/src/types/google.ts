/** The actions on an account without a password that need a new Google sign-in. The names come from the API. */
export type GoogleAction = 'MfaSetup' | 'MfaReplaceApp' | 'MfaNewRecoveryCodes' | 'MfaDisable' | 'AccountDelete';

export type GoogleResult = {
  step: 'Error' | 'SignedIn' | 'MfaRequired' | 'RestoreRequired' | 'ChooseUsername' | 'EnterPassword' | 'Connect' | 'Confirmed';
  message: string | null;
  returnPath: string;
  email: string | null;
  name: string | null;
  surname: string | null;
  suggestedUsername: string | null;
  action: GoogleAction | null;
};

export type GoogleRegistration = { name: string; surname: string; username: string };

/** What the page after the return from Google passes to the page that continues. */
export type GoogleLocationState = { confirmedAction?: GoogleAction; connectingEmail?: string } | null;
