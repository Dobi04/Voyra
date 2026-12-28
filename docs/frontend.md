# Frontend

Code: `frontend/src`. The visual design rules are in `copilot-instructions.md`.

## Structure

`App.tsx` defines the routes. `MainLayout` renders the header, sidebar and authentication dialog, and
passes `theme` and `openAuth` to pages through the router's outlet context.

| Route | Access |
| --- | --- |
| `/`, `/organisations`, `/organisations/:id`, `/auth/google`, `/account/deleted` | Everyone |
| `/my-organisations`, `/joined-organisations`, `/payments`, `/account`, `/account/mfa`, `/account/google`, `/account/delete` | Signed in |
| `/admin`, `/admin/mfa` | Admin |

`/organisations/:id/workspace` is an old address that redirects to `/organisations/:id`.

`ProtectedRoute.tsx` enforces access and `navigation.ts` decides which links are shown. Change
them together. They only improve the interface: the API enforces permissions.

`/auth/google` is where users land after Google. It asks the API what to do next: see
[Authentication](authentication.md#sign-in-with-google).

`/account/deleted` is public, because [deleting the account](account-deletion.md) signs the user out. `/account/delete` keeps the chosen
members in `sessionStorage` while the user confirms with Google.

`/payments` is a placeholder, because payments are not implemented yet.

## Authentication state

The session is an `HttpOnly` cookie that scripts cannot read. `localStorage` holds only `username`
and `role`, for display.

1. On load, `App.tsx` calls `/api/Auth/me` and corrects `localStorage`, for example after expiry.
2. Any 401 response clears the stored values, in `api/client.ts`.
3. Code that changes the values dispatches `auth:changed`, and `useAuth` then refreshes. The
   browser's `storage` event keeps other tabs in sync.

An API endpoint should therefore return 403, not 401, when a signed-in user lacks permission.

`useAuth` accepts only the roles `User` and `Admin`. A browser may still store the removed `Owner` role, which counts
as signed out until `/api/Auth/me` answers and corrects the stored values.

## Dialogs

`Dialog` closes with Escape, keeps the focus inside and cannot be closed while `isBusy`. `ConfirmDialog` builds on it
for actions that are hard to undo: it runs the request and shows why it failed.

## Loading data

- `usePagedQuery` is for lists paged by the API. It debounces filters by 300 ms and ignores responses
  that arrive after a newer request. Pass a stable `loader`, or it will reload on every render.
- `useClientPagedList` is for complete lists that are paged in the browser.

## Development proxy

Vite forwards `/api` to `https://localhost:7084`, so the browser sees one origin and the `Strict`
cookie works. Leave `VITE_API_BASE_URL` empty locally.

## Themes

`useTheme` starts with the system preference and then remembers the user's choice. Brand colours are
Tailwind tokens in `index.css`, and shared light and dark classes are in `lib/themeClasses.ts`.
