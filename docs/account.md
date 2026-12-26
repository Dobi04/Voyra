# My account

Code: `AccountController`, `AccountService`, and `AccountPage` with `ProfileForm` in the frontend.

`/account` shows the signed-in user's details. It is linked from the sidebar and from the username in the
header, which stays visible when the sidebar is collapsed.

| Detail | Can be changed |
| --- | --- |
| Name, surname | Yes |
| Username, password | Not yet, see issue 29 |
| Two-factor authentication | Yes, on `/account/mfa` |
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
is on and links to its page. The other cards are placeholders for the password, Google and account deletion.
