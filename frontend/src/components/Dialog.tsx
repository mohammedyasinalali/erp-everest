import { useEffect, useId, useRef, type FormEvent, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'

interface DialogProps {
  open: boolean
  title: string
  subtitle?: string
  submitLabel: string
  submitting?: boolean
  danger?: boolean
  /** For dialogs that only inform (one "OK" button). */
  hideCancel?: boolean
  /** The form checks its fields itself and says what is wrong under each. */
  noValidate?: boolean
  onSubmit: () => void
  onClose: () => void
  children?: ReactNode
}

/** Modal form built on the native <dialog> (focus trap and Esc for free). */
export default function Dialog({
  open,
  title,
  subtitle,
  submitLabel,
  submitting,
  danger,
  hideCancel,
  noValidate,
  onSubmit,
  onClose,
  children,
}: DialogProps) {
  const { t } = useTranslation()
  const ref = useRef<HTMLDialogElement>(null)
  // Unique per dialog: a page can hold several (e.g. reject + upload on an agent's profile).
  const titleId = useId()

  useEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    if (open && !dialog.open) {
      // jsdom lacks showModal; fall back to the open attribute there.
      if (typeof dialog.showModal === 'function') dialog.showModal()
      else dialog.setAttribute('open', '')
    } else if (!open && dialog.open) {
      if (typeof dialog.close === 'function') dialog.close()
      else dialog.removeAttribute('open')
    }
  }, [open])

  function handleSubmit(e: FormEvent) {
    e.preventDefault()
    onSubmit()
  }

  return (
    <dialog ref={ref} className="modal" onClose={onClose} aria-labelledby={titleId}>
      {open && (
        <form onSubmit={handleSubmit} noValidate={noValidate}>
          <h2 id={titleId}>{title}</h2>
          {subtitle && <p className="dialog-sub">{subtitle}</p>}
          {children}
          <footer>
            {!hideCancel && (
              <button type="button" className="btn" onClick={onClose}>
                {t('common.cancel')}
              </button>
            )}
            <button type="submit" className={`btn ${danger ? 'danger' : 'primary'}`} disabled={submitting}>
              {submitLabel}
            </button>
          </footer>
        </form>
      )}
    </dialog>
  )
}
