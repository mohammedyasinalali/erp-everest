import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { isGoneError, useArchiveDocument } from '../../documents/api'
import { refused } from '../../lib/refusal'
import GoneNotice from './GoneNotice'

export default function ArchiveDialog({ open, id, onClose }: { open: boolean; id: string; onClose: () => void }) {
  const { t } = useTranslation()
  const archive = useArchiveDocument(id)
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [gone, setGone] = useState(false)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setReason('')
      setProblem(null)
      setGone(false)
    }
  }

  function submit() {
    setProblem(null)
    archive.mutate(reason.trim(), {
      onSuccess: onClose,
      onError: (err) => (isGoneError(err) ? setGone(true) : setProblem(refused(err, t))),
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
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {gone && <GoneNotice />}
      <label className="field">
        <span>{t('library.archive.reason')}</span>
        <textarea name="reason" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
