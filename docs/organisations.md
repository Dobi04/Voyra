# Organisations

Code: `OrganisationController`, `OrganisationService`, `OrganisationRepository`, and `OrganisationDetailsPage` with
`features/organisations` in the frontend. What each role may do is in `OrganisationRolePolicy`.

## Two kinds of role

| Kind | Values | Meaning |
| --- | --- | --- |
| Account role (`Roles`) | `Admin`, `User` | What the account may do in the application |
| Membership role (`OrganisationMemberRole`) | `Owner`, `Manager`, `Organiser`, `Guide`, `Driver`, `Participant` | The person's place in one organisation |

Every signed-in user with [MFA](#roles-and-mfa) may create organisations, and manages only those they own. Signing in
requires a verified email, so creating does not check it again.
A role applies only in that organisation. Each member has one role there, and can have another one elsewhere.

## Who can do what

| Action | Owner | Manager with MFA | Every other member | Admin | Others |
| --- | --- | --- | --- | --- | --- |
| See a public, active organisation | Yes | Yes | Yes | Yes | Yes |
| See a private organisation | Yes | Yes | Yes | Members only | No (404) |
| See an inactive organisation | Yes | No (409) | No (409) | No (409) | Private: 404, public: 409 |
| See the list of members | Yes | Yes | Yes | Members only | Public: 403, private: 404 |
| Edit the name, logo, description, type and location | Yes | Yes, if active | No (403) | Yes | No (403) |
| Change the visibility, plan and prices | Yes | No (403) | No (403) | Yes | No (403) |
| Remove members | Yes | Not the owner (409) or managers (403) | No (403) | Yes | No (403) |
| Assign roles | Yes | No (403) | No (403) | No (403) | Public: 403, private: 404 |
| Delete | Yes | No (403) | No (403) | Yes | No (403) |
| [Offer the ownership](#transferring-the-ownership) | Yes | No (403) | No (403) | No (403) | No (403) |
| Leave | No (409) | Yes | Yes | If a member | No (404) |

`Organiser`, `Guide` and `Driver` have the same rights as `Participant` for now. A Manager without two-factor
authentication (MFA) has them too. Owners and administrators without MFA [cannot use the application at
all](authentication.md#required-two-factor-authentication), so the table assumes that they have it.

Opening a hidden private organisation or its list of members returns 404, as if it did not exist.

While the owner's account is deleted, the organisation is suspended. Nobody can change it, and only its members see it: see
[Suspension](account-deletion.md#suspension).

Admins have no special access to what belongs to other people: they see a private organisation and the list of
members only as members. The API lets them edit and delete any organisation, but the page offers them nothing extra.
They assign roles and offer the ownership only in organisations they own.

## Roles and rights

`OrganisationRolePolicy` is the only place that says, for each role: a short description, whether it needs MFA, the
allowed actions, whether they work in an inactive organisation, and which roles it may assign and remove. `OrganisationService.EnsureCanAsync` asks it for an action, so
no other code compares role names, except for `Owner`, which only an accepted offer changes. A role that is missing there has no rights and needs MFA.

- **Assigning:** `PUT /api/Organisation/{id}/members/{memberId}/role` with `{ "role": "Guide" }`. Only names from the
  list are accepted (400). `Owner` is refused (400), because it changes only by transferring the ownership. Changing
  your own role returns 409. `GET /api/Organisation/{id}/assignable-roles` gives the dialog its roles and descriptions.
- **The member is told by email**, and `OrganisationRoleChanged` goes to the [audit log](audit-log.md). Choosing the
  current role again does neither.
- **Limit:** 30 requests per hour and account, then 429, because every change sends an email. The counter works
  like the one for [logos](#logos).
- **PUT replaces every field**, so a Manager also sends the visibility, plan and prices. The API compares them with the
  current ones and refuses a difference. This also protects a change that the owner made in the meantime.
- **Only the owner changes the visibility:** a public organisation lets anyone join and see its members.

### Roles and MFA

`MfaRequirement` in `OrganisationRolePolicy` says what happens to a role without MFA:

| Value | Roles | Without MFA |
| --- | --- | --- |
| `ForApplication` | Owner | The whole application is [blocked](authentication.md#required-two-factor-authentication) until MFA is on |
| `ForRights` | Manager | The rights of a participant, with reminders |
| `None` | Organiser, Guide, Driver, Participant | Nothing changes |

**Nobody becomes an owner without MFA**, because that would block them at once. The API returns 409, and nothing changes:

- Creating an organisation. The page offers the setup instead of the form.
- Accepting an offer, of a [transfer](#transferring-the-ownership) or after a [deleted account](account-deletion.md#who-gets-the-offer).
  It stays open, and can be declined without MFA.

These checks run while the row of the user is locked, so turning MFA off at the same moment cannot get past them.

**Managers:**

- The role can be given to someone without MFA. Until they turn it on, they have the rights of a participant. Their rights
  start working immediately after it.
- Every place that shows such an organisation has a reminder with a link to the setup: Home, Organisations, Joined
  Organisations, the page of the organisation and an offer to take it over. It cannot be closed. `isWaitingForMfa` in the lists marks only the
  requester's own role.
- An email reminds them every 7 days: one email per person, however many organisations there are. It stops when MFA is on,
  when they are no longer a Manager anywhere, and while the account is deleted. The email about the new role counts as the first
  one. `AccountMaintenanceJob` sends it: see [the background job](account-deletion.md#the-background-job).
- The role and the MFA state are read from the database for every request, so a change does not need a new sign-in.
- While someone is an owner or a Manager in any organisation, MFA cannot be turned off. Replacing the app and creating
  new recovery codes work. This is the same for accounts without a password.
- `isWaitingForMfa` in the list of members is sent only to the owner and to that Manager. For others it is left out,
  because it says whose account is less protected.

### Simultaneous changes

Editing, assigning, removing, leaving, transferring and deleting first lock the row of the organisation
(`ExecuteWithOrganisationLockAsync`), so each one checks the roles that the previous one left. Without it, a role change
that arrives during a transfer could take the role `Owner` from the new owner.

Assigning also locks the row of the member, and turning MFA off locks the same row before checking whether a role needs
it. The organisation is always locked before the user, so two requests cannot wait for each other.

### Adding a role

1. Add the value **at the end** of `OrganisationMemberRole`. Names are stored in the database (up to 20 characters),
   so it needs no migration, but an existing name must not change.
2. Add it to `OrganisationRolePolicy.Rules`: description, MFA decision and actions. Describe only what already works.
   Add it to `EveryoneButOwner`, so the owner can assign and remove it, and decide whether a Manager may remove it.
3. Add the same rights to `OrganisationRole` and `features/organisations/permissions.ts` in the frontend. TypeScript
   reports a role without them. The dialog needs no change.
4. Add an account to `DevelopmentDataSeeder` and to [Testing](testing.md#test-accounts).
5. Update the expected rights in `OrganisationRolePolicyTests` and `OrganisationServiceTests`, and the tables here. The
   tests fail when a role has no rules, description or MFA decision, when nobody can assign it, or when it has no
   account.

For a new action, add it to `OrganisationAction`, give it to the roles that need it, and call `EnsureCanAsync`. The owner
gets it automatically, and so do administrators, unless it is excluded in `Administrator`.

An older version of the API cannot read a role that it does not know. Before going back to one, give those members
the role `Participant`.

## The page

`/organisations/:id` is the only page of an organisation. The old `/organisations/:id/workspace` redirects to it.
`myRole` in the response of `GET /api/Organisation/{id}` says what to show. It is `null` for people who are not members.

| Part | Visitor or not a member | Member | Manager with MFA | Owner |
| --- | --- | --- | --- | --- |
| Header with the number of members | With "Log in to join" or "Join" | Yes | With "Edit organisation" | With "Edit organisation" |
| Description, plan, owner | Yes | Yes | Yes | Yes |
| Members | No | Yes | With "Remove", except for the owner and managers | With "Change role" and "Remove" |
| Bottom of the page | Nothing | Leave | Leave | Offer the ownership or withdraw the offer, delete, and why the owner cannot leave |

A Manager without MFA sees the page of a member, with the reminder. In a suspended organisation everyone sees the
page of a member, with the reason and the date.

- `features/organisations/permissions.ts` is the only place in the frontend that maps a role to actions. It only
  affects the display: the API decides. A role it does not know gets the rights of a participant.
- Each part is its own component, so a new one, such as a subscription, is added to `OrganisationDetailsPage`.
- `OrganisationForm` is shared by creating and editing. It keeps the location, which it does not show, because `PUT`
  replaces every field. For a Manager it also hides the visibility, plan and prices, and sends them unchanged.
- Removing, leaving, transferring and deleting ask first. Deleting also asks for the name of the organisation. That
  is only a check in the browser.

## Members

`GET /api/Organisation/{id}/members?page=1&pageSize=10` returns the owner first, then the others by the date they
joined. A page has up to 100 members. Each one has `memberId` (the user's id, used for removing and transferring),
`username`, `role` and `joinedAt`, and sometimes [`isWaitingForMfa`](#roles-and-mfa). **Never add the email, name or surname:** every member can read this list.

## Rules

- **Creating:** needs [MFA](#roles-and-mfa). The creator becomes the owner and is also added as a member. The organisation is
  active immediately.
- **Limit:** a user who already owns 2 organisations cannot create another (409). The number is
  `OrganisationService.MaxOwnedOrganisations`. Admins have no limit. Accounts that own more keep them.
- **Plans:** `Paid` needs a monthly or yearly price above zero. `Free` must not have prices.
- **Joining:** only public, active organisations. A free plan gives the payment status `Free`, and a
  paid one gives `PendingPayment`. Payments are not implemented, so that status never changes, not even when the
  owner switches the organisation to `Free`.
- **Transferring:** only by an offer that a member accepts: see [Transferring the ownership](#transferring-the-ownership).
- **Deleting:** removes the row with its memberships, events and notifications.
- Creating locks the user's row (`SELECT ... FOR UPDATE`) before counting, in the same transaction as the insert.
  Without the lock, simultaneous requests would all count the same number and exceed the limit.
- A unique index on organisation and member prevents double joins, even for simultaneous requests.

## Transferring the ownership

Nobody becomes an owner without agreeing to it. The owner offers the organisation to a member, and stays the owner until
that member accepts.

1. `POST /api/Organisation/{id}/promote/{memberId}` makes the offer. Any member can get it, with any role. A deleted
   account is refused like someone who is not a member.
2. The member sees it on My Organisations and gets an email, with a reminder one day before the end. Both say that the
   owner is responsible for the costs, and can offer the organisation to someone else, who must accept it too.
3. The member accepts (`POST /api/Organisation/offers/{id}/accept`) or declines (`/decline`), or the owner withdraws the
   offer (`/withdraw`). `pendingTransfer` in the details of the organisation shows the open offer, only to the owner.

| What happens | Result |
| --- | --- |
| Accepted | The member becomes the owner, and the previous owner a `Participant`. The limit of 2 does not apply |
| Declined, withdrawn, or 7 days without an answer | Nothing changes. Managers get no offer |
| The candidate leaves, is removed or deletes the account | The offer ends |
| The candidate gets another role | The offer stays |
| The owner deletes the account | The offer ends, and the rules of a [deleted account](account-deletion.md#who-gets-the-offer) apply. The owner can choose the same person there |
| The organisation is deleted | The offer is deleted with it, and the candidate is told |

- Both people get an email about the result. It does not say why a candidate can no longer accept.
- Accepting needs [MFA](#roles-and-mfa). The owner is not told whether the member has it.
- An organisation has one open offer at a time, and at most 3 offers in 24 hours, because each one sends emails. More
  return 409. The limits are in `OwnershipTransferPolicy`.
- Administrators cannot do this in organisations of other people.
- The offers are in the same table as those after a deleted account. `OwnershipOffer.Kind` says which rules apply:
  `Transfer` never suspends the organisation and never goes to the next candidate. `OwnershipTransferProcess` has the
  steps of both, and [the background job](account-deletion.md#the-background-job) closes the expired ones.
- Answers, withdrawing and deleting an account lock the organisation first, so only one of them succeeds.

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
are uploaded but never used, later replaced, or left by an organisation that its owner deleted, are not deleted. Only the
permanent [deletion of an account](account-deletion.md#what-is-deleted) deletes the logos of its organisations.
