export type OrganisationToTransfer = {
  organisationId: number;
  organisationName: string;
  /** Members other than the owner. */
  otherMembersCount: number;
  /** Who gets the first offer when Voyra decides. Null when there is no Manager. */
  firstCandidate: string | null;
};

/** What would happen if the account were deleted now. */
export type AccountDeletionPreview = {
  deletionDate: string;
  isLastAdministrator: boolean;
  hasPassword: boolean;
  hasMfa: boolean;
  organisations: OrganisationToTransfer[];
};

export type OrganisationChoice = {
  organisationId: number;
  /** Null means that Voyra decides. */
  successorId: number | null;
  /** The user was told that the organisation will be deleted, because nobody would get an offer. */
  acceptsDeletion: boolean;
};

export type AccountRestoreInfo = { username: string; deletionDate: string };
