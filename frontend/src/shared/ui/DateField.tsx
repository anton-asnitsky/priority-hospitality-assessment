import type { UseFormRegisterReturn } from 'react-hook-form';
import styles from './DateField.module.css';

interface DateFieldProps {
  readonly id: string;
  readonly label: string;
  readonly hint?: string | undefined;
  readonly error?: string | undefined;
  /** `YYYY-MM-DD` bounds; the browser's picker greys out other days, the Zod schema stays the rule. */
  readonly min?: string | undefined;
  readonly max?: string | undefined;
  readonly registration: UseFormRegisterReturn;
}

/**
 * Native date input (`<input type="date">`): the platform picker on phones, typed input for keyboards and screen
 * readers, and no picker JavaScript in the /search budget (frontend.md section 4). The error is linked with
 * `aria-describedby`, like `FormField`.
 */
export function DateField({ id, label, hint, error, min, max, registration }: DateFieldProps) {
  const describedBy = error ? `${id}-error` : hint ? `${id}-hint` : undefined;
  return (
    <div className={styles.field}>
      <label htmlFor={id} className={styles.label}>
        {label}
      </label>
      <input
        {...registration}
        id={id}
        type="date"
        min={min}
        max={max}
        className={error ? `${styles.input} ${styles.invalid}` : styles.input}
        aria-invalid={Boolean(error)}
        aria-describedby={describedBy}
      />
      {error ? (
        <span id={`${id}-error`} className={styles.error} role="alert">
          {error}
        </span>
      ) : (
        hint && (
          <span id={`${id}-hint`} className={styles.hint}>
            {hint}
          </span>
        )
      )}
    </div>
  );
}
