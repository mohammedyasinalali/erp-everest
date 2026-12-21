import { useEffect, useId, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { LOGO_TYPES as accepted, MAX_LOGO_BYTES, type LogoChange } from '../lib/logos'

/** Pick a logo (PNG, JPG or WebP up to 1 MB) with a preview; saved by the form that holds it. */
export default function LogoField({
  currentUrl,
  change,
  onChange,
}: {
  currentUrl: string | null
  change: LogoChange
  onChange: (change: LogoChange) => void
}) {
  const { t } = useTranslation()
  const id = useId()
  const [error, setError] = useState<string | null>(null)
  const picked = change.kind === 'set' ? change.file : null
  const pickedUrl = useMemo(() => (picked ? URL.createObjectURL(picked) : null), [picked])
  useEffect(() => () => {
    if (pickedUrl) URL.revokeObjectURL?.(pickedUrl)
  }, [pickedUrl])
  const preview = pickedUrl ?? (change.kind === 'keep' ? currentUrl : null)

  function pick(file: File | undefined) {
    if (!file) return
    if (!accepted.includes(file.type)) return setError(t('logo.type'))
    if (file.size > MAX_LOGO_BYTES) return setError(t('logo.tooBig'))
    setError(null)
    onChange({ kind: 'set', file })
  }

  return (
    <div className="field logo-field">
      <label htmlFor={id}>
        <span>{t('logo.label')}</span>
      </label>
      <div className="logo-row">
        {preview ? <img src={preview} alt={t('logo.label')} /> : <span className="logo-empty">{t('logo.none')}</span>}
        <input id={id} name="logo" type="file" accept={accepted.join(',')} onChange={(e) => pick(e.target.files?.[0])} />
        {preview && (
          <button type="button" className="link-btn danger-text" onClick={() => onChange(currentUrl ? { kind: 'remove' } : { kind: 'keep' })}>
            {t('logo.remove')}
          </button>
        )}
      </div>
      {error ? (
        <small className="danger-text" role="alert">
          {error}
        </small>
      ) : (
        <small className="muted">{t('logo.hint')}</small>
      )}
    </div>
  )
}
