# Authentication

Code: `AuthController`, `AuthService`, `JwtTokenGenerator`, and `AuthModal` in the frontend. For two-factor
authentication: `MfaController`, `MfaService`, `SecondFactorVerifier`, and `MfaPage` in the frontend.

## Registration

1. `POST /api/Auth/register` stores a `PendingUserRegistration` and emails a 6-digit code.
2. `POST /api/Auth/verify-email` checks the code, creates the real `User` and signs them in.

Nothing is written to the `User` table until the email is verified. The first version kept the
code on `User`, which let anyone occupy a username or an email address they did not own.

| Limit | Value |
| --- | --- |
| Code lifetime | 5 minutes |
| Wrong attempts for one code | 5 |
| Time between resends | 60 seconds |
| Resends for one registration | 5 |

`VerificationEmail` builds the HTML email. It uses tables and inline styles, because email clients ignore
most modern CSS. The logo is attached to the message (`cid:`), since clients block data URIs and a link would need
a public address. The name is user input, so it is encoded. Email clients remove scripts, so a copy button is not
possible; one click selects the whole code in clients that allow it. The verification dialog has a "Paste code"
button instead, which browsers allow only over HTTPS and on `localhost`.
`Smtp:From` accepts a display name: `Voyra <no-reply@example.com>`.

While a code is valid, another registration with the same username or email is ignored. Once it
expires, registering again replaces it.

