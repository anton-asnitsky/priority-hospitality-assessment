import { notification } from 'antd';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { isApiError } from '../../api/problem.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { setGlobalErrorNotifier } from '../queryClient.ts';

/**
 * Shows the global toast for network failures and server errors (F-20). The notification hook renders inside
 * the ConfigProvider (theme and locale aware) without AntD's `App`, which would also pull Modal and message
 * into the initial bundle (ADR 0009 rule 7).
 */
export function GlobalErrorNotifier() {
  const [api, contextHolder] = notification.useNotification({ placement: 'bottom', maxCount: 3 });
  const { t } = useTranslation();

  useEffect(() => {
    setGlobalErrorNotifier((error) => {
      api.error({
        key: isApiError(error) ? error.code : 'generic',
        title: errorMessage(error),
        description: isApiError(error) ? t('supportId', { id: error.correlationId }) : undefined,
        role: 'alert',
      });
    });
    return () => {
      setGlobalErrorNotifier(null);
    };
  }, [api, t]);

  return contextHolder;
}
