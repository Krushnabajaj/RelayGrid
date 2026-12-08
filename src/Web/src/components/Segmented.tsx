import { useId } from "react";

interface SegmentedProps<T extends string> {
  label: string;
  value: T;
  options: readonly T[];
  onChange: (value: T) => void;
  format?: (value: T) => string;
}

/** A radio group drawn as a segmented control (e.g. the 1h / 24h / 7d window). Arrow keys move between options. */
export function Segmented<T extends string>({ label, value, options, onChange, format }: SegmentedProps<T>) {
  const name = useId();
  return (
    <fieldset className="segmented">
      <legend className="visually-hidden">{label}</legend>
      {options.map((option) => (
        <label key={option} className="segmented-option">
          <input type="radio" name={name} value={option} checked={option === value} onChange={() => onChange(option)} />
          <span>{format ? format(option) : option}</span>
        </label>
      ))}
    </fieldset>
  );
}
