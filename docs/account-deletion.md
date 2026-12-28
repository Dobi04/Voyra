# Deleting an account

Code: `AccountDeletionService`, `AccountRestoreService`, `OwnershipTransferProcess`, `OwnershipOfferService`,
`AccountMaintenanceService`, `AccountMaintenanceJob`, `OwnershipRepository`, and `DeleteAccountPage`,
`RestoreAccountForm` and `OwnershipOffers` in the frontend.

1. The user deletes the account. It stops working at once, and the user's organisations look for new owners.
2. For 30 days the user can restore it.
3. After that, a background job deletes the personal data permanently.

| Period | Value |
| --- | --- |
| Restoring the account | 30 days |
| Answering an offer to take over an organisation of a deleted account | 7 days, but never longer than the 30 days |
| Reminder about an offer | Once, 1 day before it ends |
| Shortest offer. With less time left, nobody gets a new one | 3 days |
| Deletions of one account | 3 per hour, because each one sends emails to all members |
| Audit log | 12 months |

They are all in `AccountDeletionPolicy`. The date of the permanent deletion is stored with the account, because the user
was told that date. A change of the period applies only to later deletions. New code takes the time from `TimeProvider`.

## Deleting

`/account/delete` shows the consequences, the date and the user's organisations, and confirms the identity:

