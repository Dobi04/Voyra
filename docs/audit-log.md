# Audit log

Code: `AuditSaveChangesInterceptor`, `AuthService`, `AuditLogService`, `AuditLogController`.

## What is recorded

- **Data changes:** creating, updating and deleting `User`, `Organisation`, `OrganisationMember` and
  `Event`. Add other entities to `AuditedEntityNames` in the interceptor.
- **Sign-ins:** `Login` and `LoginFailed`, written by `AuthService`.
- **Password resets:** `PasswordReset`, written by `PasswordResetService`. The code and password are never included.

Each entry has the user, IP address, UTC time, and old and new values as JSON. Updates store only
the changed columns. `PasswordHash` is replaced with `***`; mask any new secret column too.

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

Actions are numbers in responses: 0 Create, 1 Update, 2 Delete, 3 Login, 4 LoginFailed, 5 PasswordReset.
