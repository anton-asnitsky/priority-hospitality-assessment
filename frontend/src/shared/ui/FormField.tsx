import { Form } from 'antd';
import type { ReactElement } from 'react';
import {
  Controller,
  type Control,
  type ControllerRenderProps,
  type FieldPath,
  type FieldValues,
} from 'react-hook-form';

interface FormFieldProps<T extends FieldValues, N extends FieldPath<T>> {
  readonly control: Control<T>;
  readonly name: N;
  readonly label: string;
  readonly hint?: string;
  /** Renders the AntD input; receives RHF's field props plus the ARIA wiring. */
  readonly render: (
    field: ControllerRenderProps<T, N>,
    aria: { id: string; 'aria-invalid': boolean; 'aria-describedby': string | undefined },
  ) => ReactElement;
}

/**
 * AntD `Form.Item` as presentation only (frontend.md section 4): React Hook Form + Zod own the values and the
 * rules; this wrapper shows label, hint and error, and links the error to the input for screen readers.
 */
export function FormField<T extends FieldValues, N extends FieldPath<T>>({
  control,
  name,
  label,
  hint,
  render,
}: FormFieldProps<T, N>) {
  const id = `field-${name}`;
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState }) => {
        const message = fieldState.error?.message;
        const describedBy = message ? `${id}-error` : hint ? `${id}-hint` : undefined;
        return (
          <Form.Item
            label={label}
            htmlFor={id}
            validateStatus={message ? 'error' : ''}
            help={
              message ? (
                <span id={`${id}-error`} role="alert">
                  {message}
                </span>
              ) : hint ? (
                <span id={`${id}-hint`}>{hint}</span>
              ) : undefined
            }
          >
            {render(field, { id, 'aria-invalid': Boolean(message), 'aria-describedby': describedBy })}
          </Form.Item>
        );
      }}
    />
  );
}
