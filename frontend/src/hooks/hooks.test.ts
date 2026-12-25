import { act, renderHook, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { apiClient } from '../api/client';
import { apiError, signInAs } from '../test/utils';
import { useAuth } from './useAuth';
import { useClientPagedList } from './useClientPagedList';
import { useDebouncedValue } from './useDebouncedValue';
import { usePagedQuery } from './usePagedQuery';
import { useSidebar } from './useSidebar';
import { useTheme } from './useTheme';

describe('useAuth', () => {
  it('follows auth:changed events', () => {
    const { result } = renderHook(() => useAuth());
    expect(result.current.isLogedIn).toBe(false);

    act(() => {
      signInAs('Admin');
      window.dispatchEvent(new Event('auth:changed'));
    });

    expect(result.current).toMatchObject({ isLogedIn: true, username: 'ana', role: 'Admin' });
  });

  it('treats the removed Owner role as signed out', () => {
    signInAs('Owner');
    expect(renderHook(() => useAuth()).result.current).toMatchObject({ isLogedIn: false, username: '' });
  });

  it('logs out locally even when the request fails', async () => {
    signInAs('Admin');
    vi.spyOn(apiClient, 'post').mockRejectedValue(new Error('offline'));
    const { result } = renderHook(() => useAuth());

    await act(() => result.current.logout());

    expect(result.current.isLogedIn).toBe(false);
    expect(localStorage.getItem('role')).toBeNull();
  });
});

it('useClientPagedList slices items and returns to page one for new data', () => {
  const first = [1, 2, 3, 4, 5];
  const { result, rerender } = renderHook(({ items }) => useClientPagedList(items, 2), { initialProps: { items: first } });
  expect(result.current).toMatchObject({ items: [1, 2], totalPages: 3 });

  act(() => result.current.setPage(3));
  expect(result.current.items).toEqual([5]);

  rerender({ items: [] });
  expect(result.current).toMatchObject({ page: 1, totalPages: 0, items: [] });
});

it('useDebouncedValue waits for the value to settle', () => {
  vi.useFakeTimers();
  try {
    const { result, rerender } = renderHook(({ value }) => useDebouncedValue(value, 300), { initialProps: { value: 'a' } });
    rerender({ value: 'ab' });
    act(() => { vi.advanceTimersByTime(200); });
    rerender({ value: 'abc' });
    act(() => { vi.advanceTimersByTime(299); });
    expect(result.current).toBe('a');
    act(() => { vi.advanceTimersByTime(1); });
    expect(result.current).toBe('abc');
  } finally {
    vi.useRealTimers();
  }
});

describe('usePagedQuery', () => {
  const filters = { search: '' };

  it('ignores a slow response for an earlier page', async () => {
    const resolvers: Array<(name: string) => void> = [];
    const loader = vi.fn(() => new Promise<{ items: string[]; totalCount: number; totalPages: number; page: number; pageSize: number }>((resolve) => {
      resolvers.push((name) => resolve({ items: [name], totalCount: 2, totalPages: 2, page: 1, pageSize: 1 }));
    }));
    const { result } = renderHook(() => usePagedQuery(filters, 1, loader));
    act(() => result.current.setPage(2));
    await waitFor(() => expect(resolvers).toHaveLength(2));

    await act(async () => resolvers[1]('second'));
    await act(async () => resolvers[0]('first'));

    expect(result.current).toMatchObject({ items: ['second'], isLoading: false });
  });

  it('reports errors and can reload', async () => {
    const loader = vi.fn()
      .mockRejectedValueOnce(apiError(500, { message: 'Server down' }))
      .mockResolvedValue({ items: ['ok'], totalCount: 1, totalPages: 1 });
    const { result } = renderHook(() => usePagedQuery(filters, 10, loader));
    await waitFor(() => expect(result.current.error).toBe('Server down'));

    act(() => result.current.reload());

    await waitFor(() => expect(result.current.items).toEqual(['ok']));
    expect(result.current.error).toBeNull();
  });
});

it('useTheme uses the system preference first, then the saved choice', () => {
  vi.stubGlobal('matchMedia', () => ({ matches: true }));
  const { result, unmount } = renderHook(() => useTheme());
  expect(result.current.theme).toBe('dark');

  act(() => result.current.toggleTheme());
  unmount();

  expect(renderHook(() => useTheme()).result.current.theme).toBe('light');
  vi.unstubAllGlobals();
});

it('useSidebar remembers the collapsed state', () => {
  const { result, unmount } = renderHook(() => useSidebar());
  act(() => result.current.toggleCollapsed());
  unmount();
  expect(renderHook(() => useSidebar()).result.current.isCollapsed).toBe(true);
});
