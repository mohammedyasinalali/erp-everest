import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { isGoneError, useArchiveDocument } from '../../documents/api'
import GoneNotice from './GoneNotice'

export default function ArchiveDialog({ open, id, onClose }: { open: boolean; id: string; onClose: () => void }) {
  const { t } = useTranslation()
  const archive = useArchiveDocument(id)
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [gone, setGone] = useState(false)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setReason('')
      setError(null)
      setGone(false)
    }
  }

  function submit() {
    if (!reason.trim()) return setError(t('library.errors.reason'))
    setError(null)
    archive.mutate(reason.trim(), {
      onSuccess: onClose,
      onError: (err) => (isGoneError(err) ? setGone(true) : setError(t('common.saveError'))),
    })
  }

  return (
    <Dialog
      open={open}
      title={t('library.archive.title')}
      subtitle={t('library.archive.text')}
      submitLabel={t('library.archive.submit')}
      submitting={archive.isPending}
      danger
      onSubmit={submit}
      onClose={onClose}
    >
      {gone && <GoneNotice />}
      {error && !gone && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('library.archive.reason')}</span>
        <textarea maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
