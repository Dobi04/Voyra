# Authentication

Code: `AuthController`, `AuthService`, `JwtTokenGenerator`, and `AuthModal` in the frontend. For two-factor
authentication: `MfaController`, `MfaService`, `SecondFactorVerifier`, and `MfaPage` in the frontend. For Google:
`GoogleAuthController`, `GoogleAccountController`, `GoogleSignInService`, `GoogleAccountService`,
`GoogleIdentityProvider`, and `GoogleReturnPage` and `GooglePage` in the frontend.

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

A username of an existing account is refused with "This username is already in use.". Usernames are visible to others
anyway, and the user could not continue without knowing. An email address in use is never reported: see
[Not revealing accounts](#not-revealing-accounts).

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
  Tokens issued before this check existed are refused. The same query refuses a [deleted account](account-deletion.md).
  It is a concurrency token: if a password reset and another change overlap, the reset still ends every session.
- The token also contains the account role, but the API replaces it with the one from the same query. A role changed in
  the database therefore applies to the next request, also in open sessions.
- `GET /api/Auth/me` returns the current username and role, and `mfaSetupRequired`. The frontend calls it at startup and
  after signing in: see [Required two-factor authentication](#required-two-factor-authentication).

## Resetting a password

1. `POST /api/Auth/forgot-password` emails a code. The answer is the same for unknown addresses.
2. `POST /api/Auth/reset-password` takes the email, the code and a new password.

The same steps add a password to an account that was created with Google. The answer does not show that it had none.

A successful reset signs the user out everywhere, sends an email about the change, and is recorded in the
audit log as `PasswordReset`. It does not disconnect [Google](#sign-in-with-google), so someone who suspects misuse
should also check the connected account in My account. It does not sign the user in, and does not turn off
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

## Sign-in with Google

"Continue with Google" is in the login and registration forms. It appears only when Google is configured: see the
[README](../README.md#optional-sign-in-with-google).

### The flow

1. `POST /api/Auth/google/start` creates `state`, `nonce` and a PKCE verifier, and returns the Google page to open.
2. Google returns the browser to `GET /api/Auth/google/callback` with a code. The API exchanges it for an ID token and
   checks the signature, `iss`, `aud`, `exp`, `nonce` and `email_verified`.
3. The API sets cookies and redirects to `/auth/google` in the frontend. That page asks `GET /api/Auth/google/result`
   what to do next.

- Browsers do not send a `Strict` cookie with a return from another site. The callback therefore never needs the session.
  It redirects to a page of the application, whose own requests contain the cookies again.
- The redirect to the frontend contains no parameters, so messages and personal details stay out of the address and history.
- The address for Google comes from `Google:RedirectUri`, never from the `Host` header, which a client can choose.
- After signing in, only a path inside the application is opened. Anything else becomes `/`.
- Only `openid`, `email` and `profile` are requested. No Google token is stored, because the API uses the ID token once.
- nginx does not log the callback, because its address contains the code. A proxy in production must do the same.

### What happens after the return

An account is found by `sub`, the permanent Google ID, which is unique in the database. An email can change owners.

| Google account | Result |
| --- | --- |
| Connected to an account | Signed in, or asked for the second step when MFA is on |
| Connected to a deleted account | Asked whether to [restore it](account-deletion.md#restoring), after the second step when MFA is on |
| Unknown, and its email is not in use | Chooses a username, then gets a `User` account with a verified email |
| Unknown, and its email belongs to an account with a password | Enters that password once, and the second step when MFA is on. Then Google is connected |
| Unknown, and its email belongs to an account with another Google account | Refused |
| Email not verified by Google | Refused |

- The email in Voyra stays the same when the one at Google changes.
- The password for connecting can be wrong 5 times in 15 minutes for one account. It is counted in the database before
  the password is checked. A password reset clears the count.
- Nothing is stored until the new user chooses a username. An unfinished registration expires after 10 minutes.
- Here a username that waits for email verification is also reported as in use. Otherwise the form would fail without a
  reason. The suggested username ignores such registrations, so it does not reveal them.
- Connecting signs out all other sessions and sends an email.

### Cookies

| Cookie | Contains | `SameSite` | Lifetime |
| --- | --- | --- | --- |
| `googleFlow` | `state`, `nonce`, the PKCE verifier and the purpose | `Lax`, to arrive with the return from Google | 10 minutes |
| `googleStep` | The next step and the checked identity | `Strict` | 10 minutes |
| `googleProof` | A confirmation of one action | `Strict` | 5 minutes |

All are `HttpOnly`, `Secure` and encrypted, each with its own key derived from `Jwt:Key`. One cookie is therefore not
accepted in place of another. For a signed-in user they contain the user ID and `SessionVersion`, so they are useless to
another user or after a password reset. `googleFlow` and `googleProof` work once, and `googleStep` can finish one
registration or connection. `UsedGoogleTicket` remembers the used ones until they expire.

### Accounts without a password

`User.PasswordHash` is empty for accounts created with Google. The database refuses an account that has neither a
password nor Google.

- A password login fails with the usual message, after checking the dummy hash.
- Where other accounts confirm an action with the password, these accounts sign in with Google again. The confirmation is
  valid for 5 minutes, for one action, once, and only with the connected Google account.
- The account decides which one is needed, not the request. An account with a password can never use Google instead of it.

`IIdentityConfirmationService` decides this for every sensitive action. A new action needs a value in `IdentityAction` and
a rule in that service.

**What a Google confirmation proves:** that someone who can use the Google account in this browser approved it just now.
It does not prove that the Google password was entered again. Google documents no way to ask for that: `prompt` can only
show the list of accounts, and `auth_time` is available only to applications for which it is turned on.

### Connecting and disconnecting

This is on `/account/google`. Both need the password and a second factor: a code from the app or a recovery code when MFA
is on, otherwise an emailed code. Both sign out the other sessions and send an email.

- Connecting starts at Google, and is finished only by a request with the session of the user who started it.
- Google cannot be disconnected from an account without a password. The user first adds one with "Forgot password?".
  The database rule above also covers simultaneous requests.

## Two-factor authentication

MFA uses codes from an authenticator app (TOTP). `User.MfaEnabledAt` shows whether it is on, and since when.

### Turning it on

1. `POST /api/Account/mfa/setup/email-code` emails a code with its own purpose, `MfaSetup`.
2. `POST /api/Account/mfa/setup` takes the password and that code, and returns the key for the app. The browser
   draws the QR code itself, so the key never reaches another service.
3. `POST /api/Account/mfa/confirm` takes the first code from the app. Only now is MFA on. The response contains the
   recovery codes, the other sessions are signed out, and this one gets a new token.

Without a password, step 2 needs a new [Google confirmation](#accounts-without-a-password) instead, together with the
emailed code.

An unfinished setup expires after 10 minutes or 10 wrong codes, and does not change the login.

### Logging in

1. `POST /api/Auth/login` checks the password. With MFA on, it returns `mfaRequired: true` and no session.
2. `POST /api/Auth/login/mfa` takes a code from the app or a recovery code, and creates the session.

Google replaces only the password in step 1. The second step is the same.

Between the steps, the `mfaToken` cookie proves that the password or the Google sign-in was correct. It is valid for 5 minutes and is sent
only to `/api/Auth`. It has its own signing key and audience, so no endpoint accepts it as a session, and a session is
not accepted in its place. It contains `SessionVersion`, so a password reset cancels it.

If the account is deleted, the login ends with a question instead of a session: see
[Restoring](account-deletion.md#restoring).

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
recovery code. Accounts without a password use a new [Google confirmation](#accounts-without-a-password) instead of the
password. Every change sends an email and is recorded in the audit log.

- The old app works until the new one is confirmed. The recovery codes stay the same, and the other sessions are signed out.
- New recovery codes replace all the old ones.
- `MfaPolicy` is the only place that says which account roles must use MFA. A role that is not listed there as exempt requires
  it. Those users cannot turn MFA off, but can replace the app and the recovery codes.
- A role in an organisation can require MFA too: see [Roles and MFA](organisations.md#roles-and-mfa).
- `GET /api/Admin/accounts-without-mfa` lists the accounts that should have MFA by the same rule. It covers account roles only,
  not owners and Managers. Only administrators can open it.

Wrong codes and passwords return 400 here, not 401, because the frontend signs the user out after a 401. A reached
limit returns 429.

### Required two-factor authentication

| Who | Without MFA |
| --- | --- |
| An account with the role `Admin`, and the owner of at least one organisation | Can only set it up, sign out and delete the account |
| A Manager | Uses the application, but has the rights of a participant and gets reminders: see [Roles and MFA](organisations.md#roles-and-mfa) |
| Everybody else | Optional |

There is no grace period and no setting that turns the rule off.

`SessionValidator` reads the role, the owned organisations and `MfaEnabledAt` from the database in one query for each
request with a token. The token is never asked. An open session is therefore blocked as soon as its user becomes an
administrator or owner, and free again right after turning MFA on or losing the role, without a new sign-in. It does not
matter whether the user signed in with a password or with Google.

`MfaSetupGate` refuses every endpoint to a blocked account with 403 and `code: "MfaSetupRequired"`, also the public ones.
A new endpoint is refused too, unless it has `[AllowWithoutRequiredMfa]`. Only these have it:

| Endpoints | Why |
| --- | --- |
| `me`, sign-in, sign-out, registration, email codes and password reset in `/api/Auth` | Session and sign-in, also with another account |
| `/api/Auth/google/*`, and `POST /api/Account/google/confirm` | Google sign-in, and the confirmation of accounts without a password |
| `GET /api/Account/mfa`, `setup/email-code`, `setup` and `confirm` | The setup itself |
| `/api/Account/deletion/*` and `/api/Auth/restore` | Nobody must turn MFA on to [delete their account](account-deletion.md) |

`MfaSetupGateTests` calls every endpoint that the application has, and compares the allowed ones with its own list. It
fails when a new endpoint appears that the list does not agree with.

The frontend only follows this. It opens `/account/mfa` instead of every other page, and returns to the requested address
after the recovery codes are saved. The state is kept in memory, never in `localStorage`.

#### Before the first release with this rule

Every administrator and owner without MFA is blocked at the first request after the release.

1. Check that emails arrive, because the setup needs an emailed code.
2. Let at least one administrator turn MFA on before the release. `GET /api/Admin/accounts-without-mfa` lists the others.
3. Existing Managers without MFA get their first reminder right after the release, at most 200 every 5 minutes.

#### When the email does not arrive

Fix the email settings first. If somebody cannot wait, a person with access to the database can give them one setup code.
It replaces only the email: the password or Google, and the authenticator app, are still needed.

1. Confirm the person's identity outside the application, for example in a video call. An email is not enough.
2. Ask them to open the setup page and click "Send code" first. A later click would replace the code from step 4.
3. Create a code and its hash. The hash is the part after the colon:

   ```sh
   CODE=$(LC_ALL=C tr -dc '23456789ABCDEFGHJKLMNPQRSTUVWXYZ' < /dev/urandom | head -c 8); echo "$CODE"
   printf '%s' "$CODE" | docker run --rm -i httpd:2.4-alpine htpasswd -niBC 11 ""
   ```

4. Run this in the database, with the right username and hash. It must change at least one row. It changes none for a deleted
   account, or when MFA is already on:

   <!-- MfaSetupGateTests runs exactly this statement. -->
   ```sql
   INSERT INTO `UserCode` (`UserId`, `Purpose`, `CodeHash`, `ExpiresAt`, `Attempts`, `LastSentAt`, `SentCount`, `PeriodStartedAt`)
   SELECT `Id`, 'MfaSetup', 'the-hash', UTC_TIMESTAMP() + INTERVAL 15 MINUTE, 0, UTC_TIMESTAMP(), 1, UTC_TIMESTAMP()
   FROM `User` WHERE `Username` = 'their-username' AND `MfaEnabledAt` IS NULL AND `DeactivatedAt` IS NULL
   ON DUPLICATE KEY UPDATE `CodeHash` = VALUES(`CodeHash`), `ExpiresAt` = VALUES(`ExpiresAt`), `Attempts` = 0;
   ```

5. Tell them the code during the call. It is valid for 15 minutes and works once.
6. Write down who did this, when and why. Manual SQL is not recorded in the audit log.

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
   protected by the password only. An administrator or owner can do nothing else before that.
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

It applies at once, and the account must then [turn MFA on](#required-two-factor-authentication). Manual SQL is not recorded
in the audit log.

## Not revealing accounts

- Registration and resend return the same message whether or not an account with that email exists.
- A registration with an email in use is stored like any other and reserves the username, but no code is sent and none is
  accepted. If the username stayed free, trying it again would show that the email has an account.
- Registration hashes the password for every request, and does not wait for the email. Response times
  are therefore similar, and a mail server error looks the same for everyone.
- Login verifies a dummy BCrypt hash for unknown users, so response times are similar.
- Login returns the same message for an unknown user, for a wrong password and for an account without a password.
- After the return from Google, the message can show that an account exists. Only the owner of that email sees it.
- A [deleted account](account-deletion.md#restoring) shows that it waits for deletion only after a correct login.

Keep these properties when changing messages or the order of checks.

## Rate limits

Limits use a fixed one-minute window per IP address: `auth` allows 10 requests and `api` allows 100. `me` and
`logout` are excluded. Counters are kept in memory, so each API instance counts separately.

These limits are checked before authentication, so refused requests never reach the database. The user is not known
at that point, so a limit per account cannot be another policy there. A policy on an action would also replace the
one on its controller. Logo uploads and role changes are therefore limited per account by `LogoUploadLimitFilter` and
`RoleChangeLimitFilter`, in addition to `api`: see [logos](organisations.md#logos) and
[roles](organisations.md#roles-and-rights). Both use `AccountLimitFilter`.

Behind a reverse proxy, every user appears to have the proxy's address until
`ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks` is set. The API then accepts
`X-Forwarded-For` and `X-Forwarded-Proto` from those addresses only, for one hop. Without this
restriction, a client could forge its address to avoid limits and falsify the audit log.
