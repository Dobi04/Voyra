# Organisations

Code: `OrganisationController`, `OrganisationService`, `OrganisationRepository`.

## Two kinds of role

| Kind | Values | Meaning |
| --- | --- | --- |
| Account role (`Roles`) | `Admin`, `User` | What the account may do in the application |
| Membership role (`OrganisationMemberRole`) | `Owner`, `Participant`, `Driver` | The person's place in one organisation |

Every signed-in user may create organisations, and manages only those they own. Signing in requires a verified
email, so creating does not check it again.
`Driver` exists in the model, but no endpoint assigns it yet.

## Who can do what

| Action | Organisation owner | Admin | Member | Others |
| --- | --- | --- | --- | --- |
| See a public, active organisation | Yes | Yes | Yes | Yes |
| See a private organisation | Yes | Members only | Yes | No (404) |
| See an inactive organisation | Yes | No (409) | No (409) | Private: 404, public: 409 |
| Edit, delete, remove members, transfer | Yes | Yes | No (403) | No (403) |
| Leave | No (409) | If a member | Yes | No (404) |

A hidden private organisation returns 404, so its existence is not revealed.

## Rules

- **Creating:** the creator becomes the owner and is also added as a member. The organisation is active immediately.
- **Limit:** a user who already owns 2 organisations cannot create another (409). The number is
  `OrganisationService.MaxOwnedOrganisations`. Admins have no limit. Accounts that own more keep them.
- **Plans:** `Paid` needs a monthly or yearly price above zero. `Free` must not have prices.
- **Joining:** only public, active organisations. A free plan gives the payment status `Free`, and a
  paid one gives `PendingPayment`. Payments are not implemented, so that status never changes.
- **Transferring:** the new owner must already be a member. The limit does not apply, so a transfer can put someone
  above it. The previous owner becomes a `Participant`.
- **Deleting:** removes the row with its memberships, events and notifications.
- Creating locks the user's row (`SELECT ... FOR UPDATE`) before counting, in the same transaction as the insert.
  Without the lock, simultaneous requests would all count the same number and exceed the limit.
- A unique index on organisation and member prevents double joins, even for simultaneous requests.

## Discovery

`GET /api/Organisation` searches by name and type. `GET /api/Organisation/top` sorts by member
count, or by distance when `latitude` and `longitude` are given. Both return only public, active
organisations.

List queries project straight to DTOs, and distance is calculated in MySQL with the Haversine
formula. Earlier code loaded organisations with all their members into memory.

## Logos

`POST /api/Organisation/logo` saves the file and returns a URL, which is then sent when creating
or updating an organisation.

- Every signed-in user may upload. Each account, including admins, has 10 attempts per hour, and failed ones count.
  After that the API returns 429 with a message. The hour is a fixed window that starts with the first attempt.
- The counters are in memory: they are lost on restart, and each API instance counts separately.
- Files may be up to 2 MB. PNG, JPEG and WebP are recognised by their first bytes, not by name.
- The server generates the file name, and files are served with `X-Content-Type-Options: nosniff`.
- Organisations accept only URLs that start with `/api/uploads/logos/`.

Files are stored on the API's disk (`Uploads:Path`), so that folder needs persistent storage and
backups. Several API instances would need shared storage through another `ILogoStorage`. Logos that
are uploaded but never used, or later replaced, are not deleted.
