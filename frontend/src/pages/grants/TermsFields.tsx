import { useTranslation } from 'react-i18next'
import { useGrantOrigins } from '../../grants/api'
import type { TermsDraft } from '../../grants/terms'
import { formatDate } from '../../lib/format'

/** Where a grant came from, what it covers and until when (R06-01, R06-03): the same when it's entered and when it's corrected. */
export default function TermsFields({
  draft,
  onChange,
  universityId,
  receivedOn,
  partnerRequired = false,
  partnerFixed = false,
}: {
  draft: TermsDraft
  onChange: (draft: TermsDraft) => void
  universityId: string
  receivedOn: string
  partnerRequired?: boolean
  /** The money was settled with this partner. */
  partnerFixed?: boolean
}) {
  const { t, i18n } = useTranslation()
  const origins = useGrantOrigins(universityId)
  const agreements = origins.data?.find((o) => o.id === draft.partnerId)?.agreements ?? []
  const set = (patch: Partial<TermsDraft>) => onChange({ ...draft, ...patch })
  const day = (iso: string) => formatDate(iso, i18n.language, { withYear: true })
  return (
    <>
      <div className="field-row">
        <label className="field">
          <span>{t('grants.fields.partner')}</span>
          <select
            name="partnerId"
            required={partnerRequired}
            disabled={partnerFixed}
            value={draft.partnerId}
            onChange={(e) => set({ partnerId: e.target.value, agreementId: '' })}
          >
            <option value="">—</option>
            {(origins.data ?? []).map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
        {draft.partnerId && (
          <label className="field">
            <span>{t('grants.fields.agreement')}</span>
            <select name="agreementId" value={draft.agreementId} onChange={(e) => set({ agreementId: e.target.value })}>
              <option value="">{agreements.length === 0 && universityId ? t('grants.noAgreement') : '—'}</option>
              {agreements.map((a) => (
                <option key={a.id} value={a.id}>
                  {t('grants.agreementVersion', { version: a.version })} · {day(a.effectiveFrom)}
                  {a.endsOn && ` – ${day(a.endsOn)}`}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      <label className="field">
        <span>{t('grants.fields.reference')}</span>
        <input name="sourceReference" maxLength={500} value={draft.sourceReference} onChange={(e) => set({ sourceReference: e.target.value })} />
      </label>
      <label className="field">
        <span>{t('grants.fields.faculties')}</span>
        <input name="faculties" maxLength={500} value={draft.faculties} onChange={(e) => set({ faculties: e.target.value })} />
      </label>
      <label className="field">
        <span>{t('grants.fields.exceptions')}</span>
        <input name="exceptions" maxLength={500} value={draft.exceptions} onChange={(e) => set({ exceptions: e.target.value })} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('grants.fields.language')}</span>
          <input name="language" maxLength={500} value={draft.language} onChange={(e) => set({ language: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('grants.fields.validUntil')}</span>
          <input name="validUntil" type="date" min={receivedOn} value={draft.validUntil} onChange={(e) => set({ validUntil: e.target.value })} />
        </label>
      </div>
      <label className="field">
        <span>{t('grants.fields.allowedAttempts')}</span>
        <input
          name="allowedAttempts"
          inputMode="numeric"
          dir="ltr"
          maxLength={3}
          value={draft.allowedAttempts}
          onChange={(e) => set({ allowedAttempts: e.target.value })}
        />
      </label>
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" maxLength={1000} value={draft.note} onChange={(e) => set({ note: e.target.value })} />
      </label>
    </>
  )
}
