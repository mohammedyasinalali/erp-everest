import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { useAnswerAttempt, useRemoveAttempt, useTryGrant } from '../../grants/api'
import { grantProblem } from '../../grants/sale'
import type { GrantAttempt, GrantAttemptOutcome, GrantDetail } from '../../grants/types'
import { formatDate, todayIso } from '../../lib/format'

const pill: Record<GrantAttemptOutcome, string> = { Waiting: 'pill warn', Accepted: 'pill ok', Refused: 'pill rejected', Dropped: 'pill muted' }

/** The attempts to use a sold grant for a student, against how many its agreement allows (R06-03). */
export default function AttemptsCard({ d }: { d: GrantDetail }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const remove = useRemoveAttempt()
  const [trying, setTrying] = useState(false)
  const [answering, setAnswering] = useState<GrantAttempt | null>(null)
  const manages = can(state.user, 'grants.manage')
  const date = (iso: string) => formatDate(iso, i18n.language, { withYear: true })
  const left = d.allowedAttempts === null ? null : Math.max(0, d.allowedAttempts - d.attemptsUsed)
  const sale = d.grant.sale
  // Sold, not issued, and nothing waits for the university's answer.
  const free = d.grant.status === 'Sold' && sale?.issuance !== 'Issued' && !d.attempts.some((a) => a.outcome === 'Waiting')
  const open = free && left !== 0 && !d.grant.expired
  if (d.attempts.length === 0 && d.grant.status !== 'Sold') return null

  return (
    <section className="card" aria-labelledby="g-attempts">
      <h2 id="g-attempts">{t('grants.attempts.title')}</h2>
      <p className="muted">
        {d.allowedAttempts === null
          ? t('grants.attempts.noLimit')
          : t('grants.attempts.used', { used: d.attemptsUsed, allowed: d.allowedAttempts })}
      </p>
      {d.attempts.length === 0 ? (
        <p className="empty">{t('grants.attempts.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th>{t('grants.attempts.on')}</th>
                <th>{t('grants.attempts.student')}</th>
                <th>{t('grants.attempts.answer')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {d.attempts.map((a) => (
                <tr key={a.id}>
                  <td>
                    {date(a.on)}
                    {a.recordedBy && <small className="muted"> · {a.recordedBy}</small>}
                  </td>
                  <td>
                    <bdi>{a.applicationCode ?? '—'}</bdi>
                    {a.student && <small className="muted"> · {a.student}</small>}
                  </td>
                  <td>
                    <span className={pill[a.outcome]}>{t(`grants.attempts.outcomes.${a.outcome}`)}</span>
                    <small className="muted">
                      {a.answeredOn && ` ${date(a.answeredOn)}`}
                      {a.note && (
                        <>
                          {' · '}
                          <bdi>{a.note}</bdi>
                        </>
                      )}
                    </small>
                  </td>
                  <td>
                    {manages && a.outcome === 'Waiting' && (
                      <span className="inline-actions">
                        <button type="button" className="btn small" onClick={() => setAnswering(a)}>
                          {t('grants.attempts.record')}
                        </button>
                        <button type="button" className="btn small" disabled={remove.isPending} onClick={() => remove.mutate(a.id)}>
                          {t('grants.attempts.remove')}
                        </button>
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {remove.isError && (
        <p className="notice" role="alert">
          {t('grants.errors.fields.attempt')}
        </p>
      )}
      {manages && open && (
        <button type="button" className="btn" onClick={() => setTrying(true)}>
          {t('grants.attempts.add')}
        </button>
      )}
      {free && left === 0 && <p className="notice">{t('grants.attempts.noneLeft')}</p>}
      {trying && <TryDialog d={d} onClose={() => setTrying(false)} />}
      {answering && <AnswerDialog attempt={answering} onClose={() => setAnswering(null)} />}
    </section>
  )
}

function TryDialog({ d, onClose }: { d: GrantDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const attempt = useTryGrant(d.grant.id)
  const [application, setApplication] = useState(d.grant.sale?.applicationCode ?? '')
  const [on, setOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('grants.attempts.add')}
      subtitle={t('grants.attempts.addNote')}
      submitLabel={t('common.save')}
      submitting={attempt.isPending}
      problem={problem}
      onSubmit={() =>
        attempt.mutate(
          { application: application.trim(), on, note: note.trim() || null },
          { onSuccess: onClose, onError: (e) => setProblem(grantProblem(e, t, { on: t('grants.errors.attemptDate') })) },
        )
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('grants.sell.applicationRequired')}</span>
        <input name="application" dir="ltr" required maxLength={40} value={application} onChange={(e) => setApplication(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.attempts.on')}</span>
        <input name="on" type="date" required min={d.grant.sale?.soldOn} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function AnswerDialog({ attempt, onClose }: { attempt: GrantAttempt; onClose: () => void }) {
  const { t } = useTranslation()
  const answer = useAnswerAttempt(attempt.id)
  const [accepted, setAccepted] = useState(true)
  const [on, setOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('grants.attempts.record')}
      subtitle={t('grants.attempts.recordNote')}
      submitLabel={t('common.save')}
      submitting={answer.isPending}
      problem={problem}
      onSubmit={() =>
        answer.mutate(
          { accepted, on, note: note.trim() || null },
          { onSuccess: onClose, onError: (e) => setProblem(grantProblem(e, t, { on: t('grants.errors.answerDate') })) },
        )
      }
      onClose={onClose}
    >
      <fieldset className="field">
        <legend>{t('grants.attempts.answer')}</legend>
        <div className="checks">
          {[true, false].map((yes) => (
            <label key={String(yes)}>
              <input type="radio" name="accepted" checked={accepted === yes} onChange={() => setAccepted(yes)} />
              {t(`grants.attempts.outcomes.${yes ? 'Accepted' : 'Refused'}`)}
            </label>
          ))}
        </div>
      </fieldset>
      <label className="field">
        <span>{t('grants.attempts.answeredOn')}</span>
        <input name="on" type="date" required min={attempt.on} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{accepted ? t('grants.fields.note') : t('grants.attempts.why')}</span>
        <input name="note" required={!accepted} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
