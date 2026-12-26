export type MfaStatus = {
  enabledAt: string | null;
  isRequired: boolean;
  recoveryCodesLeft: number;
};

export type MfaSetup = {
  uri: string;
  manualKey: string;
  expiresAt: string;
};

export type MfaConfirmation = {
  password: string;
  code: string;
};
