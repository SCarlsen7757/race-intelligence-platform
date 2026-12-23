import { useId, type ComponentProps, type ReactNode } from 'react';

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
      onSubmit={(event) => {
        event.preventDefault();
        const form = event.currentTarget;
        const data = new FormData(form);
        onSubmit((name) => data.get(name) as string, form);
      }}
    >
      {children}
    </form>
  );
}

export function Field({
  label,
  hint,
  ...input
}: { label: string; hint?: string } & ComponentProps<'input'>) {
  const id = useId();

  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} required aria-describedby={hint ? `${id}-hint` : undefined} {...input} />
      {hint && (
        <p id={`${id}-hint`} className="field__hint">
          {hint}
        </p>
      )}
    </div>
  );
}

/** What went wrong, read out when it appears. */
export function ErrorText({ children }: { children: string | null }) {
  return (
    <p className="error" role="alert" hidden={children === null}>
      {children}
    </p>
  );
}
