import { act, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderApp } from '../test/render.tsx';
import { setPendingUpdate } from './updates.ts';

afterEach(() => {
  setPendingUpdate(null);
});

describe('UpdatePrompt', () => {
  it('offers a reload once a new version is waiting, and applies it on request', async () => {
    const apply = vi.fn(() => Promise.resolve());
    const { user } = renderApp('/search');
    await screen.findByRole('heading', { level: 1, name: 'Find a room' });
    expect(screen.queryByText('A new version of the site is available.')).not.toBeInTheDocument();

    act(() => {
      setPendingUpdate(apply);
    });
    expect(screen.getByText('A new version of the site is available.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reload to update' }));
    expect(apply).toHaveBeenCalledOnce();
  });
});
