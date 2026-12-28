# Project documentation

Each page explains how a part of Voyra works and why it was built that way.

| Page | Covers | Main commits |
| --- | --- | --- |
| [Authentication](authentication.md) | Registration, verification, login, Google, MFA, cookies, rate limits | `0daf677`, `9dcf034`, `e9f1309`, `64e6cda` |
| [My account](account.md) | Viewing and editing your own details | - |
| [Deleting an account](account-deletion.md) | Deleting, restoring, taking over organisations, permanent deletion | - |
| [Organisations](organisations.md) | Visibility, membership, permissions, discovery, logos | `e629a33`, `17a7c4d`, `3b0505f`, `ba674a8`, `e3b081d` |
| [Audit log](audit-log.md) | What is recorded, how, and how to read it | `51ca0e3`, `364cbaa`, `74d2c6c` |
| [Database](database.md) | Schema, migrations, enums, replication | `df8a520`, `1d1745e`, `004a9a5`, `3134404` |
| [Testing](testing.md) | Test accounts and automated tests | - |
| [Frontend](frontend.md) | Structure, auth state, data loading, themes | `1bc9a4d`, `cfa4281`, `5da140c`, `8123cb5` |

Small fixes, renames and formatting commits are not documented separately.
When a change alters behaviour described here, update the page in the same pull request.
