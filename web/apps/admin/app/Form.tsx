import { useId, useState, type ComponentProps, type ReactNode } from 'react';

/** A form that hands over its fields by name, instead of loading a new page. */
export function Form({
  onSubmit,
  children,
  ...rest
}: Omit<ComponentProps<'form'>, 'onSubmit'> & {
  onSubmit: (field: (name: string) => string, form: HTMLFormElement) => void;
  children: ReactNode;
}) {
  return (
    <form
      method="post"
      {...rest}
      // Each field says it itself, in the same words and place as when somebody leaves it.
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        const form = event.currentTarget;
        if (!form.checkValidity()) {
          form.querySelector<HTMLElement>(':invalid')!.focus();
          return;
        }

        const data = new FormData(form);
        onSubmit((name) => data.get(name) as string, form);
      }}
    >
      {children}
    </form>
  );
}

const problemOf = ({ validity, minLength }: HTMLInputElement): string | null =>
  validity.valid
    ? null
    : validity.tooShort
      ? `This needs at least ${minLength} characters`
      : validity.valueMissing
        ? 'This cannot be empty'
        : 'This is not an address, such as https://rip.example.com';

export function Field({
  label,
  hint,
  children,
  ...input
}: {
  label: string;
  hint?: string;
  /** What is beside the box. */
  children?: ReactNode;
} & ComponentProps<'input'>) {
  const id = useId();
  const [problem, setProblem] = useState<string | null>(null);
  const describedBy = [hint && `${id}-hint`, problem !== null && `${id}-problem`].filter(Boolean);

  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      {hint && (
        <p id={`${id}-hint`} className="field__hint">
          {hint}
        </p>
      )}
      <div className="field__box">
        <input
          id={id}
          required
          aria-describedby={describedBy.join(' ') || undefined}
          aria-invalid={problem !== null}
          onInvalid={({ currentTarget }) => setProblem(problemOf(currentTarget))}
          onBlur={({ currentTarget, relatedTarget }) => {
            // The button below moves when this appears, and would be missed. It checks everything itself.
            const isSending =
              relatedTarget instanceof HTMLButtonElement && relatedTarget.type === 'submit';
            if (currentTarget.value !== '' && !isSending) {
              setProblem(problemOf(currentTarget));
            }
          }}
          onChange={({ currentTarget }) => {
            if (problem !== null) {
              setProblem(problemOf(currentTarget));
            }
          }}
          {...input}
        />
        {children}
      </div>
      <p id={`${id}-problem`} className="error" aria-live="polite">
        {problem}
      </p>
    </div>
  );
}

/** Can be shown, because a mistake in something that cannot be read is hard to find. */
export function PasswordField(input: Omit<ComponentProps<typeof Field>, 'label' | 'type'>) {
  const [isShown, setIsShown] = useState(false);
  const label = isShown ? 'Hide' : 'Show';

  return (
    <Field
      label="Password"
      name="password"
      autoCapitalize="none"
      autoCorrect="off"
      spellCheck={false}
      {...input}
      type={isShown ? 'text' : 'password'}
    >
      <button
        type="button"
        className="button"
        aria-label={`${label} password`}
        onClick={() => setIsShown(!isShown)}
      >
        {label}
      </button>
    </Field>
  );
}

/** Stays where the keyboard is while it is busy. `useAction` does nothing twice. */
export const Submit = ({
  busy,
  className = 'button',
  children,
}: {
  busy: boolean;
  className?: string;
  children: ReactNode;
}) => (
  <button type="submit" className={className} aria-disabled={busy}>
    {children}
  </button>
);

/** What went wrong, read out when it appears. */
export const ErrorText = ({ children }: { children: string | null }) => (
  <p className="error" role="alert">
    {children}
  </p>
);
