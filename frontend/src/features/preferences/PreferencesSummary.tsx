import { useTranslation } from 'react-i18next';
import { i18n } from '../../i18n/index.ts';
import type { GuestPreferences } from '../../api/generated/model/index.ts';
import { formatInstant, roomTypeLabel } from '../../shared/lib/format.ts';
import { preferenceLabel } from './labels.ts';
import styles from './Preferences.module.css';
import { isEmptyPreferences } from './usePreferences.ts';

/** F-70: the preferences as a read-only list (Staff and Admins, and the booking page). */
export function PreferencesSummary({ preferences }: { readonly preferences: GuestPreferences }) {
  const { t } = useTranslation('preferences');
  if (isEmptyPreferences(preferences)) return <p className={styles.intro}>{t('none')}</p>;

  const none = t('noPreference');
  return (
    <dl className={styles.details}>
      <dt>{t('fields.roomType')}</dt>
      <dd>{preferences.roomType ? roomTypeLabel(preferences.roomType) : none}</dd>
      <dt>{t('fields.floor')}</dt>
      <dd>{preferences.floor ? preferenceLabel('floors', preferences.floor) : none}</dd>
      <dt>{t('fields.bedType')}</dt>
      <dd>{preferences.bedType ? preferenceLabel('beds', preferences.bedType) : none}</dd>
      <dt>{t('fields.dietary')}</dt>
      <dd>
        {preferences.dietaryRestrictions.length > 0
          ? new Intl.ListFormat(i18n.language, { type: 'conjunction' }).format(
              preferences.dietaryRestrictions.map((code) => preferenceLabel('dietaryCodes', code)),
            )
          : none}
      </dd>
      {preferences.updatedAt && (
        <>
          <dt>{t('fields.updated')}</dt>
          <dd>{formatInstant(preferences.updatedAt)}</dd>
        </>
      )}
    </dl>
  );
}
