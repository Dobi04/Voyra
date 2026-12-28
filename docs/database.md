# Database

Code: `AppDbContext`, `Persistence/Configurations`, `Migrations`, `docker/`.

## Tables

| Table | Purpose | Used by the API |
| --- | --- | --- |
| `User` | Verified accounts | Yes |
| `PendingUserRegistration` | Registrations waiting for email verification | Yes |
| `UserCode` | Hashed single-use codes sent by email, one per user and purpose | Yes |
| `UserMfa` | Encrypted keys of authenticator apps, and the attempt count | Yes |
| `MfaRecoveryCode` | Hashed single-use recovery codes | Yes |
| `UserPasswordAttempt` | Wrong passwords when connecting Google to an account | Yes |
| `UsedGoogleTicket` | Used single-use cookies of the Google sign-in, until they expire | Yes |
| `Organisation`, `OrganisationMember` | Organisations and membership | Yes |
| `OwnershipOffer` | Offers to take over the organisations of deleted accounts | Yes |
| `AuditLog` | History of changes and sign-ins | Yes |
| `Notification` | Messages to members | Only counts unread ones |
| `Event` | Excursions of an organisation | Not yet |

Deleting a user is blocked while they own an organisation or event. [Permanent deletion](account-deletion.md#what-is-deleted)
deletes or reassigns those first. Deleting an organisation also
deletes its members, events and notifications.

`User.PasswordHash` is empty for accounts created with Google. `CK_User_HasSignInMethod` refuses a user with neither a
password nor a Google ID.

`User.DeactivatedAt` and `User.DeletionDueAt` are set while a deleted account can still be restored. `CK_User_DeactivatedWithDueDate`
refuses one without the other.

## Enums

Enums are stored by **name**, so renaming a value needs a data migration. `AuditLog.Action` is the
exception: it is stored as a number, so its values must not be renumbered.

Defaults are set in the entities, not in the database. With a database default, EF Core treated the
first enum value as "not set" and saved the default instead, so `Public` could become `Private`.

## Migrations

The API does not apply migrations. With Docker Compose, the `migrate` container does it before the API starts, and
the API stays stopped if a migration fails. Otherwise, apply them as a deliberate step:

```sh
cd backend
dotnet ef database update --project src/ExcursionSaaS.Infrastructure --startup-project src/ExcursionSaaS.API
```

For production, review a script first, made with `dotnet ef migrations script --idempotent` and the same
`--project` and `--startup-project` options.

The migration files have English names, but the identifiers in their `[Migration("...")]` attributes
are still the original Serbian ones. This is intentional: databases record those identifiers in
`__EFMigrationsHistory`, so changing them would make EF Core run the migrations again.

Rolling back `AddTwoFactorAuthentication` deletes all authenticator keys and recovery codes, so every account would be
protected by its password only.

Rolling back `AddGoogleSignIn` stops with an error that names
`CK_Rollback_stopped_accounts_without_a_password_exist` when an account has no password. Nothing has changed at that point.
The previous version needs a password for everyone, and an empty or known one would open the account to others. First ask
those users to add one with "Forgot password?", or delete the accounts deliberately. Find them with:

```sql
SELECT `Id`, `Username`, `Email` FROM `User` WHERE `PasswordHash` IS NULL;
```

A successful rollback disconnects Google from all accounts.

Rolling back `AddAccountDeletion` stops in the same way, with `CK_Rollback_stopped_deleted_accounts_exist`, while a deleted account
waits. The previous version does not know about them, so they would work again and never be deleted. Wait until the job has
deleted them, or decide about each one. Find them with:

```sql
SELECT `Id`, `DeactivatedAt`, `DeletionDueAt` FROM `User` WHERE `DeactivatedAt` IS NOT NULL;
```

A successful rollback deletes the history of offers. That version also cannot show the new actions in the audit log by name.

## Local Docker setup

`docker compose up -d --build` starts these services in order. Each one waits for the previous one.

| Service | Purpose |
| --- | --- |
| `mysql-master` | Database |
| `migrate` | Applies pending migrations and exits. It contains an EF Core bundle, so it needs no .NET SDK |
| `api` | The API, reachable only through `frontend` |
| `frontend` | nginx with the built React app. It forwards `/api` and `/swagger` to the API, so cookies work as on one site |

- The API runs as `Development`, for Swagger and the test accounts. Do not use this setup in production.
- Settings come from the root `.env`. `backend/.dockerignore` keeps `appsettings.Development.json` out of the
  images, because it holds secrets.
- Logos stay in `backend/src/ExcursionSaaS.API/uploads`, the same folder as without Docker, because both ways of
  running share the database. On Linux, that folder must be writable for user 1654, which runs the API.
- The dotnet-ef version in `backend/Dockerfile` must match the EF Core packages.

On the first start with an empty volume, `docker/master/init.sh` creates the application user and the
replication user. The application user can reach only its own database, so a mistake in the API cannot
affect others. In `GRANT`, `_` is a wildcard, so the script escapes it in the database name.

Ports are published on `127.0.0.1` by default, because a development database should not be reachable from
the local network. The health check uses TCP: the temporary server that runs `init.sh` listens only on a
socket, so `healthy` means that the users exist.

## Replication

`docker-compose.yml` defines one source and two read-only replicas with binary-log replication.
The replicas are in the `replication` profile, so they do not start by default.
`docker/setup-replication.sh` connects them and **drops `excursion_db` on all three servers** first.
The replicas become read-only at the end of their first start (`init.sql`), not in `my.cnf`, because the
MySQL image must still create the root user.

The script asks for the database name before deleting anything; without an answer, it stops. `--yes` is for automation.

The API has a single connection string and sends every query to the source. The replicas do not
speed up reads or provide automatic failover, and they are not a backup: a deletion is replicated too.
