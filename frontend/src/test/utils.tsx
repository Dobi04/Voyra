import type { ReactElement } from 'react';
import { render } from '@testing-library/react';
import { AxiosError, AxiosHeaders } from 'axios';
import type { AxiosResponse } from 'axios';
import { MemoryRouter, Outlet, Route, Routes } from 'react-router-dom';
import type { To } from 'react-router-dom';

export function signInAs(role: string) {
  localStorage.setItem('username', 'ana');
  localStorage.setItem('role', role);
}

export function apiError(status: number, data: unknown) {
  const config = { headers: new AxiosHeaders() };
  const response = { status, statusText: '', headers: {}, config, data } as AxiosResponse;
  return new AxiosError('Request failed', undefined, config, undefined, response);
}

/** Renders a page inside a router and the layout context that pages expect. */
export function renderPage(page: ReactElement, path = '/', url: To | { pathname: string; state: unknown } = path, context: object = { theme: 'light' }) {
  return render(
    <MemoryRouter initialEntries={[url]}>
      <Routes>
        <Route element={<Outlet context={context} />}>
          <Route path={path} element={page} />
          <Route path="*" element={<p>Other page</p>} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
}
