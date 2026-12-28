export type OrganisationSummary = {
  id: number;
  organisationName: string;
  organisationLogo: string | null;
  organisationDescription: string | null;
  visibility: string;
  type: string;
  membersCount: number;
  averageRating: number;
  ratingsCount: number;
  distanceKm: number | null;
  /** The current user's own role there needs two-factor authentication, which is off. */
  isWaitingForMfa: boolean;
};

/** A person's place in one organisation, separate from the account role. */
export type OrganisationRole = 'Owner' | 'Manager' | 'Organiser' | 'Guide' | 'Driver' | 'Participant';

export type OrganisationMember = {
  memberId: number;
  username: string;
  role: OrganisationRole;
  joinedAt: string;
  /** Sent only to the owner and to that member, and only when it is true. */
  isWaitingForMfa?: true;
};

/** A role that the owner can give, with the texts for the dialog. */
export type AssignableRole = {
  role: string;
  description: string;
  requiresMfa: boolean;
};

export type OrganisationDetails = {
  id: number;
  organisationName: string;
  organisationLogo: string | null;
  organisationDescription: string | null;
  /** Null while the organisation is suspended, like the name. */
  ownerId: number | null;
  isMember: boolean;
  myRole: OrganisationRole | null;
  /** The current user's own role has no additional rights until they turn on two-factor authentication. */
  isWaitingForMfa: boolean;
  ownerUsername: string | null;
  /** The owner has deleted the account and nobody has taken over yet, so everything is read-only. */
  isSuspended: boolean;
  suspendedUntil: string | null;
  visibility: 'Public' | 'Private';
  status: string;
  type: string;
  subscriptionType: 'Free' | 'Paid';
  monthlyPrice: number | null;
  yearlyPrice: number | null;
  membersCount: number;
  averageRating: number;
  ratingsCount: number;
  latitude: number | null;
  longitude: number | null;
  createdAt: string;
  /** The open offer to a member to become the owner. Only the owner gets it. */
  pendingTransfer: PendingTransfer | null;
};

export type PendingTransfer = {
  offerId: number;
  candidateUsername: string;
  expiresAt: string;
};

export type JoinedOrganisation = {
  organisationId: number;
  organisationName: string;
  organisationLogo: string | null;
  organisationDescription: string | null;
  type: string;
  status: string;
  subscriptionType: 'Free' | 'Paid';
  paymentStatus: string;
  myRole: string;
  isWaitingForMfa: boolean;
  joinedAt: string;
  suspendedUntil: string | null;
  memberCount: number;
  unreadNotificationsCount: number;
};

/** An organisation that the current user can take over. */
export type OwnershipOffer = {
  id: number;
  /** OwnerLeft: the owner has deleted the account. Transfer: the owner wants to give it to this user. */
  kind: 'OwnerLeft' | 'Transfer';
  organisationId: number;
  organisationName: string;
  organisationLogo: string | null;
  expiresAt: string;
};

export type OrganisationPayload = {
  organisationName: string;
  organisationLogo: string;
  organisationDescription: string;
  visibility: 'Public' | 'Private';
  type: string;
  subscriptionType: 'Free' | 'Paid';
  monthlyPrice?: number | null;
  yearlyPrice?: number | null;
  latitude?: number | null;
  longitude?: number | null;
};