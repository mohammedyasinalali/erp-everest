import { useId, type ReactNode } from 'react'

interface FieldA11y {
  'aria-invalid': true | undefined
  'aria-describedby': string | undefined
}

/** A labelled input that says under it what is wrong. The message stays out of the label, so the name read aloud doesn't change. */
export default function Field({ label, error, children }: { label: string; error?: string; children: (a11y: FieldA11y) => ReactNode }) {
  const errorId = useId()
  return (
    <div>
      <label className="field">
        <span>{label}</span>
        {children({ 'aria-invalid': error ? true : undefined, 'aria-describedby': error ? errorId : undefined })}
      </label>
      {error && (
        <small id={errorId} className="field-error">
          {error}
        </small>
      )}
    </div>
  )
}
