# Voyra

Voyra is a web application for planning and managing excursions. Organisers create
organisations, and travellers discover and join them.

> **Status:** in active development, not production ready. See [What works today](#what-works-today).

The code uses the project's original name, `ExcursionSaaS`, for namespaces and projects.

## What works today

| Area | State |
| --- | --- |
| Registration with a 6-digit email code, login, logout | Implemented |
| Password reset with an emailed code | Implemented |
| Sign-in and registration with Google, connecting and disconnecting it | Implemented, optional |
| Two-factor authentication with an authenticator app and recovery codes | Implemented; required for administrators, organisation owners and the rights of Managers |
| My account page: view details, change name and surname | Implemented |
| Deleting an account, restoring it for 30 days, and taking over its organisations | Implemented |
| Organisations: browse, search, create, edit, delete, join, leave, transfer ownership | Implemented |
| Roles in organisations: Manager, Organiser, Guide and Driver, assigned by the owner | Implemented; only Manager has additional rights so far |
| Top organisations by popularity or distance | Implemented |
| Logo upload (PNG, JPG, WEBP, up to 2 MB) | Implemented |
| Audit log with filters, for administrators | Implemented |
| Light and dark theme | Implemented |
| Events and notifications | Database model only, no API endpoints |
| Payments for paid organisations | Not implemented |
| Joining private organisations by invitation | Not implemented |

## Tech stack

- **Backend:** .NET 10 Web API, EF Core 9, Pomelo MySQL provider, JWT, BCrypt, Swagger
- **Frontend:** React 19, TypeScript, Vite, Tailwind CSS 4, React Router 7, Axios
- **Database:** MySQL 8, with an optional one-source, two-replica Docker setup

## Repository layout

```text
backend/
  src/ExcursionSaaS.API             Controllers, startup, middleware
  src/ExcursionSaaS.Application     DTOs, interfaces, business logic
  src/ExcursionSaaS.Domain          Entities and enums
  src/ExcursionSaaS.Infrastructure  EF Core, repositories, JWT, email, file storage
  tests/ExcursionSaaS.Tests         Unit and integration tests
frontend/src/                       React application
docs/                               How each feature works, and why
docker/                             MySQL images and the replication script
docker-compose.yml                  The whole application, and optional MySQL replicas
```

See the [project documentation](docs/README.md) for how each feature works.

## Getting started

### Quick start with Docker

You need only Docker Desktop. Copy the example file and replace **every** placeholder in it. You can generate
`Jwt__Key` with `openssl rand -base64 48`. `Mfa__EncryptionKey` must be the output of `openssl rand -base64 32`.

```sh
cp .env.example .env
docker compose up -d --build
```

Open `http://localhost:8080`, or `http://localhost:8080/swagger` for the API. Migrations are applied before the
API starts. Sign in with one of the [test accounts](docs/testing.md#test-accounts) and your `Seed__Password`.

- Run the same command after pulling changes. Afterwards, the containers start together with Docker.
- `docker compose stop` stops the application and keeps the data. `docker compose logs api` shows the API log.
- If a start fails, `docker compose logs migrate` shows whether a migration was the reason.
- Registration, password reset and turning on two-factor authentication need a real SMTP account in `.env`. The rest
  works without it.
- Administrators and owners of organisations [must use two-factor
  authentication](docs/authentication.md#required-two-factor-authentication). For `seed-admin` and `seed-owner`, set
  [`Seed__MfaKey`](docs/testing.md#test-accounts) before the first start.
- "Continue with Google" appears only after you [set it up](#optional-sign-in-with-google).
- **Port already in use?** Set another `APP_PORT` or `MYSQL_PORT` in `.env`.

The images contain a finished build, so code changes appear only after `--build`. To develop with hot reload, use
the steps below. They can share the same database.

## Development setup

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) and the EF Core tool:
  `dotnet tool install --global dotnet-ef`
- A current Node.js LTS release with npm
- Docker Desktop, or your own MySQL 8 server
- An SMTP account, which registration needs to send verification codes

### 1. Start the database

Copy the example file and replace **every** placeholder password in it:

```sh
cp .env.example .env
docker compose up -d --build mysql-master
```

The first start creates `excursion_db` and the `app` user, which has access to that database only.
Wait until `docker compose ps` shows `healthy`.

- **Port already in use?** If MySQL already runs on your machine, set another `MYSQL_PORT` in `.env`,
  for example `3316`, and use the same port in the connection string in step 3.
- The ports accept connections from this computer only. `MYSQL_BIND_ADDRESS` changes that.
- The users and passwords are created only with an empty data volume. Changing them in `.env` later does
  not change an existing database.

### 2. Only without Docker: create the database and user

Skip this step if you use Docker. On your own MySQL 8 server, run this as root, with your own password:

```sql
CREATE DATABASE IF NOT EXISTS excursion_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
CREATE USER IF NOT EXISTS 'app'@'%' IDENTIFIED BY 'your-app-password';
GRANT ALL PRIVILEGES ON `excursion\_db`.* TO 'app'@'%';
```

### 3. Configure the backend

Outside Docker, the backend does **not** read the root `.env` file. For local development, create
`backend/src/ExcursionSaaS.API/appsettings.Development.json`. Git ignores this file. With Docker, the port
and password must match `MYSQL_PORT` and `MYSQL_APP_PASSWORD` in `.env`.

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=localhost;Port=3306;Database=excursion_db;User=app;Password=your-app-password;"
  },
  "Jwt": {
    "Key": "a-random-secret-of-at-least-32-bytes",
    "Issuer": "ExcursionSaaS",
    "Audience": "ExcursionSaaSKorisnici",
    "ExpirationMinutes": "60"
  },
  "Mfa": {
    "EncryptionKey": "output-of-openssl-rand-base64-32"
  },
  "Smtp": {
    "Host": "smtp.example.com",
    "Port": "587",
    "Username": "your-smtp-username",
    "Password": "your-smtp-password",
    "From": "no-reply@example.com",
    "EnableSsl": "true"
  }
}
```

You can generate a JWT key with `openssl rand -base64 48` and the MFA key with `openssl rand -base64 32`. To get ready-made accounts for each role, see
[Test accounts](docs/testing.md#test-accounts).

### 4. Apply migrations and run the API

```sh
cd backend
dotnet restore
dotnet dev-certs https --trust
dotnet ef database update --project src/ExcursionSaaS.Infrastructure --startup-project src/ExcursionSaaS.API
dotnet run --project src/ExcursionSaaS.API --launch-profile https
```

The API listens on `https://localhost:7084`, with Swagger at
`https://localhost:7084/swagger`. Use the `https` profile, because the frontend proxy
targets that port.

### 5. Run the frontend

In a second terminal:

```sh
cd frontend
npm ci
npm run dev
```

Open `http://localhost:5173`. Vite forwards `/api` to the backend, so no frontend
`.env` file is needed for local work.

## Optional: sign-in with Google

Without these settings, the application works as usual and hides the Google buttons. You need your own Google account
and a project in [Google Cloud Console](https://console.cloud.google.com/). The names of pages there can change.

1. Create a project, then open **Google Auth Platform** and enter the application name and your support email.
2. Under **Audience**, choose **External**. While the status is **Testing**, add the Google accounts that you will use as
   **Test users**.
3. Under **Data access**, add only the scopes `openid`, `.../auth/userinfo.email` and `.../auth/userinfo.profile`.
4. Under **Clients**, create a client of the type **Web application**. Under **Authorized redirect URIs**, add the address
   for each way in which you run the application:

   | How you run it | Redirect URI |
   | --- | --- |
   | Docker | `http://localhost:8080/api/Auth/google/callback`, with your `APP_PORT` |
   | Vite and `dotnet run` | `http://localhost:5173/api/Auth/google/callback` |
   | Production | `https://your-domain/api/Auth/google/callback` |

   **Authorized JavaScript origins** can stay empty.
5. Copy the client ID and secret. Store the secret at once, because Google may not show it again.
6. Set all three values and restart the API. With only some of them, the API does not start and says which are missing.
   - With Docker, set them in `.env`, then run `docker compose up -d`:

   ```sh
   Google__ClientId=your-client-id.apps.googleusercontent.com
   Google__ClientSecret=your-client-secret
   Google__RedirectUri=http://localhost:8080/api/Auth/google/callback
   ```

   - Without Docker, add this to `appsettings.Development.json`. The port is the one of Vite:

   ```json
   "Google": {
     "ClientId": "your-client-id.apps.googleusercontent.com",
     "ClientSecret": "your-client-secret",
     "RedirectUri": "http://localhost:5173/api/Auth/google/callback"
   }
   ```

- The redirect address is the address of the **frontend**, which forwards it to the API. It must equal the one at Google
  exactly, including the port. Otherwise Google shows `redirect_uri_mismatch`.
- Open the application at the same address. With `localhost` in the settings, a sign-in started at `127.0.0.1` fails,
  because the browser keeps separate cookies for them.
- Never commit the client secret. If it leaks, create a new one in Google Cloud Console and delete the old one.

[Authentication](docs/authentication.md#sign-in-with-google) explains how it works.

## Configuration reference

In environment variables, replace `:` with `__`, for example `Jwt__Key`.

| Key | Required | Notes |
| --- | --- | --- |
| `ConnectionStrings:DefaultConnection` | Yes | MySQL connection string |
| `Jwt:Key` | Yes | At least 32 bytes; the API refuses to start otherwise |
| `Jwt:Issuer`, `Jwt:Audience` | Yes | The API refuses to start without them |
| `Jwt:ExpirationMinutes` | Yes | Lifetime of the token and its cookie |
| `Mfa:EncryptionKey` | Yes | 32 random bytes in base64; the API refuses to start otherwise. Encrypts the keys of authenticator apps. Keep a copy outside the database and its backups: [what happens if it is lost](docs/authentication.md#the-encryption-key) |
| `Google:ClientId`, `Google:ClientSecret`, `Google:RedirectUri` | For Google sign-in | All or none; the API refuses to start with only some of them. See [Sign-in with Google](#optional-sign-in-with-google) |
| `Smtp:Host`, `Smtp:Port`, `Smtp:Username`, `Smtp:Password` | For registration, password reset, turning on MFA and connecting Google | Read when an email is sent |
| `Smtp:From`, `Smtp:EnableSsl` | No | Default to the username and `true` |
| `App:PublicUrl` | For links in emails | Address of the frontend, such as `https://your-domain`. Without it, emails about [deleted accounts](docs/account-deletion.md#emails) have no links |
| `AccountMaintenance:Enabled` | No | `true` (default) or `false`; the API refuses to start with anything else. With `false`, no reminders are sent, and deleted accounts and old audit entries are [not removed](docs/account-deletion.md#the-background-job) |
| `Cors:AllowedOrigins:0`, `:1`, ... | In production | Defaults to `http://localhost:5173` |
| `Uploads:Path` | No | Defaults to `uploads/` in the API folder |
| `ForwardedHeaders:KnownProxies:0`, `ForwardedHeaders:KnownNetworks:0` | Behind a proxy | Only listed proxies are trusted for client IP addresses |
| `Seed:Enabled`, `Seed:Password` | No | Create test accounts; work only in `Development` |
| `Seed:MfaKey` | No | Turns two-factor authentication on for `seed-admin`, `seed-owner` and `seed-manager`. Without it, the first two can only open the setup. See [test accounts](docs/testing.md#test-accounts) |
| `VITE_API_BASE_URL` (frontend) | No | Set at build time when the API is on another origin |

## Optional: MySQL replication

The API uses only the source database. The replicas are there for experimenting with
replication.

> **Warning:** `docker/setup-replication.sh` **drops and recreates `excursion_db`** on all
> three servers. Run it only on a fresh setup, before applying migrations.

The script needs a POSIX shell and the `mysql` client on your machine:

```sh
docker compose up -d --build mysql-master mysql-slave1 mysql-slave2
export ROOT_PASS='...' REPL_USER='repl' REPL_PASS='...'
sh docker/setup-replication.sh
```

Then `docker compose up -d --build` applies the migrations and starts the application. It does not start the
replicas, which belong to the `replication` profile.

The script asks you to type the database name before it deletes anything. `--yes` skips the question.
`ROOT_PASS`, `REPL_USER` and `REPL_PASS` must match `.env`, where `ROOT_PASS` equals `MYSQL_ROOT_PASSWORD`.
If you changed the ports, also export `MYSQL_PORT`, `MYSQL_REPLICA1_PORT` and `MYSQL_REPLICA2_PORT`.

## API overview

All routes start with `/api`. Swagger documents the request and response bodies.

| Route | Access |
| --- | --- |
| `POST /Auth/register`, `/Auth/verify-email`, `/Auth/resend-code`, `/Auth/login`, `/Auth/login/mfa`, `/Auth/logout`, `/Auth/forgot-password`, `/Auth/reset-password` | Public |
| `GET /Auth/me` | Public; empty values when signed out |
| `GET /Auth/google`, `/Auth/google/callback`, `/Auth/google/result`, `POST /Auth/google/start`, `/Auth/google/register`, `/Auth/google/link` | Public |
| `GET`, `PUT /Account` | Signed in; own account only |
| `GET /Account/mfa`, `POST /Account/mfa/setup/email-code`, `/Account/mfa/setup`, `/Account/mfa/confirm`, `/Account/mfa/replace`, `/Account/mfa/recovery-codes`, `/Account/mfa/disable` | Signed in; own account only. Administrators, owners and Managers cannot turn MFA off |
| `POST /Account/google/connect/start`, `/Account/google/connect/email-code`, `/Account/google/connect`, `/Account/google/disconnect/email-code`, `/Account/google/disconnect`, `/Account/google/confirm` | Signed in; own account only. Google cannot be disconnected from an account without a password |
| `GET`, `POST /Account/deletion`, `POST /Account/deletion/email-code` | Signed in; own account only. Not the last administrator |
| `GET`, `POST /Auth/restore` | Right after logging in to a deleted account |
| `GET /Organisation/offers`, `POST /Organisation/offers/{id}/accept`, `/Organisation/offers/{id}/decline` | Signed in; own offers only |
| `POST /Organisation/offers/{id}/withdraw` | Owner of the organisation |
| `GET /Organisation`, `/Organisation/top`, `/Organisation/{id}` | Public; private organisations are visible to members only |
| `GET /Organisation/joined`, `POST /Organisation/{id}/join`, `DELETE /Organisation/{id}/leave` | Signed in |
| `GET /Organisation/owned`, `POST /Organisation`, `POST /Organisation/logo` | Signed in; creating needs MFA, and a user can own up to 2 organisations then. 10 logos per hour |
| `DELETE /Organisation/{id}` | That organisation's owner, or Admin |
| `POST /Organisation/{id}/promote/{memberId}` | That organisation's owner. Offers the ownership to a member, who needs MFA to accept |
| `PUT /Organisation/{id}`, `DELETE /Organisation/{id}/members/{memberId}` | That organisation's owner, or Admin; [partly its managers](docs/organisations.md#who-can-do-what) |
| `GET /Organisation/{id}/assignable-roles`, `PUT /Organisation/{id}/members/{memberId}/role` | That organisation's owner; 30 changes per hour |
| `GET /AuditLog`, `/AuditLog/entity/{entityName}/{entityId}`, `/Admin/accounts-without-mfa` | Admin |

Administrators and owners without MFA get 403 from every route except those for [signing in, the setup and deleting the
account](docs/authentication.md#required-two-factor-authentication).

The JWT is stored in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie. Requests are limited
per IP address: 10 per minute for most authentication routes and 100 for the rest.

## Checks

Before opening a pull request, run:

```sh
dotnet test backend/ExcursionSaaS.slnx
cd frontend
npm test
npm run lint
npm run build
```

Integration tests need a MySQL server. See [Testing](docs/testing.md).

## Branches and contributing

| Branch | Purpose |
| --- | --- |
| `master` | Stable, releasable code |
| `development` | Integration branch, the target of everyday pull requests |
| `feature/*`, `fix/*`, `docs/*`, `chore/*` | Short-lived branches created from `development` |

1. Branch from an up-to-date `development`.
2. Use [Conventional Commits](https://www.conventionalcommits.org/), for example
   `feat(frontend): add event list`.
3. Open a pull request into `development`.
4. Release by opening a pull request from `development` into `master`.

Never commit `.env` files, `appsettings.Development.json`, keys or passwords.

## License

No license has been chosen yet, so no permission to reuse the code is granted.
