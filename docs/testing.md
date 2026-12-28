# Testing

## Test accounts

In development, the API can create accounts for every role at startup. With Docker, set `Seed__Enabled` and
`Seed__Password` in `.env`. Without Docker, add this to
`backend/src/ExcursionSaaS.API/appsettings.Development.json`, with a password of your choice:

```json
"Seed": {
  "Enabled": true,
  "Password": "at-least-8-characters",
  "MfaKey": ""
}
```

`Seed:MfaKey` (`Seed__MfaKey` in `.env`) is optional. It turns two-factor authentication on for `seed-admin`, `seed-owner`
and `seed-manager`. **Without it, `seed-admin` and `seed-owner` can only open the setup page**, and the API log says so. Create a
key in Git Bash, Linux or macOS with `openssl rand 20 | base32`, or in PowerShell with:

```powershell
-join (1..32 | ForEach-Object { 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'[(Get-Random -Maximum 32)] })
```

Put it in the settings, and enter the same key in your authenticator app by hand, as a time-based key. The API refuses
to start with an invalid key.

Apply migrations, start the API and sign in with that password:

| Username | Account role | Organisation role |
| --- | --- | --- |
| `seed-admin` | Admin | None. MFA when `Seed:MfaKey` is set |
| `seed-admin-no-mfa` | Admin | None. Must set up MFA |
| `seed-owner` | User | Owner of the first three seed organisations. MFA when `Seed:MfaKey` is set |
| `seed-owner-no-mfa` | User | Owner of Seed Blocked Tours. Must set up MFA |
| `seed-user` | User | Participant in Seed Free Tours |
| `seed-driver` | User | Driver in Seed Free Tours |
| `seed-manager` | User | Manager in Seed Free Tours, with MFA when `Seed:MfaKey` is set |
| `seed-manager-no-mfa` | User | Manager in Seed Free Tours, waiting for MFA |
| `seed-organiser` | User | Organiser in Seed Free Tours |
| `seed-guide` | User | Guide in Seed Free Tours |

The organisations cover the main cases: **Seed Free Tours** (public, free), **Seed Paid Tours**
(public, paid), **Seed Private Club** (private) and **Seed Blocked Tours** (public, free, with an owner without MFA).

- To try creating organisations, use `seed-user`, which owns none and may create 2. It must turn MFA on first. `seed-owner` is already above the
  limit, so it is always refused, and `seed-admin` has no limit.
- Seeding runs only when the environment is `Development`, whatever the settings say.
- The key can also be added later: the next start turns MFA on for those of the three accounts that have not finished their own
  setup. After that, changing the key does nothing. They have no recovery codes until you create them.
- The three accounts share one key, but a code works once for each account, not once for all of them.
- It adds missing records and never resets existing ones. A member you removed does not come back. After changing `Seed:Password`, delete the seed
  organisations and accounts to create them again.
- Never point a development configuration at a production database. The API also deletes due accounts and audit entries older
  than 12 months, in every environment.

The other accounts start without two-factor authentication. Turning it on needs a code from an email, but their addresses do
not exist. To try it locally, run a mail catcher such as [Mailpit](https://mailpit.axllent.org) and point the `Smtp`
settings at it, with `Smtp:EnableSsl` set to `false`:

```sh
docker run --rm -p 127.0.0.1:1025:1025 -p 127.0.0.1:8025:8025 -e MP_SMTP_AUTH_ACCEPT_ANY=1 -e MP_SMTP_AUTH_ALLOW_INSECURE=1 axllent/mailpit
```

## Automated tests

```sh
dotnet test backend/ExcursionSaaS.slnx
npm --prefix frontend test
```

| Suite | Covers |
| --- | --- |
| `backend/tests/.../Unit` | Business rules, permissions, tokens, hashing, logo checks |
| `backend/tests/.../Integration` | The real HTTP API with MySQL: cookies, authorization, queries, audit log, limits, organisation roles, two-factor authentication, who must set it up, reminders, Google sign-in, seeding, deleting and restoring accounts, taking over and transferring organisations, simultaneous requests, permanent deletion, the role, Google, deletion and offer migrations |
| `frontend/src/**/*.test.ts(x)` | Hooks, API client, route guards, forms and main pages |

### Integration tests

These are **skipped** unless `VOYRA_TEST_MYSQL` points to a MySQL 8 server. In PowerShell:

```powershell
$env:VOYRA_TEST_MYSQL = "Server=localhost;Port=3306;User=root;Password=your-password;"
dotnet test backend/ExcursionSaaS.slnx
```

Each run creates its own `voyra_test_...` database and drops it afterwards. A database named in the
connection string is ignored. The MySQL user must be allowed to create and drop databases. An
interrupted run can leave its database behind, which is safe to delete.

Emails are captured in memory and never sent.

The API uses `TestClock` in place of the real clock. A test stops it with `api.Clock.StoppedAt` and moves it by days. The
[maintenance job](account-deletion.md#the-background-job) does not run by itself in tests: they start it with `RunOnceAsync`. Classes that do
this have their own database (`IClassFixture<ApiFactory>`), so they cannot delete accounts of other tests.

`MfaSetupGateTests` calls every endpoint as an administrator and as an owner without MFA. A new endpoint is refused by itself.
If it must work before the setup, add `[AllowWithoutRequiredMfa]` and the endpoint to the list in that class. In the other
tests, owners and administrators have MFA (`SignInNew(hasMfa: true)`), because without it they can do nothing.

Tests never call Google. `FakeGoogle` replaces the HTTP connection to it and signs tokens with its own key, so the real
validation runs. It is part of the test project, and no setting of the API can switch to another provider.

### Continuous integration

`.github/workflows/ci.yml` runs on pull requests to `development` and `master`, and after each merge. The
`Backend` job builds and tests with its own MySQL server, and fails if any test is skipped. The
`Frontend` job lints, tests and builds.

### Not covered

Signing in with the real Google, sending through a real SMTP server, the Docker and replication scripts, the appearance of pages, and
full browser flows from the frontend to the API.