| Account | Needs |
| --- | --- |
| With a password | The password and an emailed code |
| With a password and MFA | The password and a code from the app or a recovery code |
| Without a password | A new [Google confirmation](authentication.md#accounts-without-a-password) |
| Without a password, with MFA | The Google confirmation and a code from the app or a recovery code |

- Administrators and owners who [must turn MFA on first](authentication.md#required-two-factor-authentication) can still
  delete the account. The list of members is not available to them, so Voyra decides who gets the organisations.
- `POST /api/Account/deletion` contains a choice for every organisation of the user. If one is missing, a chosen member has
  left, or an organisation would be deleted without the user knowing it, the API returns 409 and the page loads again.
- Deactivating the account and starting the transfers is one transaction. `SessionVersion` increases, and the API also
  refuses a deactivated account on every request, so it does not depend on the version alone.
- The last active administrator cannot delete the account. Administrators lock each other's rows, so two of them cannot
  leave at the same moment.
- A deactivated user is not shown or counted anywhere: in members, their number, sorting by popularity, the owner's name
  and the list of administrators without MFA. **Every new query about users must check `DeactivatedAt`.** The only exception
  is the audit log, which administrators need during the 30 days.

## Restoring

A correct login to a deleted account, with the second step when MFA is on, creates no session. It sets the `restoreToken`
cookie, and the page asks whether to restore the account. `GET /api/Auth/restore` returns the username and date, and
`POST /api/Auth/restore` restores the account and signs the user in.

- The cookie is encrypted with its own key, is sent only to `/api/Auth`, and is valid for 10 minutes. No other endpoint
  accepts it, and nothing else is accepted in its place. It contains `SessionVersion`, so it works once, and a password
  reset cancels it.
- A wrong password gets the usual answer. Registering with the same email or username also behaves as for every
  existing account. A password reset works, but does not restore the account.
- Memberships stay in the database unchanged. Whatever still exists works again after restoring.
- After 30 days the account behaves as if it did not exist, even if the job has not deleted it yet.
- Google is not connected to a deleted account. The password is still checked, and the user can connect Google later.

## Organisations of a deleted account

### Suspension

An organisation is suspended while its owner's account is deactivated. `OrganisationSuspension` is the only place with this
rule. It is not a value of `OrganisationStatus`, so nothing has to be changed back afterwards.

| While suspended | Answer |
| --- | --- |
| Members open the page and the list of members | Yes. The page says why it is suspended and until when, without the name of the old owner |
| Everyone else, including administrators who are not members | 404, and it is not in the search |
| Any change, also by Managers and administrators | 409, or the usual 403 without the right to it |
| Joining | 404 |
| A member leaves, a candidate answers an offer | Yes |

Members get an email when it starts, when it ends, and when nobody is left who could take over. The status, plan, prices
and payment status do not change.

### Who gets the offer

For each organisation the owner chooses a member or leaves the decision to Voyra, which is the default.

1. The chosen member, with any role.
2. The Managers, by how long they have been members. Other roles never get an offer by themselves.
   `OrganisationRolePolicy.SuccessorRoles` contains the roles.

One person has the offer at a time, and nobody gets two for the same deletion. The next one gets it when the
candidate declines, does not answer in time, leaves, deletes the account, or loses the role `Manager` (unless the owner chose them).
If there is no candidate, the organisation waits together with the account and is then deleted with it. The page says so before
the user confirms. A Manager who restores their own account in the meantime can still get an offer.

- Offers are on My Organisations. The email only leads there: opening a link never accepts anything.
- `POST /api/Organisation/offers/{id}/accept` makes the same change as an accepted [transfer](organisations.md#transferring-the-ownership): the old owner becomes a
  `Participant`. The limit of 2 organisations does not apply. `/decline` is final. "Not now" only closes the dialog.
- Someone else's offer returns 404, and a closed one 409. The time decides, not only the status, so an offer that
  has ended is refused even before the job closes it.
- Accepting needs [MFA](organisations.md#roles-and-mfa), otherwise it returns 409 and the offer stays open. The email and
  the page say so. The 7 days do not get longer, so afterwards the next Manager gets the offer. Declining needs no MFA.
- If the old owner returns before anyone accepts, the offer is cancelled and they stay the owner. Later they
  return as an ordinary member.

An open offer of a [transfer](organisations.md#transferring-the-ownership) ends when the owner deletes the account. It does not count as an offer for that
deletion, so the same person can get a new one.

`OwnershipOffer` stores the offers of both kinds. `PendingOrganisationId` is a computed column with a unique index, so the database also
refuses two open offers for one organisation.

## The background job

`AccountMaintenanceJob` runs at the start of the API and every 5 minutes. It ends offers of both kinds, sends reminders about them,
reminds [Managers without MFA](organisations.md#roles-and-mfa), deletes accounts whose time is up, and deletes old audit entries.

- Every item has its own transaction and is checked again after locking its rows. It is therefore safe to stop the
  job, repeat it, and run it in several instances. An error is logged with the ID, does not stop the others, and
  the item is tried again in the next run.
- `AccountMaintenance:Enabled` set to `false` turns it off, for example while examining a copy of the database. **Deleted accounts
  then stay in the database, and nobody gets reminders.** Any value other than `true` or `false` stops the API, so a typing error cannot leave the job on. In
  Docker, set `AccountMaintenance__Enabled` in `.env`.
- A reminder is marked as sent before sending, so it can be lost but not repeated. For Managers, one statement checks that
  the reminder is still due and writes `User.MfaReminderSentAt`, so of several instances only one sends it, also after a
  restart. One run sends at most 200 (`MfaPolicy.RemindersPerRun`), because the queue of emails is limited.
- `AccountMaintenanceService.SendMfaReminderAsync` is the only place that reminds Managers. Notifications in the
  application (issue 57) belong there too.

### What is deleted

- The `User` row, with memberships, notifications, codes, MFA and Google data, and offers.
- Organisations that nobody took over, with everything in them. The file of the current logo is deleted after the commit, unless
  another organisation uses it. If that fails, the log names the file, and it must be deleted manually. Logos that were
  replaced earlier [stay](organisations.md#logos).
- Events that the user owned in other organisations stay, and belong to the owner of that organisation.
- An unfinished registration with the same email. The username and email are free again.
- From the [audit log](audit-log.md#personal-data): the name, surname, username, email and IP address. The action, time and IDs stay.

Backups and the logs of the server are not cleaned. Delete them after a period that you choose. If an old backup is
restored, accounts deleted since then come back with their dates, and the job deletes them again.

### Adding data about users

A new table with a foreign key to `User` should use `Cascade`. Otherwise extend `OwnershipRepository.DeletePermanentlyAsync`.
`AccountPurgeTests` searches every text column of the database for the user's data and every foreign key for the ID. Add
an example of the new data there, or the test cannot notice it.

## Simultaneous requests

`OwnershipRepository.ExecuteWithLocksAsync` locks organisations first and then users, both by ID, as in
[Organisations](organisations.md#simultaneous-changes). After locking it checks whether more rows are needed, and starts
again if so. Creating and joining an organisation lock the user too, so an account that is being deleted cannot get a new
organisation or membership.

| At the same moment | Result |
| --- | --- |
| Accepting an offer and restoring the account | The first one wins. The account is always restored |
| Restoring and permanent deletion | The time is checked again after waiting. Only one of them happens |
| Two answers to one offer | The second one gets 409 |
| Accepting and deleting the candidate's account | Either the offer is cancelled, or the deletion returns 409, because the user now owns an organisation |

## Emails

`App:PublicUrl` is the address of the frontend, for buttons in emails. Without it, emails say what to open but have no link.
The address never comes from the request, where a client could forge it.

`EmailQueue` is only in memory and holds up to 1000 emails, so a restart or a very large organisation can lose some. The state
and all dates are in the database and visible in the application.

## Not done yet

- Notifications in the application: issue 57. The state of organisations: issue 42.
- Payments: issue 43. The offer therefore shows no price or date of the first payment.
- The privacy policy: issue 28. It must mention the 30 days, the 12 months and the backups.
