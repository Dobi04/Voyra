# Authentication

Code: `AuthController`, `AuthService`, `JwtTokenGenerator`, and `AuthModal` in the frontend.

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
- The role is stored in the token. A role changed directly in the database applies only after
  the user signs in again.
- `GET /api/Auth/me` returns the current username and role. The frontend calls it at startup.

## Resetting a password

1. `POST /api/Auth/forgot-password` emails a code. The answer is the same for unknown addresses.
2. `POST /api/Auth/reset-password` takes the email, the code and a new password.

A successful reset signs the user out everywhere, sends an email about the change, and is recorded in the
audit log as `PasswordReset`. It does not sign the user in.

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
- An attempt is counted before the code is checked, so simultaneous requests cannot exceed the limit.
- Emails go through `EmailQueue` after the response. Waiting for the mail server would show that the account
  exists. The queue is in memory: if the application stops, the user must request a new code.
- Emails are sent to the stored address, never to the one from the request.

## Changing roles

`POST /api/Auth/change-role` lets users switch their own account between `User` and `Owner`, and issues
a new token. Nobody can assign `Admin` to themselves, and administrators cannot change their own role,
which prevents accidentally losing the last one.

No endpoint creates administrators. In development, use the [seed accounts](testing.md). In production,
register normally, then set the role directly in the database:

```sql
UPDATE `User` SET `Role` = 'Admin' WHERE `Username` = 'your-username';
```

Sign in again afterwards. Manual SQL is not recorded in the audit log.

## Not revealing accounts

- Registration and resend return the same message whether or not the account exists.
- Login verifies a dummy BCrypt hash for unknown users, so response times are similar.
- Login returns the same message for an unknown user and for a wrong password.

Keep these properties when changing messages or the order of checks.

## Rate limits

Limits use a fixed one-minute window per IP address: `auth` allows 10 requests and `api` allows 100. `me` and
`logout` are excluded. Counters are kept in memory, so each API instance counts separately.

Behind a reverse proxy, every user appears to have the proxy's address until
`ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks` is set. The API then accepts
`X-Forwarded-For` and `X-Forwarded-Proto` from those addresses only, for one hop. Without this
restriction, a client could forge its address to avoid limits and falsify the audit log.
