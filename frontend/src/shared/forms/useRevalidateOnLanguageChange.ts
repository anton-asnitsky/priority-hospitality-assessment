import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import type { FieldPath, FieldValues, UseFormReturn } from 'react-hook-form';

/**
 * Validation messages are text in the language of the moment they were produced. After a language switch the
 * fields that show a client-side error are validated again, so the message turns into the new language (F-60).
 * Server errors (`type: 'server'`) are left alone: they belong to the last answer of the API.
 */
export function useRevalidateOnLanguageChange<T extends FieldValues>(
  form: Pick<UseFormReturn<T>, 'trigger' | 'getFieldState'>,
  fields: readonly FieldPath<T>[],
): void {
  const { i18n } = useTranslation();
  const { trigger, getFieldState } = form;
  const language = i18n.language;
  const key = fields.join('|');

  useEffect(() => {
    const failed = key.split('|').filter((field): field is FieldPath<T> => {
      const error = getFieldState(field as FieldPath<T>).error;
      return error !== undefined && error.type !== 'server';
    });
    if (failed.length > 0) void trigger(failed);
  }, [language, key, trigger, getFieldState]);
}
