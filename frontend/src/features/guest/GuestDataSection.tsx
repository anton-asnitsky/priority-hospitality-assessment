import { Alert, Button, Input, Modal } from 'antd';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { eraseGuest, exportGuestData } from '../../api/generated/guests/guests.ts';
import { isApiError, type ApiError } from '../../api/problem.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { useAuth } from '../auth/session.ts';
import { useOnline } from '../../pwa/online.ts';
import styles from './GuestDataSection.module.css';

/** The word the API wants in the body of `DELETE /api/guests/{id}` (ADR 0015). */
export const ERASE_CONFIRMATION = 'ERASE';

/**
 * F-62 (B-17, ADR 0015): **Your data** on the guest's own page. Download saves the export as a JSON file (built
 * from the API answer in memory, never stored); erasure asks the guest to type ERASE, then signs them out.
 */
export function GuestDataSection({ guestId }: { readonly guestId: string }) {
  const { t } = useTranslation('guest');
  const { signOut } = useAuth();
  const online = useOnline();
  const headingId = useId();
  const confirmId = useId();
  const [downloading, setDownloading] = useState(false);
  const [downloadError, setDownloadError] = useState<ApiError | null>(null);
  const [confirming, setConfirming] = useState(false);
  const [typed, setTyped] = useState('');
  const [erasing, setErasing] = useState(false);
  const [eraseError, setEraseError] = useState<ApiError | null>(null);

  const download = async () => {
    setDownloading(true);
    setDownloadError(null);
    try {
      const data = await exportGuestData(guestId);
      const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `guest-export-${data.exportedAt.slice(0, 10)}.json`;
      link.click();
      URL.revokeObjectURL(url);
    } catch (error) {
      if (isApiError(error)) setDownloadError(error);
      else throw error;
    } finally {
      setDownloading(false);
    }
  };

  const erase = async () => {
    setErasing(true);
    setEraseError(null);
    try {
      await eraseGuest(guestId, { confirm: ERASE_CONFIRMATION });
      // Clears the token and every cached query; the protected page then sends the visitor to search.
      signOut('erased');
    } catch (error) {
      setConfirming(false);
      if (isApiError(error)) setEraseError(error);
      else throw error;
    } finally {
      setErasing(false);
    }
  };

  const eraseMessage = (error: ApiError) =>
    error.code === 'guest_has_active_bookings' ? t('data.activeBookings') : errorMessage(error);

  return (
    <section aria-labelledby={headingId} className={styles.section}>
      <h2 id={headingId} className={styles.title}>
        {t('data.heading')}
      </h2>
      <p className={styles.intro}>{t('data.intro')}</p>
      {downloadError && (
        <Alert
          type="error"
          showIcon
          role="alert"
          title={downloadError.code === 'rate_limited' ? t('data.rateLimited') : errorMessage(downloadError)}
        />
      )}
      {eraseError && <Alert type="error" showIcon role="alert" title={eraseMessage(eraseError)} />}
      {!online && <p className={styles.intro}>{t('offline.unavailable', { ns: 'common' })}</p>}
      <div className={styles.actions}>
        <Button
          disabled={downloading || !online}
          onClick={() => {
            void download();
          }}
        >
          {downloading ? t('data.downloading') : t('data.download')}
        </Button>
        <Button
          danger
          disabled={!online}
          onClick={() => {
            setEraseError(null);
            setTyped('');
            setConfirming(true);
          }}
        >
          {t('data.erase')}
        </Button>
      </div>
      <Modal
        open={confirming}
        title={t('data.confirmTitle')}
        okText={t('data.confirm')}
        cancelText={t('data.keep')}
        okButtonProps={{ danger: true, disabled: typed !== ERASE_CONFIRMATION }}
        confirmLoading={erasing}
        onOk={() => {
          void erase();
        }}
        onCancel={() => {
          if (!erasing) setConfirming(false);
        }}
      >
        <p>{t('data.confirmBody')}</p>
        <div className={styles.confirmField}>
          <label htmlFor={confirmId}>{t('data.confirmLabel', { word: ERASE_CONFIRMATION })}</label>
          <Input
            id={confirmId}
            value={typed}
            autoComplete="off"
            spellCheck={false}
            onChange={(event) => {
              setTyped(event.target.value);
            }}
          />
        </div>
      </Modal>
    </section>
  );
}
