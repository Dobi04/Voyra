# Database

Code: `AppDbContext`, `Persistence/Configurations`, `Migrations`, `docker/`.

## Tables

| Table | Purpose | Used by the API |
| --- | --- | --- |
| `User` | Verified accounts | Yes |
| `PendingUserRegistration` | Registrations waiting for email verification | Yes |
| `UserCode` | Hashed single-use codes sent by email, one per user and purpose | Yes |
| `Organisation`, `OrganisationMember` | Organisations and membership | Yes |
| `AuditLog` | History of changes and sign-ins | Yes |
| `Notification` | Messages to members | Only counts unread ones |
| `Event` | Excursions of an organisation | Not yet |

Deleting a user is blocked while they own an organisation or event. Deleting an organisation also
deletes its members, events and notifications.

## Enums

Enums are stored by **name**, so renaming a value needs a data migration. `AuditLog.Action` is the
exception: it is stored as a number, so its values must not be renumbered.

Defaults are set in the entities, not in the database. With a database default, EF Core treated the
first enum value as "not set" and saved the default instead, so `Public` could become `Private`.

## Migrations

Migrations are not applied at startup. Apply them as a deliberate step:

```sh
cd backend
dotnet ef database update --project src/ExcursionSaaS.Infrastructure --startup-project src/ExcursionSaaS.API
```

For production, review a script first, made with `dotnet ef migrations script --idempotent` and the same
`--project` and `--startup-project` options.

The migration files have English names, but the identifiers in their `[Migration("...")]` attributes
are still the original Serbian ones. This is intentional: databases record those identifiers in
`__EFMigrationsHistory`, so changing them would make EF Core run the migrations again.

## Local Docker setup

On the first start with an empty volume, `docker/master/init.sh` creates the application user and the
replication user. The application user can reach only its own database, so a mistake in the API cannot
affect others. In `GRANT`, `_` is a wildcard, so the script escapes it in the database name.

Ports are published on `127.0.0.1` by default, because a development database should not be reachable from
the local network. The health check uses TCP: the temporary server that runs `init.sh` listens only on a
socket, so `healthy` means that the users exist.

## Replication

`docker-compose.yml` defines one source and two read-only replicas with binary-log replication.
`docker/setup-replication.sh` connects them and **drops `excursion_db` on all three servers** first.
The replicas become read-only at the end of their first start (`init.sql`), not in `my.cnf`, because the
MySQL image must still create the root user.

The script asks for the database name before deleting anything; without an answer, it stops. `--yes` is for automation.

The API has a single connection string and sends every query to the source. The replicas do not
speed up reads or provide automatic failover, and they are not a backup: a deletion is replicated too.
