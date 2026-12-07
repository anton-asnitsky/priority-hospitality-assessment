import { describe, expect, it } from 'vitest';
import { safeReturnTo } from './session.ts';

describe('safeReturnTo', () => {
  it.each([
    ['/booking/123?tab=1', '/booking/123?tab=1'],
    ['/guest/abc', '/guest/abc'],
    [null, '/search'],
    ['', '/search'],
    ['https://evil.example', '/search'],
    ['//evil.example/path', '/search'],
    ['/\\evil.example', '/search'],
    ['javascript:alert(1)', '/search'],
    ['/login?returnTo=/x', '/search'],
    ['/\t/evil.example', '/search'],
    ['/\n/evil.example', '/search'],
  ])('%s -> %s', (value, expected) => {
    expect(safeReturnTo(value)).toBe(expected);
  });
});
