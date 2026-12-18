import { describe, expect, it } from 'vitest';
import { apiError } from '../test/utils';
import { formatDate, formatTimestamp } from './format';
import { getErrorMessage } from './http';

describe('getErrorMessage', () => {
  it.each([
    ['the API message', { message: 'Wrong username', title: 'Bad' }, 'Wrong username'],
    ['the first validation error', { errors: { Email: [], Password: ['Too short'] }, title: 'Bad' }, 'Too short'],
    ['the title', { title: 'Bad request' }, 'Bad request'],
    ['the fallback for an empty body', undefined, 'Fallback'],
  ])('uses %s', (_, body, expected) => {
    expect(getErrorMessage(apiError(400, body), 'Fallback')).toBe(expected);
  });

  it('does not expose internal errors', () => {
    expect(getErrorMessage(new Error('stack detail'), 'Fallback')).toBe('Fallback');
  });
});

describe('date formatting', () => {
  it('formats valid dates', () => {
    expect(formatDate(new Date(2026, 8, 5))).toBe('Sep 5, 2026');
    expect(formatTimestamp(new Date(2026, 8, 5, 14, 30))).toMatch(/Sep 5, 2026.*2:30/);
  });

  it.each([null, undefined, '', 'not a date'])('shows a dash for %s', (value) => {
    expect(formatDate(value)).toBe('-');
    expect(formatTimestamp(value)).toBe('-');
  });
});
