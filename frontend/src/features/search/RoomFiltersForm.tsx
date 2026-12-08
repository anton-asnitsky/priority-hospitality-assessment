import { Button } from 'antd';
import { useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { roomTypeLabel } from '../../shared/lib/format.ts';
import fieldStyles from '../../shared/ui/DateField.module.css';
import { NO_FILTERS, ROOM_TYPES, hasFilters, priceProblems, type RoomFilters } from './filters.ts';
import styles from './RoomFiltersForm.module.css';

interface RoomFiltersFormProps {
  readonly value: RoomFilters;
  readonly currency: string;
  readonly onApply: (filters: RoomFilters) => void;
}

/**
 * F-61 (B-12): room type and nightly price range. Applied with one button, so typing a price sends no requests
 * (the search is rate limited, F-46). Native checkboxes and number inputs: nothing added to the /search budget.
 */
export function RoomFiltersForm({ value, currency, onApply }: RoomFiltersFormProps) {
  const { t } = useTranslation('search');
  const [roomTypes, setRoomTypes] = useState<readonly string[]>(value.roomTypes);
  const [minPrice, setMinPrice] = useState(value.minPrice);
  const [maxPrice, setMaxPrice] = useState(value.maxPrice);
  const [submitted, setSubmitted] = useState(false);
  const problems = submitted ? priceProblems(minPrice.trim(), maxPrice.trim()) : {};

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    setSubmitted(true);
    const min = minPrice.trim();
    const max = maxPrice.trim();
    if (Object.keys(priceProblems(min, max)).length > 0) return;
    onApply({ roomTypes: ROOM_TYPES.filter((type) => roomTypes.includes(type)), minPrice: min, maxPrice: max });
  };

  const priceField = (field: 'minPrice' | 'maxPrice', text: string, setText: (value: string) => void) => {
    const id = `filter-${field}`;
    const problem = problems[field];
    return (
      <div className={fieldStyles.field}>
        <label htmlFor={id} className={fieldStyles.label}>
          {t(`filters.${field}`, { currency })}
        </label>
        <input
          id={id}
          type="number"
          inputMode="decimal"
          min={0}
          step="any"
          value={text}
          onChange={(event) => {
            setText(event.target.value);
          }}
          className={problem ? `${fieldStyles.input} ${fieldStyles.invalid}` : fieldStyles.input}
          aria-invalid={Boolean(problem)}
          aria-describedby={problem ? `${id}-error` : undefined}
        />
        {problem && (
          <span id={`${id}-error`} className={fieldStyles.error} role="alert">
            {t(`filters.validation.${problem}`)}
          </span>
        )}
      </div>
    );
  };

  return (
    <form className={styles.form} noValidate aria-label={t('filters.heading')} onSubmit={submit}>
      <fieldset className={styles.types}>
        <legend className={`${fieldStyles.label} ${styles.legend}`}>{t('filters.roomType')}</legend>
        <div className={styles.options}>
          {ROOM_TYPES.map((type) => (
            <label key={type} className={styles.option}>
              <input
                type="checkbox"
                className={styles.checkbox}
                checked={roomTypes.includes(type)}
                onChange={(event) => {
                  const { checked } = event.target;
                  setRoomTypes((current) => (checked ? [...current, type] : current.filter((other) => other !== type)));
                }}
              />
              {roomTypeLabel(type)}
            </label>
          ))}
        </div>
      </fieldset>
      {priceField('minPrice', minPrice, setMinPrice)}
      {priceField('maxPrice', maxPrice, setMaxPrice)}
      <div className={styles.actions}>
        <Button htmlType="submit">{t('filters.apply')}</Button>
        {hasFilters(value) && (
          <Button
            onClick={() => {
              onApply(NO_FILTERS);
            }}
          >
            {t('filters.clear')}
          </Button>
        )}
      </div>
    </form>
  );
}
