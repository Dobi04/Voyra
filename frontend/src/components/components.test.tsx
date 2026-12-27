import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { getVisibleNavItems } from '../layouts/sidebar/navigation';
import { signInAs } from '../test/utils';
import LogoDropzone from './LogoDropzone';
import { Pagination } from './Pagination';
import { RequireAdmin, RequireAuth } from './ProtectedRoute';

describe('route guards', () => {
  it.each([
    ['nobody', [false, false]],
    ['User', [true, false]],
    ['Admin', [true, true]],
    ['Owner', [false, false]], // Removed role, still stored in some browsers.
  ])('%s', (role, allowed) => {
    if (role !== 'nobody') signInAs(role);

    [RequireAuth, RequireAdmin].forEach((Guard, index) => {
      const { unmount } = render(
        <MemoryRouter initialEntries={['/secret']}>
          <Routes>
            <Route path="/" element={<p>Home</p>} />
            <Route element={<Guard />}><Route path="/secret" element={<p>Secret</p>} /></Route>
          </Routes>
        </MemoryRouter>,
      );
      expect(screen.getByText(allowed[index] ? 'Secret' : 'Home')).toBeInTheDocument();
      unmount();
    });
  });
});

it('navigation shows only the pages a role can open', () => {
  const paths = (loggedIn: boolean, role: string) => getVisibleNavItems(loggedIn, role).map((item) => item.to);

  expect(paths(false, 'Admin')).toEqual(['/']);
  expect(paths(true, 'User')).toContain('/my-organisations');
  expect(paths(true, 'User')).not.toContain('/admin');
  expect(paths(true, 'Admin')).toContain('/admin');
});

describe('Pagination', () => {
  it('moves between pages', async () => {
    const onPageChange = vi.fn();
    render(<Pagination isDark={false} page={2} totalPages={3} totalCount={25} onPageChange={onPageChange} />);

    await userEvent.click(screen.getByRole('button', { name: 'Previous' }));
    await userEvent.click(screen.getByRole('button', { name: 'Next' }));

    expect(onPageChange.mock.calls).toEqual([[1], [3]]);
  });

  it('disables both buttons when there are no results', () => {
    render(<Pagination isDark page={1} totalPages={0} totalCount={0} onPageChange={vi.fn()} />);
    screen.getAllByRole('button').forEach((button) => expect(button).toBeDisabled());
  });
});

describe('LogoDropzone', () => {
  const drop = (file: File) => {
    const onChange = vi.fn();
    render(<LogoDropzone isDark={false} file={null} onChange={onChange} />);
    fireEvent.drop(screen.getByRole('button'), { dataTransfer: { files: [file] } });
    return onChange;
  };

  it('shows the saved logo and removes it with the keyboard', async () => {
    const onChange = vi.fn();
    render(<LogoDropzone isDark={false} file={null} currentUrl="/api/uploads/logos/a.png" onChange={onChange} />);
    expect(screen.getByAltText('Logo preview')).toHaveAttribute('src', '/api/uploads/logos/a.png');

    screen.getByRole('button', { name: 'Remove' }).focus();
    await userEvent.keyboard('{Enter}');
    expect(onChange).toHaveBeenCalledWith(null);
  });

  it('accepts an image', () => {
    const file = new File(['x'], 'logo.png', { type: 'image/png' });
    expect(drop(file)).toHaveBeenCalledWith(file);
  });

  it.each([
    [new File(['x'], 'logo.svg', { type: 'image/svg+xml' }), /Only PNG/],
    [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', { type: 'image/png' }), /2 MB or smaller/],
  ])('rejects an unsuitable file', (file, message) => {
    expect(drop(file)).not.toHaveBeenCalled();
    expect(screen.getByText(message)).toBeInTheDocument();
  });
});
