import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAgents } from '../../agents/api'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { useApplicationDisputes, useOpenDispute } from '../../disputes/api'
import type { ClaimantKind, DisputeView } from '../../disputes/types'
import { disputeProblem } from '../../disputes/text'
import { ClaimsTable, ProtectionNote, ResolveDialog } from '../../disputes/ui'
import { formatDate, todayIso } from '../../lib/format'
import { useAssignees } from '../../tasks/api'

/**
 * Two sources claiming this application (R03-03): every claim is kept, the agent's commission waits, and the sales
 * manager (or, with an agent involved, the deputy or the CEO) picks one.
 */
export default function DisputesCard({ applicationId }: { applicationId: string }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const user = state.user
  const mayOpen =
    user?.role === 'Admin' ||
    (['admissions.process', 'commissions.manage', 'leads.all', 'agents.transfer', 'agents.approve_transfer'] as const).some((p) =>
      can(user, p),
    )
  const query = useApplicationDisputes(applicationId)
  const [opening, setOpening] = useState(false)
  const [resolving, setResolving] = useState<DisputeView | null>(null)

  return (
    <section className="card" aria-labelledby="app-disputes">
      <div className="pane-head">
        <h2 id="app-disputes">{t('disputes.title')}</h2>
        {mayOpen && (
          <button type="button" className="btn" onClick={() => setOpening(true)}>
            {t('disputes.open')}
          </button>
        )}
      </div>
      <QueryState query={query}>
        {(disputes) =>
          disputes.length === 0 ? (
            <p className="empty">{t('disputes.none')}</p>
          ) : (
            disputes.map((d) => (
              <div key={d.id} style={{ marginBottom: '1rem' }}>
                <p>
                  <span className={`pill ${d.status === 'Open' ? 'warn' : 'ok'}`}>{t(`disputes.status.${d.status}`)}</span>{' '}
                  {t(`disputes.authority.${d.authority}`)}
                  {d.note && <span dir="auto"> · {d.note}</span>}
                </p>
                {d.status === 'Open' && (
                  <p className="notice" role="status">
                    {t('disputes.held')}
                  </p>
                )}
                <ProtectionNote dispute={d} />
                <ClaimsTable dispute={d} />
                {d.decision && (
                  <p>
                    {t('disputes.decidedBy', {
                      name: d.resolvedBy?.name ?? '',
                      date: d.resolvedAt ? formatDate(d.resolvedAt.slice(0, 10), i18n.language, { withYear: true }) : '',
                    })}{' '}
                    <span dir="auto">{d.decision}</span>
                  </p>
                )}
                {d.canResolve && (
                  <div className="actions" style={{ justifyContent: 'flex-start' }}>
                    <button type="button" className="btn primary" onClick={() => setResolving(d)}>
                      {t('disputes.resolve')}
                    </button>
                  </div>
                )}
              </div>
            ))
          )
        }
      </QueryState>
      {mayOpen && <OpenDialog applicationId={applicationId} open={opening} onClose={() => setOpening(false)} />}
      <ResolveDialog dispute={resolving} onClose={() => setResolving(null)} />
    </section>
  )
}

function OpenDialog({ applicationId, open, onClose }: { applicationId: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useOpenDispute(applicationId)
  const [kind, setKind] = useState<ClaimantKind>('Agent')
  const agents = useAgents('All', '', { enabled: open && kind === 'Agent' })
  const people = useAssignees({ enabled: open && kind === 'Consultant' })
  const [claimantId, setClaimantId] = useState('')
  const [submittedOn, setSubmittedOn] = useState('')
  const [incumbentOn, setIncumbentOn] = useState('')
  const [evidence, setEvidence] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setKind('Agent')
      setClaimantId('')
      setSubmittedOn('')
      setIncumbentOn('')
      setEvidence('')
      setNote('')
      setProblem(null)
    }
  }

  const options =
    kind === 'Agent'
      ? (agents.data ?? []).filter((a) => !a.limited).map((a) => ({ id: a.id, name: a.fullName }))
      : (people.data ?? []).map((p) => ({ id: p.id, name: p.name }))

  function submit() {
    save.mutate(
      {
        claimantKind: kind,
        claimantId,
        submittedOn,
        evidence: evidence.trim() || null,
        incumbentSubmittedOn: incumbentOn || null,
        note: note.trim() || null,
      },
      { onSuccess: onClose, onError: (err) => setProblem(disputeProblem(err, t)) },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('disputes.openTitle')}
      submitLabel={t('disputes.openSubmit')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <p className="muted">{t('disputes.openHint')}</p>
      <label className="field">
        <span>{t('disputes.kind')}</span>
        <select
          name="claimantKind"
          value={kind}
          onChange={(e) => {
            setKind(e.target.value as ClaimantKind)
            setClaimantId('')
          }}
        >
          <option value="Agent">{t('disputes.kinds.Agent')}</option>
          <option value="Consultant">{t('disputes.kinds.Consultant')}</option>
        </select>
      </label>
      <label className="field">
        <span>{t('disputes.claimant')}</span>
        <select name="claimantId" required value={claimantId} onChange={(e) => setClaimantId(e.target.value)}>
          <option value="">{t('disputes.choose')}</option>
          {options.map((o) => (
            <option key={o.id} value={o.id}>
              {o.name}
            </option>
          ))}
        </select>
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('disputes.submittedOn')}</span>
          <input name="submittedOn" type="date" required max={todayIso()} value={submittedOn} onChange={(e) => setSubmittedOn(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('disputes.incumbentSubmittedOn')}</span>
          <input name="incumbentSubmittedOn" type="date" max={todayIso()} value={incumbentOn} onChange={(e) => setIncumbentOn(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('disputes.evidence')}</span>
        <input name="evidence" dir="auto" maxLength={1000} value={evidence} onChange={(e) => setEvidence(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('disputes.note')}</span>
        <textarea name="note" dir="auto" maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
