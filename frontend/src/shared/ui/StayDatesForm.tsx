import { zodResolver } from '@hookform/resolvers/zod';
import { Button } from 'antd';
import { useEffect } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { MAX_MONTHS_AHEAD, MAX_NIGHTS, lastCheckIn, stayDatesSchema, type StayDates } from '../forms/stayDates.ts';
import { codeMessage } from '../lib/errors.ts';
import { addDays, isIsoDate } from '../lib/hotelTime.ts';
import { DateField } from './DateField.tsx';
import styles from './StayDatesForm.module.css';
import { useRevalidateOnLanguageChange } from '../forms/useRevalidateOnLanguageChange.ts';

interface StayDatesFormProps {
  /** Prefix for the input ids, unique on the page. */
  readonly idPrefix: string;
  readonly ariaLabel: string;
  /** The hotel's today (D-09). */
  readonly today: string;
  /** Starting dates; null starts with tonight. */
  readonly initial: StayDates | null;
  /** Checks the starting dates straight away (dates from a link explain themselves). */
  readonly validateInitial?: boolean;
  /** Only enables submit once the dates differ from `initial` (edit forms). */
  readonly requireChange?: boolean;
  /** Error codes per field from the API's 400 (`errorCodes`), merged into the form. */
  readonly serverErrors?: Readonly<Record<string, string>>;
  readonly pending: boolean;
  readonly submitLabel: string;
  readonly onSubmit: (dates: StayDates) => void;
}

/**
 * Check-in / check-out with the API's rules (R-24), shared by `/search` and the booking page's **Edit dates**:
 * inline messages linked to the inputs, submit disabled while invalid or pending.
 */
const STAY_FIELDS = ['checkIn', 'checkOut'] as const;

export function StayDatesForm({
  idPrefix,
  ariaLabel,
  today,
  initial,
  validateInitial = false,
  requireChange = false,
  serverErrors,
  pending,
  submitLabel,
  onSubmit,
}: StayDatesFormProps) {
  const { t } = useTranslation();
  // Built on every render so the messages follow the current language; the resolver always uses the latest one.
  const schema = stayDatesSchema(today);
  const {
    register,
    control,
    handleSubmit,
    trigger,
    setError,
    getFieldState,
    formState: { errors, isValid, isDirty },
  } = useForm<StayDates>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: initial ?? { checkIn: today, checkOut: addDays(today, 1) },
  });
  useRevalidateOnLanguageChange({ trigger, getFieldState }, STAY_FIELDS);

  useEffect(() => {
    if (validateInitial) void trigger();
  }, [validateInitial, trigger]);

  useEffect(() => {
    for (const [field, code] of Object.entries(serverErrors ?? {})) {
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
      aria-label={ariaLabel}
      onSubmit={(event) =>
        void handleSubmit((values) => {
          onSubmit(values);
        })(event)
      }
    >
      <DateField
        id={`${idPrefix}-checkin`}
        label={t('stayDates.checkIn')}
        hint={t('stayDates.checkInHint', { months: MAX_MONTHS_AHEAD })}
        error={errors.checkIn?.message}
        min={today}
        max={lastCheckIn(today)}
        registration={register('checkIn', { deps: ['checkOut'] })}
      />
      <DateField
        id={`${idPrefix}-checkout`}
        label={t('stayDates.checkOut')}
        hint={t('stayDates.checkOutHint', { nights: MAX_NIGHTS })}
        error={errors.checkOut?.message}
        min={checkOutMin}
        max={checkOutMax}
        registration={register('checkOut')}
      />
      <Button
        type="primary"
        htmlType="submit"
        disabled={!isValid || (requireChange && !isDirty)}
        loading={pending}
        className={styles.submit}
      >
        {submitLabel}
      </Button>
    </form>
  );
}
