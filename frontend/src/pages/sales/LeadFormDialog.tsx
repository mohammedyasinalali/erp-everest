import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { useConsultants } from '../../sales/api'
import { leadProblem } from '../../sales/text'
import { leadSources, type LeadDetail, type LeadSource, type SaveLead } from '../../sales/types'

/** A new inquiry, or its details: who, how to reach them, where they came from and when to follow up (R02-01). */
export default function LeadFormDialog({
  open,
  lead,
  canReassign,
  saving,
  onSave,
  onClose,
}: {
  open: boolean
  lead?: LeadDetail
  canReassign: boolean
  saving: boolean
  onSave: (body: SaveLead, onError: (err: unknown) => void) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const consultants = useConsultants(open && canReassign)
  const [form, setForm] = useState<SaveLead>(blank())
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setProblem(null)
      setForm(
        lead
          ? {
              fullName: lead.fullName,
              phone: lead.phone,
              source: lead.source,
              interest: lead.interest,
              followUpOn: lead.followUpOn,
              broadcastRef: lead.broadcastRef,
              referrerName: lead.referrerName,
              consultantId: lead.consultant.id,
            }
          : blank(),
      )
    }
  }

  const set = (patch: Partial<SaveLead>) => setForm({ ...form, ...patch })

  function submit() {
    onSave(
      {
        ...form,
        interest: form.interest?.trim() || null,
        broadcastRef: form.source === 'Broadcast' ? form.broadcastRef?.trim() || null : null,
        referrerName: form.source === 'Referral' ? form.referrerName?.trim() || null : null,
      },
      (err) => setProblem(leadProblem(err, t)),
    )
  }

  return (
    <Dialog
      open={open}
      title={lead ? t('sales.form.editTitle') : t('sales.form.newTitle')}
      submitLabel={t('common.save')}
      submitting={saving}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('sales.fields.name')}</span>
        <input name="fullName" required value={form.fullName} onChange={(e) => set({ fullName: e.target.value })} maxLength={200} />
      </label>
      <label className="field">
        <span>{t('sales.fields.phone')}</span>
        <input name="phone" required dir="ltr" value={form.phone} onChange={(e) => set({ phone: e.target.value })} maxLength={40} />
      </label>
      <label className="field">
        <span>{t('sales.fields.source')}</span>
        <select name="source" value={form.source} onChange={(e) => set({ source: e.target.value as LeadSource })}>
          {leadSources.map((s) => (
            <option key={s} value={s}>
              {t(`sales.source.${s}`)}
            </option>
          ))}
        </select>
      </label>
      {form.source === 'Broadcast' && (
        <>
          <label className="field">
            <span>{t('sales.fields.broadcastRef')}</span>
            <input name="broadcastRef" dir="ltr" value={form.broadcastRef ?? ''} onChange={(e) => set({ broadcastRef: e.target.value })} maxLength={100} />
          </label>
          <p className="muted" style={{ fontSize: 13, margin: '-6px 0 10px' }}>
            {t('sales.form.broadcastHint')}
          </p>
        </>
      )}
      {form.source === 'Referral' && (
        <label className="field">
          <span>{t('sales.fields.referrer')}</span>
          <input name="referrerName" value={form.referrerName ?? ''} onChange={(e) => set({ referrerName: e.target.value })} maxLength={200} />
        </label>
      )}
      <label className="field">
        <span>{t('sales.fields.interest')}</span>
        <input name="interest" value={form.interest ?? ''} onChange={(e) => set({ interest: e.target.value })} maxLength={500} />
      </label>
      <label className="field">
        <span>{t('sales.fields.followUpOn')}</span>
        <input name="followUpOn" type="date" value={form.followUpOn ?? ''} onChange={(e) => set({ followUpOn: e.target.value || null })} />
      </label>
      {canReassign && (
        <label className="field">
          <span>{t('sales.fields.consultant')}</span>
          <select name="consultantId" value={form.consultantId ?? ''} onChange={(e) => set({ consultantId: e.target.value || null })}>
            <option value="">{t('sales.form.me')}</option>
            {(consultants.data ?? []).map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
      )}
    </Dialog>
  )
}

function blank(): SaveLead {
  return { fullName: '', phone: '', source: 'Social', interest: null, followUpOn: null, broadcastRef: null, referrerName: null, consultantId: null }
}
