# Audit log

Code: `AuditSaveChangesInterceptor`, `AuthService`, `MfaService`, `SecondFactorVerifier`, `GoogleSignInService`,
`GoogleLinker`, `GoogleAccountService`, `OrganisationService`, `AuditLogService`, `AuditLogController`.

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
  the names of the old and new role. The automatic entry for `OrganisationMember` has only the number of the role. A
  transfer of ownership has only the automatic entries.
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
- Entries contain personal data, such as names, email and IP addresses, and are never deleted
  automatically. Decide on a retention period before going live.

## Reading it

Both endpoints require the `Admin` role:

- `GET /api/AuditLog` filters by `entityName`, `userId`, `action`, `dateFrom` and `dateTo`. Both dates
  are inclusive, in UTC.
- `GET /api/AuditLog/entity/{entityName}/{entityId}` returns the history of one record.

Actions are numbers in responses: 0 Create, 1 Update, 2 Delete, 3 Login, 4 LoginFailed, 5 PasswordReset,
6 MfaEnabled, 7 MfaDisabled, 8 MfaAppReplaced, 9 MfaRecoveryCodesCreated, 10 MfaFailed,
11 GoogleConnected, 12 GoogleDisconnected, 13 OrganisationRoleChanged.
