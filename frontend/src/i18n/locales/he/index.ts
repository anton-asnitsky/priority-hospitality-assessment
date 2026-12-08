import analytics from './analytics.json';
import auth from './auth.json';
import booking from './booking.json';
import common from './common.json';
import errors from './errors.json';
import guest from './guest.json';
import loyalty from './loyalty.json';
import preferences from './preferences.json';
import search from './search.json';

/** Hebrew strings, one lazy chunk loaded by `setLanguage('he')` (F-60). Keys mirror `../en` (checked by a test). */
export default { common, auth, errors, search, booking, guest, analytics, preferences, loyalty };
