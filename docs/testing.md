# Testing

## Test accounts

In development, the API can create one account for each role at startup. With Docker, set `Seed__Enabled` and
`Seed__Password` in `.env`. Without Docker, add this to
`backend/src/ExcursionSaaS.API/appsettings.Development.json`, with a password of your choice:

```json
"Seed": {
  "Enabled": true,
  "Password": "at-least-8-characters"
}
```

Apply migrations, start the API and sign in with that password:

| Username | Account role | Organisation role |
| --- | --- | --- |
| `seed-admin` | Admin | None |
| `seed-owner` | Owner | Owner of all three seed organisations |
| `seed-user` | User | Participant in Seed Free Tours |
| `seed-driver` | User | Driver in Seed Free Tours |

The organisations cover the main cases: **Seed Free Tours** (public, free), **Seed Paid Tours**
(public, paid) and **Seed Private Club** (private).

- Seeding runs only when the environment is `Development`, whatever the settings say.
- It adds missing records and never resets existing ones. After changing `Seed:Password`, delete the seed
  organisations and accounts to create them again.
- Never point a development configuration at a production database.

## Automated tests

```sh
dotnet test backend/ExcursionSaaS.slnx
npm --prefix frontend test
```

| Suite | Covers |
| --- | --- |
| `backend/tests/.../Unit` | Business rules, permissions, tokens, hashing, logo checks |
| `backend/tests/.../Integration` | The real HTTP API with MySQL: cookies, authorization, queries, audit log, rate limits, seeding |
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

### Continuous integration

`.github/workflows/ci.yml` runs on pull requests to `development` and `master`, and after each merge. The
`Backend` job builds and tests with its own MySQL server, and fails if any test is skipped. The
`Frontend` job lints, tests and builds.

### Not covered

Sending through a real SMTP server, the Docker and replication scripts, the appearance of pages, and
full browser flows from the frontend to the API.
