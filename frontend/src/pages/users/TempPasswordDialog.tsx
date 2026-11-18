import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'

/** Shows a temporary password once, so the admin can pass it on. It isn't shown again anywhere. */
export default function TempPasswordDialog({
  shown,
  onClose,
}: {
  shown: { email: string; password: string } | null
  onClose: () => void
}) {
  const { t } = useTranslation()
  const [copied, setCopied] = useState(false)

  async function copy() {
    if (!shown) return
    try {
      await navigator.clipboard.writeText(`${shown.email}\n${shown.password}`)
      setCopied(true)
    } catch {
      setCopied(false)
    }
  }

  function close() {
    setCopied(false)
    onClose()
  }

  return (
    <Dialog
      open={shown !== null}
      title={t('users.temp.title')}
      subtitle={t('users.temp.subtitle')}
      submitLabel={t('users.temp.done')}
      hideCancel
      onSubmit={close}
      onClose={close}
    >
      {shown && (
        <div className="box" style={{ background: 'var(--bg)', border: 0 }}>
          <div className="lbl">{t('auth.email')}</div>
          <div dir="ltr" style={{ fontWeight: 600, textAlign: 'start' }}>
            {shown.email}
          </div>
          <div className="lbl" style={{ marginTop: 10 }}>
            {t('users.temp.password')}
          </div>
          <div
            dir="ltr"
            data-testid="temp-password"
            style={{
              fontFamily: 'ui-monospace, monospace',
              fontSize: 20,
              fontWeight: 700,
              letterSpacing: 1,
              textAlign: 'start',
            }}
          >
            {shown.password}
          </div>
          <button type="button" className="btn sm" style={{ marginTop: 12 }} onClick={() => void copy()}>
            {copied ? t('users.temp.copied') : t('users.temp.copy')}
          </button>
        </div>
      )}
    </Dialog>
  )
}
