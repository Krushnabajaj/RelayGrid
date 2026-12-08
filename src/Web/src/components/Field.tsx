import { cloneElement, isValidElement, useId, type ReactElement, type ReactNode } from "react";

interface FieldProps {
  label: string;
  optional?: boolean;
  help?: ReactNode;
  errors?: string[] | undefined;
  /** A single input/select/textarea; it receives id, aria-describedby and aria-invalid. */
  children: ReactElement<Record<string, unknown>>;
}

/** Label, control, helper text and error text wired together for assistive technology. */
export function Field({ label, optional, help, errors, children }: FieldProps) {
  const id = useId();
  const helpId = `${id}-help`;
  const errorId = `${id}-error`;
  const hasError = !!errors && errors.length > 0;
  const describedBy = [help ? helpId : null, hasError ? errorId : null].filter(Boolean).join(" ") || undefined;

  const control = isValidElement(children)
    ? cloneElement(children, { id, "aria-describedby": describedBy, "aria-invalid": hasError || undefined })
    : children;

  return (
    <div className="field">
      <label htmlFor={id}>
        {label}
        {optional && <span className="optional"> (optional)</span>}
      </label>
      {control}
      {help && (
        <p id={helpId} className="help">
          {help}
        </p>
      )}
      {hasError && (
        <p id={errorId} className="field-error">
          {errors.join(" ")}
        </p>
      )}
    </div>
  );
}
