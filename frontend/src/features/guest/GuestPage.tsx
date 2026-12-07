import { useTranslation } from 'react-i18next';

/** Route placeholder from F-20; the page itself arrives with its own feature (see the copy below). */
export function GuestPage() {
  const { t } = useTranslation();
  return (
    <>
      <h1>{t('pages.guest')}</h1>
      <p>{t('placeholder.guest')}</p>
    </>
  );
}
