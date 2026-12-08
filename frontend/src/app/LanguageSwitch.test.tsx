import { screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { LANGUAGE_STORAGE_KEY, setLanguage } from '../i18n/index.ts';
import { renderApp } from '../test/render.tsx';

describe('language switch', () => {
  afterEach(async () => {
    window.localStorage.clear();
    await setLanguage('en', { remember: false });
  });

  it('turns the whole app to Hebrew right to left, AntD included, and back', async () => {
    const { user, container } = renderApp('/search');
    expect(await screen.findByRole('heading', { level: 1, name: 'Find a room' })).toBeInTheDocument();

    const toHebrew = screen.getByRole('button', { name: 'עברית' });
    expect(toHebrew).toHaveAttribute('lang', 'he');
    await user.click(toHebrew);

    expect(await screen.findByRole('heading', { level: 1, name: 'חיפוש חדר' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'חיפוש חדרים פנויים' })).toBeInTheDocument();
    expect(screen.getByLabelText('צ׳ק-אין')).toBeInTheDocument();
    expect(document.documentElement).toHaveAttribute('dir', 'rtl');
    expect(document.documentElement).toHaveAttribute('lang', 'he');
    // AntD renders its right-to-left variants under ConfigProvider direction="rtl".
    await waitFor(() => {
      expect(container.querySelector('.ant-btn-rtl')).not.toBeNull();
    });
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('he');

    const toEnglish = await screen.findByRole('button', { name: 'English' });
    expect(toEnglish).toHaveAttribute('lang', 'en');
    await user.click(toEnglish);

    expect(await screen.findByRole('heading', { level: 1, name: 'Find a room' })).toBeInTheDocument();
    expect(document.documentElement).toHaveAttribute('dir', 'ltr');
    expect(container.querySelector('.ant-btn-rtl')).toBeNull();
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('en');
  });

  it('shows Hebrew validation messages', async () => {
    await setLanguage('he', { remember: false });
    const { user } = renderApp('/search');

    await user.clear(await screen.findByLabelText('צ׳ק-אין'));
    await user.click(screen.getByRole('button', { name: 'חיפוש חדרים פנויים' }));

    expect(await screen.findByText('יש לבחור תאריך צ׳ק-אין.')).toBeInTheDocument();
  });

  it('turns a validation message already shown into the new language', async () => {
    const { user } = renderApp('/search');

    await user.clear(await screen.findByLabelText('Check-in'));
    await user.click(screen.getByRole('button', { name: 'Search availability' }));
    expect(await screen.findByText('Choose a check-in date.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'עברית' }));

    expect(await screen.findByText('יש לבחור תאריך צ׳ק-אין.')).toBeInTheDocument();
    expect(screen.queryByText('Choose a check-in date.')).toBeNull();
  });
});