Codes are sent through `EmailQueue` after the response, as for [password resets](#resetting-a-password). A failed
email is written to the log and does not change the answer. The user can then ask for a new code with "Resend".

## Login and session

The API puts a JWT in the `authToken` cookie, which is `HttpOnly`, `Secure` and
`SameSite=Strict`. Page scripts cannot read it, unlike the `localStorage` token used before
`e9f1309`. The `token` field in responses is always empty.

- `Secure` means that the browser must reach the API over HTTPS, except on `localhost` in
  browsers that treat it as secure.
- `SameSite=Strict` means that the frontend and API must share a site in production.
- `POST /api/Auth/logout` deletes the cookie. The token itself stays valid until it expires, so
  keep `Jwt:ExpirationMinutes` short.
- Every token contains the user's `SessionVersion`. The API compares it with the database on each request with
  a token, so increasing the number signs the user out everywhere. This costs one short query per request.
  Tokens issued before this check existed are refused.
  It is a concurrency token: if a password reset and another change overlap, the reset still ends every session.
- The role is stored in the token. A role changed directly in the database applies only after
  the user signs in again.
- `GET /api/Auth/me` returns the current username and role. The frontend calls it at startup.

## Resetting a password

1. `POST /api/Auth/forgot-password` emails a code. The answer is the same for unknown addresses.
2. `POST /api/Auth/reset-password` takes the email, the code and a new password.

A successful reset signs the user out everywhere, sends an email about the change, and is recorded in the
audit log as `PasswordReset`. It does not sign the user in, and does not turn off
[two-factor authentication](#two-factor-authentication). Nothing in the reset shows whether the account uses it.

| Limit | Value |
| --- | --- |
| Code lifetime | 15 minutes |
| Attempts for one code | 5 |
| Time between codes | 60 seconds |
| Codes for one account | 5 per hour |

- The code has 8 letters and digits, not 6 digits as in registration. It opens an existing account, so
  guessing it over a long time must not be realistic.
- `UserCode` stores only a BCrypt hash. A new code replaces the previous one, and a used code is deleted. The
  `Purpose` column lets other actions use the same table, and a code works only for its own purpose.
- `UserCodeService` creates and checks these codes. The setup of two-factor authentication uses it too.
- An attempt is counted before the code is checked, so simultaneous requests cannot exceed the limit.
- Emails go through `EmailQueue` after the response. Waiting for the mail server would show that the account
  exists. The queue is in memory: if the application stops, the user must request a new code.
- Emails are sent to the stored address, never to the one from the request.

## Two-factor authentication

MFA uses codes from an authenticator app (TOTP). `User.MfaEnabledAt` shows whether it is on, and since when.

### Turning it on

1. `POST /api/Account/mfa/setup/email-code` emails a code with its own purpose, `MfaSetup`.
2. `POST /api/Account/mfa/setup` takes the password and that code, and returns the key for the app. The browser
   draws the QR code itself, so the key never reaches another service.
3. `POST /api/Account/mfa/confirm` takes the first code from the app. Only now is MFA on. The response contains the
   recovery codes, the other sessions are signed out, and this one gets a new token.

An unfinished setup expires after 10 minutes or 10 wrong codes, and does not change the login.

### Logging in

1. `POST /api/Auth/login` checks the password. With MFA on, it returns `mfaRequired: true` and no session.
2. `POST /api/Auth/login/mfa` takes a code from the app or a recovery code, and creates the session.

Between the steps, the `mfaToken` cookie proves that the password was correct. It is valid for 5 minutes and is sent
only to `/api/Auth`. It has its own signing key and audience, so no endpoint accepts it as a session, and a session is
not accepted in its place. It contains `SessionVersion`, so a password reset cancels it.

The audit log records `Login` only after the second step, and `MfaFailed` for each refused one.

### Limits

| Limit | Value |
| --- | --- |
| Wrong attempts for one account | 5 in 15 minutes |
| Accepted difference between clocks | 30 seconds |

- The login and the changes below share the count, and a wrong password in those changes counts too. It restarts
  15 minutes after the last checked attempt. A new login or a correct code does not clear it.
- An attempt is counted in the database before the code is checked, so simultaneous requests cannot exceed the limit.
- A code from the app works once. `LastUsedStep` moves forward in the same statement that checks it, so an equal or
  older code is refused. After using a code, the user must wait for the next one.
- Someone who knows the password can use up the attempts and delay the owner's login. A password reset stops that.

### Changes

Replacing the app, creating new recovery codes and turning MFA off need the password and a code from the app or a
recovery code. Every change sends an email and is recorded in the audit log.

- The old app works until the new one is confirmed. The recovery codes stay the same, and the other sessions are signed out.
- New recovery codes replace all the old ones.
- `MfaPolicy` is the only place that says which roles must use MFA. A role that is not listed there as exempt requires
  it. Those users cannot turn MFA off, but can replace the app. Nobody is forced to turn it on yet: see issue 30.
- `GET /api/Admin/accounts-without-mfa` lists the accounts that should have MFA by the same rule. Only administrators
  can open it.

Wrong codes and passwords return 400 here, not 401, because the frontend signs the user out after a 401. A reached
limit returns 429.

### Stored data

- The key of the app is encrypted with AES-256-GCM. The user ID is part of the check, so a value copied to another
  user cannot be decrypted. `UserMfa` is not recorded in the audit log, and its secret columns are masked anyway.
- There are 10 recovery codes with 80 random bits each. Only their SHA-256 hashes are stored, which is enough for
  random values of this length. A used code is deleted.

### The encryption key

`Mfa:EncryptionKey` is 32 random bytes in base64, made with `openssl rand -base64 32`. The API does not start without
a valid one. Migrations do not need it.

- Keep it in the secret store of the server, with a copy in a password manager. Do not keep it with the database or
  its backups: together they reveal the keys of all authenticator apps.
- Each environment needs its own key.
- **If it is lost or changed,** codes from apps stop working for everyone, and the API logs an error for each attempt.
  Recovery codes still work, because they do not depend on the key. With one of them, a user can log in and, with
  another, replace the app. Restoring the old key fixes everything. Users without recovery codes need the steps below.
- There is no automatic key rotation.

### Recovering an account without the phone and recovery codes

A password reset does not help, on purpose. For an administrator, someone with access to the database must do this:

1. Confirm the person's identity outside the application, for example in a video call. An email is not enough,
   because an attacker could have access to it.
2. Run this in the database, with the right username. The `SELECT` must return exactly one row:

   ```sql
   START TRANSACTION;
   SELECT `Id`, `Username`, `Email`, `Role` FROM `User` WHERE `Username` = 'their-username' FOR UPDATE;
   DELETE c FROM `MfaRecoveryCode` c JOIN `User` u ON u.`Id` = c.`UserId` WHERE u.`Username` = 'their-username';
   DELETE m FROM `UserMfa` m JOIN `User` u ON u.`Id` = m.`UserId` WHERE u.`Username` = 'their-username';
   UPDATE `User` SET `MfaEnabledAt` = NULL, `SessionVersion` = `SessionVersion` + 1 WHERE `Username` = 'their-username';
   COMMIT;
   ```

3. Ask the person to reset the password, log in and turn MFA on again immediately. Until then, the account is
   protected by the password only and appears in the list of administrators without MFA.
4. Write down who did this, when and why. Manual SQL is not recorded in the audit log and sends no email.

The same steps work for other users.

## Account roles

The only account roles are `User` and `Admin`. New accounts are `User`, and no endpoint changes a role. Being the
owner of an organisation is not an account role: see [Organisations](organisations.md#two-kinds-of-role).

There used to be a global `Owner` role, which users gave themselves with `change-role`. The migration
`RemoveGlobalOwnerRole` turns those accounts into `User` and increases their `SessionVersion`, because their tokens
still contain the old role. They are signed out and must sign in again. Their organisations stay theirs.

- Apply the migration before starting the new API. The API cannot read an account whose role is still `Owner`, so
  its login would fail with 500. Docker Compose already uses this order.
- Rolling back gives `Owner` to every `User` who owns an organisation, because the original roles are not recorded.

In development, use the [seed accounts](testing.md). In production,
register normally, then set the role directly in the database:

```sql
UPDATE `User` SET `Role` = 'Admin' WHERE `Username` = 'your-username';
```

Sign in again afterwards. Manual SQL is not recorded in the audit log.

## Not revealing accounts

- Registration and resend return the same message whether or not the account exists.
- Registration hashes the password before it looks for an account, and does not wait for the email. Response times
  are therefore similar, and a mail server error looks the same for everyone.
- Login verifies a dummy BCrypt hash for unknown users, so response times are similar.
- Login returns the same message for an unknown user and for a wrong password.

Keep these properties when changing messages or the order of checks.

## Rate limits

Limits use a fixed one-minute window per IP address: `auth` allows 10 requests and `api` allows 100. `me` and
`logout` are excluded. Counters are kept in memory, so each API instance counts separately.

These limits are checked before authentication, so refused requests never reach the database. The user is not known
at that point, so a limit per account cannot be another policy there. A policy on an action would also replace the
one on its controller. Logo uploads are therefore limited per account by `LogoUploadLimitFilter`, in addition to
`api`: see [Organisations](organisations.md#logos).

Behind a reverse proxy, every user appears to have the proxy's address until
`ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks` is set. The API then accepts
`X-Forwarded-For` and `X-Forwarded-Proto` from those addresses only, for one hop. Without this
restriction, a client could forge its address to avoid limits and falsify the audit log.
