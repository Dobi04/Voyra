# My account

Code: `AccountController`, `AccountService`, and `AccountPage` with `ProfileForm` in the frontend. For Google:
`GoogleAccountController`, `GoogleAccountService`, and `GooglePage`.

`/account` shows the signed-in user's details. It is linked from the sidebar and from the username in the
header, which stays visible when the sidebar is collapsed.

| Detail | Can be changed |
| --- | --- |
| Name, surname | Yes |
| Username, password | Not yet, see issue 29 |
| Two-factor authentication | Yes, on `/account/mfa` |
| Google account | Can be connected and disconnected, on `/account/google` |
| Deleting the account | Yes, on `/account/delete`: see [Deleting an account](account-deletion.md) |
| Email | No |
| Role | Not here |

## Rules

- `GET` and `PUT /api/Account` take the user from the session. There is no user ID in the address or body, so
  nobody can open or change another account.
- `UpdateAccountDTO` contains only details that need no extra confirmation. Other fields in a request, such as
  `email` or `role`, are ignored. Sensitive details need their own endpoints.
- A session can outlive its account. The API then returns 401, and the frontend signs the user out.
- Changes are recorded in the [audit log](audit-log.md).

The "Security and sign-in" section shows whether [two-factor authentication](authentication.md#two-factor-authentication)
is on and links to its page, and does the same for [Google](authentication.md#connecting-and-disconnecting). The Google card
is hidden when Google is not configured, unless the account is already connected. It also links to deleting
the account. The card for the password is a placeholder.

`GET /api/Account` returns `hasPassword`, so the pages know whether to ask for the password or for a new Google sign-in.
The API checks it again.
