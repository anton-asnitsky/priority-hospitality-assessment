import { Button } from 'antd';
import { useTranslation } from 'react-i18next';
import { changeLanguage, useLanguage } from './providers/language.ts';

/**
 * One button that offers the other language, written in that language (WCAG 3.1.2: `lang` on the label, so screen
 * readers pronounce it correctly). The choice is remembered on this device (frontend.md section 8, F-60).
 */
export function LanguageSwitch() {
  const { t } = useTranslation();
  const language = useLanguage();
  const other = language === 'he' ? 'en' : 'he';

  return (
    <Button
      lang={other}
      onClick={() => {
        void changeLanguage(other);
      }}
    >
      {t('language.switchTo')}
    </Button>
  );
}
