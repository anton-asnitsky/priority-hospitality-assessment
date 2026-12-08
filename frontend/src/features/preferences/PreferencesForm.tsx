import { Alert, Button, Checkbox, Radio, type CheckboxRef } from 'antd';
import { useEffect, useId, useRef, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { BedType } from '../../api/generated/model/bedType.ts';
import { DietaryRestriction } from '../../api/generated/model/dietaryRestriction.ts';
import { FloorPreference } from '../../api/generated/model/floorPreference.ts';
import type { GuestPreferences } from '../../api/generated/model/index.ts';
import { RoomType } from '../../api/generated/model/roomType.ts';
import { fieldErrorCodes } from '../../api/problem.ts';
import { codeMessage, errorMessage } from '../../shared/lib/errors.ts';
import { roomTypeLabel } from '../../shared/lib/format.ts';
import { useOnline } from '../../pwa/online.ts';
import { preferenceLabel } from './labels.ts';
import styles from './Preferences.module.css';
import { useSavePreferences } from './usePreferences.ts';

/** The radio value of "No preference" (the API takes null). */
const NONE = '';

const ROOM_TYPES = Object.values(RoomType);
const FLOORS = Object.values(FloorPreference);
const BEDS = Object.values(BedType);
const DIETARY = Object.values(DietaryRestriction);

/**
 * F-70: the guest's own preferences. Every field is a choice from a closed list (no free text, RR-14); dietary
 * restrictions ask for explicit consent before they are sent (GDPR Art. 9, T-20), and the API checks it again.
 */
export function PreferencesForm({
  guestId,
  preferences,
}: {
  readonly guestId: string;
  readonly preferences: GuestPreferences;
}) {
  const { t } = useTranslation('preferences');
  const online = useOnline();
  const save = useSavePreferences(guestId);
  const ids = { room: useId(), floor: useId(), bed: useId(), dietaryHint: useId(), consentError: useId() };
  const [roomType, setRoomType] = useState<string>(preferences.roomType ?? NONE);
  const [floor, setFloor] = useState<string>(preferences.floor ?? NONE);
  const [bedType, setBedType] = useState<string>(preferences.bedType ?? NONE);
  const [dietary, setDietary] = useState<DietaryRestriction[]>(
    preferences.dietaryRestrictions.filter((code) => DIETARY.includes(code)),
  );
  const [consent, setConsent] = useState(preferences.dietaryConsentAt !== null);
  const [consentMissing, setConsentMissing] = useState(false);
  const [saved, setSaved] = useState(false);
  const consentRef = useRef<CheckboxRef>(null);
  const alertRef = useRef<HTMLDivElement>(null);

  const serverErrors = fieldErrorCodes(save.error);
  const consentError = consentMissing || serverErrors.dietaryConsent === 'consent_required';
  const otherFieldError = Object.entries(serverErrors).find(([field]) => field !== 'dietaryConsent');

  // WCAG 3.3.1: after a failed save, focus goes to what needs fixing (the consent box) or to the error.
  const failedAt = save.failureCount > 0 ? save.submittedAt : 0;
  useEffect(() => {
    if (!failedAt) return;
    if (consentRef.current && fieldErrorCodes(save.error).dietaryConsent) consentRef.current.focus();
    else alertRef.current?.focus();
  }, [failedAt, save.error]);

  const edited = () => {
    setSaved(false);
  };

  const onSubmit = (event: SyntheticEvent) => {
    event.preventDefault();
    setSaved(false);
    if (dietary.length > 0 && !consent) {
      setConsentMissing(true);
      consentRef.current?.focus();
      return;
    }
    setConsentMissing(false);
    save.mutate(
      {
        id: guestId,
        data: {
          roomType: roomType === NONE ? null : (roomType as RoomType),
          floor: floor === NONE ? null : (floor as FloorPreference),
          bedType: bedType === NONE ? null : (bedType as BedType),
          dietaryRestrictions: dietary,
          dietaryConsent: dietary.length > 0 && consent,
        },
      },
      {
        onSuccess: (result) => {
          setSaved(true);
          setConsent(result.dietaryConsentAt !== null);
        },
      },
    );
  };

  return (
    <form className={styles.section} onSubmit={onSubmit} noValidate>
      <fieldset className={styles.fieldset}>
        <legend className={styles.legend}>{t('form.roomLegend')}</legend>
        <ChoiceField
          id={ids.room}
          label={t('fields.roomType')}
          value={roomType}
          onChange={(value) => {
            edited();
            setRoomType(value);
          }}
          options={ROOM_TYPES.map((code) => ({ value: code, label: roomTypeLabel(code) }))}
        />
        <ChoiceField
          id={ids.floor}
          label={t('fields.floor')}
          value={floor}
          onChange={(value) => {
            edited();
            setFloor(value);
          }}
          options={FLOORS.map((code) => ({ value: code, label: preferenceLabel('floors', code) }))}
        />
        <ChoiceField
          id={ids.bed}
          label={t('fields.bedType')}
          value={bedType}
          onChange={(value) => {
            edited();
            setBedType(value);
          }}
          options={BEDS.map((code) => ({ value: code, label: preferenceLabel('beds', code) }))}
        />
      </fieldset>

      <fieldset className={styles.fieldset} aria-describedby={ids.dietaryHint}>
        <legend className={styles.legend}>{t('form.dietaryLegend')}</legend>
        <p id={ids.dietaryHint} className={styles.intro}>
          {t('form.dietaryHint')}
        </p>
        <Checkbox.Group
          className={styles.options}
          value={dietary}
          onChange={(values) => {
            edited();
            setDietary(DIETARY.filter((code) => values.includes(code)));
            setConsentMissing(false);
          }}
          options={DIETARY.map((code) => ({ value: code, label: preferenceLabel('dietaryCodes', code) }))}
        />
        {dietary.length > 0 && (
          <div className={styles.field}>
            <Checkbox
              ref={consentRef}
              checked={consent}
              aria-invalid={consentError}
              aria-describedby={consentError ? ids.consentError : undefined}
              onChange={(event) => {
                edited();
                setConsent(event.target.checked);
                if (event.target.checked) setConsentMissing(false);
              }}
            >
              {t('form.consent')}
            </Checkbox>
            {consentError && (
              <p id={ids.consentError} role="alert" className={styles.error}>
                {t('form.consentRequired')}
              </p>
            )}
          </div>
        )}
      </fieldset>

      {save.error && !consentError && (
        <div ref={alertRef} tabIndex={-1}>
          <Alert
            type="error"
            showIcon
            role="alert"
            title={`${t('form.saveFailed')} ${otherFieldError ? codeMessage(otherFieldError[1]) : errorMessage(save.error)}`}
            description={t('supportId', { ns: 'common', id: save.error.correlationId })}
          />
        </div>
      )}
      {!online && <p className={styles.intro}>{t('offline.unavailable', { ns: 'common' })}</p>}

      <div className={styles.actions}>
        <Button type="primary" htmlType="submit" loading={save.isPending} disabled={!online}>
          {save.isPending ? t('form.saving') : t('form.save')}
        </Button>
        <p aria-live="polite" className={styles.status}>
          {saved && !save.isPending ? t('form.saved') : ''}
        </p>
      </div>
    </form>
  );
}

interface Option {
  readonly value: string;
  readonly label: string;
}

/** One preference as a radio group with "No preference" first; a labelled group for assistive technology. */
function ChoiceField(props: {
  readonly id: string;
  readonly label: string;
  readonly value: string;
  readonly onChange: (value: string) => void;
  readonly options: readonly Option[];
}) {
  const { t } = useTranslation('preferences');
  return (
    <div className={styles.field} role="group" aria-labelledby={props.id}>
      <span id={props.id} className={styles.fieldLabel}>
        {props.label}
      </span>
      <Radio.Group
        className={styles.options}
        optionType="button"
        value={props.value}
        onChange={(event) => {
          props.onChange(String(event.target.value));
        }}
        options={[{ value: NONE, label: t('noPreference') }, ...props.options]}
      />
    </div>
  );
}
