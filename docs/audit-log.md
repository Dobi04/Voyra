# Audit log

Code: `AuditSaveChangesInterceptor`, `AuthService`, `MfaService`, `SecondFactorVerifier`, `GoogleSignInService`,
`GoogleLinker`, `GoogleAccountService`, `OrganisationService`, `OwnershipTransferProcess`, `AuditActor`, `AuditLogService`,
`AuditLogController`.

## What is recorded

- **Data changes:** creating, updating and deleting `User`, `Organisation`, `OrganisationMember` and
  `Event`. Add other entities to `AuditedEntityNames` in the interceptor.
- **Sign-ins:** `Login` and `LoginFailed`, written by `AuthService`.
- **Two-factor authentication:** `MfaEnabled`, `MfaDisabled`, `MfaAppReplaced` and `MfaRecoveryCodesCreated`, written by
  `MfaService`, and `MfaFailed`, written by `SecondFactorVerifier` with the action and reason. With MFA on, `Login` is
  written after the second step and says which kind of code was used. Codes and keys are never included.
- **Google:** `GoogleConnected` and `GoogleDisconnected`. A sign-in with Google is an ordinary `Login` or `LoginFailed` with
  `Method: Google`, and a refused one also has a `Reason`. An attempt that matches no account is not in the audit log.
  Tokens, codes and the Google ID are never included.
- **Roles in organisations:** `OrganisationRoleChanged`, saved in the history of the `Organisation`, with the member and
  the names of the old and new role. The automatic entry for `OrganisationMember` has only the number of the role.
- **Transfers of ownership:** `OwnershipTransferred`, when an offer is accepted, with the IDs of both owners.
- **[Deleted accounts](account-deletion.md):** `AccountDeletionRequested`, `AccountRestored` and `AccountDeleted` in the
  history of the `User`. `OrganisationSuspended`, `OrganisationReactivated` and `OwnershipOffered`, `...Accepted`, `...Declined`,
  `...Expired` and `...Cancelled` in the history of the `Organisation`. `CausedBy` in the new values is `User` or `System`.
  They contain only IDs and dates, and `OwnershipOffered` also the kind of the offer.
- **Password resets:** `PasswordReset`, written by `PasswordResetService`. The code and password are never included.

Each entry has the user, IP address, UTC time, and old and new values as JSON. Updates store only
the changed columns. The columns in `SecretColumns` in the interceptor, such as
`PasswordHash` and `GoogleSubject`, are replaced with `***`; add any new secret column there.

## Limitations

- Only `SaveChangesAsync` is audited. `SaveChanges`, `ExecuteUpdate`, `ExecuteDelete` and manual SQL
  are not.
- Rows deleted by a database cascade are not recorded unless EF Core had loaded them.
- The entry is saved just after the change, in a separate transaction. If that second save fails,
  the change remains without an entry.

## Personal data

- Entries older than 12 months are deleted automatically by the [background job](account-deletion.md#the-background-job).
- When an account is deleted permanently, the name, surname, username, email and IP address disappear from every entry, also
  from the old and new values. The columns become empty, and values inside the JSON become `[removed]`. The action, the time and the IDs
  stay. An empty username with a user ID therefore means a deleted account.
- Entries about organisations keep the name, description and location of the organisation until they are 12 months old, also after
  it was deleted with its owner. Personal data that an owner wrote there stays until then.
- `PersonalColumns` in the interceptor are masked when a `User` is deleted. Otherwise the deletion itself would write
  all of its data into a new entry.
- When you write a new kind of entry, use only IDs and dates in the values. If it needs a name, extend
  `RemoveFromAuditLogAsync` in `OwnershipRepository`.

## Reading it

Both endpoints require the `Admin` role:

- `GET /api/AuditLog` filters by `entityName`, `userId`, `action`, `dateFrom` and `dateTo`. Both dates
  are inclusive, in UTC.
- `GET /api/AuditLog/entity/{entityName}/{entityId}` returns the history of one record.

Actions are numbers in responses: 0 Create, 1 Update, 2 Delete, 3 Login, 4 LoginFailed, 5 PasswordReset,
6 MfaEnabled, 7 MfaDisabled, 8 MfaAppReplaced, 9 MfaRecoveryCodesCreated, 10 MfaFailed,
11 GoogleConnected, 12 GoogleDisconnected, 13 OrganisationRoleChanged,
14 AccountDeletionRequested, 15 AccountRestored, 16 AccountDeleted, 17 OwnershipOffered, 18 OwnershipOfferAccepted,
19 OwnershipOfferDeclined, 20 OwnershipOfferExpired, 21 OwnershipOfferCancelled, 22 OwnershipTransferred,
23 OrganisationSuspended, 24 OrganisationReactivated.
