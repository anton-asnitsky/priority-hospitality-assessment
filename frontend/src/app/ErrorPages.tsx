import { Button, Result } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, isRouteErrorResponse, useRouteError } from 'react-router';
import { isApiError } from '../api/problem.ts';
import { errorMessage } from '../shared/lib/errors.ts';

/**
 * Not-found page (`*`) and the route-level error boundary: 404 / 403 by code, anything else with Retry.
 * Lazy-loaded (AntD `Result` and its illustrations stay out of the initial bundle, ADR 0009 rule 7).
 */
export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <Result
      status="404"
      title={t('notFound.title')}
      subTitle={t('notFound.body')}
      extra={
        <Link to="/search">
          <Button type="primary">{t('notFound.home')}</Button>
        </Link>
      }
    />
  );
}

export function RouteError() {
  const { t } = useTranslation();
  const error = useRouteError();
  if (isRouteErrorResponse(error) && error.status === 404) return <NotFoundPage />;

  return (
    <Result
      status={isApiError(error) && error.status === 403 ? '403' : 'error'}
      title={t('routeError.title')}
      subTitle={errorMessage(error)}
      extra={
        <Button
          type="primary"
          onClick={() => {
            window.location.reload();
          }}
        >
          {t('routeError.retry')}
        </Button>
      }
    />
  );
}
