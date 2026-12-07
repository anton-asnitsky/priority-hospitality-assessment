import { zodResolver } from '@hookform/resolvers/zod';
import { Button } from 'antd';
import { useEffect } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import {
  MAX_MONTHS_AHEAD,
  MAX_NIGHTS,
  lastCheckIn,
  stayDatesSchema,
  type StayDates,
} from '../../shared/forms/stayDates.ts';
import { codeMessage } from '../../shared/lib/errors.ts';
import { addDays, isIsoDate } from '../../shared/lib/hotelTime.ts';
import { DateField } from '../../shared/ui/DateField.tsx';
import styles from './SearchPage.module.css';

interface SearchFormProps {
  /** The hotel's today (D-09). */
  readonly today: string;
  /** Dates from the URL, or null for a fresh search. */
  readonly initial: StayDates | null;
  /** Error codes per field from the API's 400 (`errorCodes`), merged into the form. */
  readonly serverErrors: Readonly<Record<string, string>>;
  readonly searching: boolean;
  readonly onSearch: (dates: StayDates) => void;
}

/** Stay dates with the API's rules (R-24): inline messages, submit disabled while invalid. */
export function SearchForm({ today, initial, serverErrors, searching, onSearch }: SearchFormProps) {
  const { t } = useTranslation();
  // Built on every render so the messages follow the current language; the resolver always uses the latest one.
  const schema = stayDatesSchema(today);
  const {
    register,
    control,
    handleSubmit,
    trigger,
    setError,
    formState: { errors, isValid },
  } = useForm<StayDates>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: initial ?? { checkIn: today, checkOut: addDays(today, 1) },
  });

  // Dates from a shared link are checked straight away, so a stale link explains itself instead of searching.
  useEffect(() => {
    if (initial) void trigger();
  }, [initial, trigger]);

  useEffect(() => {
    for (const [field, code] of Object.entries(serverErrors)) {
      if (field === 'checkIn' || field === 'checkOut') setError(field, { type: 'server', message: codeMessage(code) });
    }
  }, [serverErrors, setError]);

  const checkIn = useWatch({ control, name: 'checkIn' });
  const checkOutMin = isIsoDate(checkIn) ? addDays(checkIn, 1) : addDays(today, 1);
  const checkOutMax = isIsoDate(checkIn) ? addDays(checkIn, MAX_NIGHTS) : undefined;

  return (
    <form
      className={styles.form}
      noValidate
      aria-label={t('pages.search')}
      onSubmit={(event) =>
        void handleSubmit((values) => {
          onSearch(values);
        })(event)
      }
    >
      <DateField
        id="search-checkin"
        label={t('stayDates.checkIn')}
        hint={t('stayDates.checkInHint', { months: MAX_MONTHS_AHEAD })}
        error={errors.checkIn?.message}
        min={today}
        max={lastCheckIn(today)}
        registration={register('checkIn', { deps: ['checkOut'] })}
      />
      <DateField
        id="search-checkout"
        label={t('stayDates.checkOut')}
        hint={t('stayDates.checkOutHint', { nights: MAX_NIGHTS })}
        error={errors.checkOut?.message}
        min={checkOutMin}
        max={checkOutMax}
        registration={register('checkOut')}
      />
      <Button type="primary" htmlType="submit" disabled={!isValid} loading={searching} className={styles.submit}>
        {t('submit', { ns: 'search' })}
      </Button>
    </form>
  );
}
