import { useTranslation } from 'react-i18next';
import type { Hotel } from '../../api/generated/model/index.ts';
import fieldStyles from '../../shared/ui/DateField.module.css';

interface HotelSelectProps {
  readonly hotels: readonly Hotel[];
  readonly value: number;
  readonly onChange: (hotelId: number) => void;
}

/** F-72 hotel selector: a native `<select>` (keyboard and screen readers for free), lazy-loaded off the /search budget. */
export default function HotelSelect({ hotels, value, onChange }: HotelSelectProps) {
  const { t } = useTranslation('search');
  return (
    <div className={fieldStyles.field}>
      <label htmlFor="search-hotel" className={fieldStyles.label}>
        {t('hotel.label')}
      </label>
      <select
        id="search-hotel"
        className={fieldStyles.input}
        value={value}
        onChange={(event) => {
          onChange(Number(event.target.value));
        }}
      >
        {hotels.map((hotel) => (
          <option key={hotel.id} value={hotel.id}>
            {t('hotel.option', { name: hotel.name, city: hotel.city })}
          </option>
        ))}
      </select>
    </div>
  );
}
