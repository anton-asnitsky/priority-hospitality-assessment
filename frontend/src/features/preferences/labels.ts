import { i18n } from '../../i18n/index.ts';
import type preferences from '../../i18n/locales/en/preferences.json';

type Strings = typeof preferences;
type Group = 'floors' | 'beds' | 'dietaryCodes';

const SAFE_CODE = /^[A-Za-z]{1,32}$/;

/**
 * Label of a preference code. The contract says clients must tolerate new values: an unknown code gets the generic
 * "Other" label (T-27: no server text and no i18next key separators reach `t`).
 */
export function preferenceLabel(group: Group, code: string): string {
  if (!SAFE_CODE.test(code) || !i18n.exists(`${group}.${code}`, { ns: 'preferences' })) {
    return i18n.t('other', { ns: 'preferences' });
  }
  // Checked above: only an existing key of the group is translated.
  switch (group) {
    case 'floors':
      return i18n.t(`floors.${code as keyof Strings['floors']}`, { ns: 'preferences' });
    case 'beds':
      return i18n.t(`beds.${code as keyof Strings['beds']}`, { ns: 'preferences' });
    case 'dietaryCodes':
      return i18n.t(`dietaryCodes.${code as keyof Strings['dietaryCodes']}`, { ns: 'preferences' });
  }
}
