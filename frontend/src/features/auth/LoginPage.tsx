import { zodResolver } from '@hookform/resolvers/zod';
import { Alert, Button, Card, Form, Input, Typography } from 'antd';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import * as z from 'zod/mini';
import { useIssueToken } from '../../api/generated/auth/auth.ts';
import { errorMessage } from '../../shared/lib/errors.ts';
import { FormField } from '../../shared/ui/FormField.tsx';
import styles from './LoginPage.module.css';
import { safeReturnTo, useAuth } from './session.ts';
import { useRevalidateOnLanguageChange } from '../../shared/forms/useRevalidateOnLanguageChange.ts';
import { useOnline } from '../../pwa/online.ts';

const DEMO_USERS = ['guest1', 'guest2', 'staff', 'admin'] as const;

/** Demo login (A-05, F-11 users): signs in and returns to `returnTo`, a same-origin path only. */
const LOGIN_FIELDS = ['username', 'password'] as const;

export function LoginPage() {
  const { t } = useTranslation('auth');
  const { session, endReason, signIn } = useAuth();
  const [params] = useSearchParams();
  const navigate = useNavigate();
  const returnTo = safeReturnTo(params.get('returnTo'));
  const issueToken = useIssueToken();
  const online = useOnline();

  const schema = z.object({
    username: z.string().check(z.trim(), z.minLength(1, t('required.username'))),
    password: z.string().check(z.minLength(1, t('required.password'))),
  });
  type Values = z.infer<typeof schema>;
  const { control, handleSubmit, trigger, getFieldState } = useForm<Values>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { username: '', password: '' },
  });
  useRevalidateOnLanguageChange({ trigger, getFieldState }, LOGIN_FIELDS);

  if (session) return <Navigate to={returnTo} replace />;

  const onSubmit = handleSubmit((values) => {
    issueToken.mutate(
      { data: values },
      {
        onSuccess: (token) => {
          signIn(values.username, token);
          void navigate(returnTo, { replace: true });
        },
      },
    );
  });

  return (
    <Card className={styles.card}>
      <Typography.Title level={1}>{t('title')}</Typography.Title>
      {!online && (
        <Alert
          type="warning"
          showIcon
          title={t('offline.signInUnavailable', { ns: 'common' })}
          className={styles.alert}
        />
      )}
      {endReason === 'expired' && <Alert type="info" showIcon title={t('sessionEnded')} className={styles.alert} />}
      {issueToken.isError && !issueToken.error.isTransient && (
        <Alert type="error" showIcon title={errorMessage(issueToken.error)} className={styles.alert} role="alert" />
      )}
      <Typography.Paragraph>{t('intro')}</Typography.Paragraph>
      <Typography.Paragraph type="secondary">
        {t('demoAccounts')}: {DEMO_USERS.join(', ')}
      </Typography.Paragraph>
      <Form layout="vertical" component="form" onSubmitCapture={(event) => void onSubmit(event)} noValidate>
        <FormField
          control={control}
          name="username"
          label={t('username')}
          render={(field, aria) => <Input {...field} {...aria} autoComplete="username" autoCapitalize="none" />}
        />
        <FormField
          control={control}
          name="password"
          label={t('password')}
          render={(field, aria) => <Input.Password {...field} {...aria} autoComplete="current-password" />}
        />
        <Button type="primary" htmlType="submit" block loading={issueToken.isPending} disabled={!online}>
          {t('submit')}
        </Button>
      </Form>
    </Card>
  );
}
