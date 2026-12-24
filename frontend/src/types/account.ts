export type Account = {
  name: string;
  surname: string;
  username: string;
  email: string;
  role: string;
  createdAt: string;
};

export type UpdateAccountPayload = Pick<Account, 'name' | 'surname'>;
