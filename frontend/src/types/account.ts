export type Account = {
  name: string;
  surname: string;
  username: string;
  email: string;
  role: string;
  createdAt: string;
  hasPassword: boolean;
  googleConnectedAt: string | null;
};

export type UpdateAccountPayload = Pick<Account, 'name' | 'surname'>;
