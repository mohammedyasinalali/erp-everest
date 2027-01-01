import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import CashSource from '../../components/CashSource'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { formatDate, formatMoney, isolated, todayIso, type Currency } from '../../lib/format'
import { useAdvanceCash, useAttachAgreement, useRemoveFunding, useSaveFunding, useStudentFunding } from '../../studentServices/api'
import { amountOrZero, serviceError, serviceProblem } from '../../studentServices/text'
import type { CashbackLine, FundingRow } from '../../studentServices/types'
import type { EnrollmentView, StudentInstallment } from '../../students/types'
import { useAssignees } from '../../tasks/api'
import { noCashSource } from '../../treasury/types'

interface Target {
  enrollment: EnrollmentView
  installment: StudentInstallment
  split: FundingRow | null
}

/**
 * How each installment is covered (R02-04): what the student put in, the approved cashback and Everest's advance, kept
 * apart, with what's still owed to the university. The advance goes out of the treasury and the student owes it back.
 */
export default function StudentFundingCard({ studentId, enrollments }: { studentId: string; enrollments: EnrollmentView[] }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const manage = can(state.user, 'funding.manage')
  const query = useStudentFunding(studentId)
  const remove = useRemoveFunding()
  const attach = useAttachAgreement()
  const [editing, setEditing] = useState<Target | null>(null)
  const [removing, setRemoving] = useState<FundingRow | null>(null)
  const [error, setError] = useState<string | null>(null)
  const money = (amount: number, currency: Currency) => <bdi>{formatMoney({ amount, currency }, lang)}</bdi>
  const installments = enrollments.flatMap((e) => e.installments.map((i) => ({ enrollment: e, installment: i })))

  if (installments.length === 0) return null

  return (
    <section className="card" aria-labelledby="student-funding">
      <div className="pane-head">
        <h2 id="student-funding">{t('funding.title')}</h2>
      </div>
      <p className="muted">{t('funding.subtitle')}</p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <QueryState query={query}>
        {(view) => (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('funding.installment')}</th>
                  <th>{t('funding.amount')}</th>
                  <th>{t('funding.student')}</th>
                  <th>{t('funding.cashback')}</th>
                  <th>{t('funding.advance')}</th>
                  <th>{t('funding.university')}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {installments.map(({ enrollment, installment }) => {
                  const split = view.rows.find((r) => r.installmentId === installment.id) ?? null
                  const currency = installment.amount.currency
                  return (
                    <tr key={installment.id}>
                      <td>
                        {enrollment.university.name} · {installment.number}
                        <div className="muted">{formatDate(installment.dueOn, lang, { withYear: true })}</div>
                      </td>
                      <td>{money(installment.amount.amount, currency)}</td>
                      {split ? (
                        <>
                          <td>{money(split.studentShare, currency)}</td>
                          <td>{money(split.cashback, currency)}</td>
                          <td>
                            {money(split.advance, currency)}
                            {split.advance > 0 && (
                              <div className="muted">
                                {t('funding.owed', { amount: isolated(formatMoney({ amount: split.advanceOwed ?? 0, currency }, lang)) })}
                                {split.advanceDueOn && ` · ${formatDate(split.advanceDueOn, lang, { withYear: true })}`}
                              </div>
                            )}
                            {split.advanceLate && <span className="pill rejected">{t('funding.late')}</span>}
                            {split.responsible && <div className="muted">{split.responsible.name}</div>}
                            {split.guarantors && <div className="muted">{t('funding.guarantorsShort', { names: split.guarantors })}</div>}
                            {split.agreement && (
                              <div>
                                <a href={fileUrl(split.agreement.id)} target="_blank" rel="noreferrer">
                                  {t('funding.agreement')}
                                </a>
                              </div>
                            )}
                          </td>
                          <td>
                            <strong>{money(split.universityRemaining, currency)}</strong>
                          </td>
                        </>
                      ) : (
                        <td colSpan={4} className="muted">
                          {enrollment.cancelled ? t('students.enrollment.cancelled') : t('funding.notSplit')}
                        </td>
                      )}
                      <td>
                        {manage && (
                          <div className="actions">
                            {!enrollment.cancelled && (
                              <button type="button" className="btn sm" onClick={() => setEditing({ enrollment, installment, split })}>
                                {split ? t('common.edit') : t('funding.split')}
                              </button>
                            )}
                            {split && split.advance > 0 && (
                              <label className="btn sm">
                                {t('funding.attach')}
                                <input
                                  type="file"
                                  hidden
                                  accept="application/pdf,image/*"
                                  aria-label={t('funding.attach')}
                                  onChange={(ev) => {
                                    const file = ev.target.files?.[0]
                                    if (!file) return
                                    setError(null)
                                    attach.mutate({ installmentId: installment.id, file }, { onError: (e) => setError(serviceError(e, t)) })
                                  }}
                                />
                              </label>
                            )}
                            {/* Removing a split whose advance stands cancels a debt: only who may do that is offered it. */}
                            {split?.canRemove && (
                              <button type="button" className="btn sm" onClick={() => setRemoving(split)}>
                                {t('funding.remove')}
                              </button>
                            )}
                          </div>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}
      </QueryState>

      {editing && (
        <FundingDialog
          target={editing}
          cashback={query.data?.cashback.find((c) => c.enrollmentId === editing.enrollment.id && c.currency === editing.installment.amount.currency)}
          onClose={() => setEditing(null)}
        />
      )}
      {removing && (
        <Dialog
          open
          danger
          title={t('funding.removeTitle', { number: removing.installmentNumber, university: removing.university })}
          subtitle={removing.advance > 0 ? t('funding.removeAdvance') : undefined}
          submitLabel={t('funding.remove')}
          submitting={remove.isPending}
          onClose={() => setRemoving(null)}
          onSubmit={() =>
            remove.mutate(removing.installmentId, {
              onSuccess: () => setRemoving(null),
              onError: (e) => {
                setRemoving(null)
                setError(serviceError(e, t))
              },
            })
          }
        />
      )}
    </section>
  )
}

function FundingDialog({ target, cashback, onClose }: { target: Target; cashback: CashbackLine | undefined; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const save = useSaveFunding()
  const assignees = useAssignees()
  const { split, installment, enrollment } = target
  const currency = installment.amount.currency
  const [student, setStudent] = useState(split ? String(split.studentShare) : '')
  const [cash, setCash] = useState(split ? String(split.cashback) : '')
  const [advance, setAdvance] = useState(split ? String(split.advance) : '')
  const [dueOn, setDueOn] = useState(split?.advanceDueOn ?? '')
  const [responsibleId, setResponsibleId] = useState(split?.responsible?.id ?? '')
  const [guarantors, setGuarantors] = useState(split?.guarantors ?? '')
  const [note, setNote] = useState(split?.note ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const owed = split?.advanceObligationId != null
  const { state } = useAuth()
  const pays = can(state.user, 'treasury.record')
  const [source, setSource] = useState(noCashSource)
  const [takenBy, setTakenBy] = useState('')
  const newAdvance = !owed && (amountOrZero(advance) ?? 0) > 0
  // Who took the money is said with the payment this step posts: one already in the treasury says it there.
  const posts = newAdvance && source.locationId !== ''
  const cashFrom = useAdvanceCash(installment.id, pays && newAdvance)
  const parts = [student, cash, advance].map(amountOrZero)
  const remaining = parts.every((p) => p !== null) ? installment.amount.amount - parts.reduce<number>((a, p) => a + (p ?? 0), 0) : null
  const available = cashback ? cashback.approved - cashback.used + (split?.cashback ?? 0) : 0
  const fmt = (amount: number) => isolated(formatMoney({ amount, currency }, i18n.language))
  const partWrong = (part: number | null) =>
    part === null
      ? t('services.errors.amount')
      : part > 0 && remaining !== null && remaining < 0 && t('funding.errors.over', { amount: fmt(installment.amount.amount) })

  function submit() {
    const [s, c, a] = parts
    if (s === null || c === null || a === null) return
    save.mutate(
      {
        installmentId: installment.id,
        studentShare: s,
        cashback: c,
        advance: a,
        advanceDueOn: a > 0 ? dueOn : null,
        responsibleId: responsibleId || null,
        guarantors: guarantors.trim() || null,
        note: note.trim() || null,
        locationId: (newAdvance && source.locationId) || null,
        movementId: (newAdvance && source.movementId) || null,
        usdRate: newAdvance && source.locationId && currency !== 'USD' ? Number(source.rate) : null,
        actualRecipient: (posts && takenBy.trim()) || null,
      },
      { onSuccess: onClose, onError: (e) => setProblem(serviceProblem(e, t)) },
    )
  }

  return (
    <Dialog
      open
      title={t('funding.dialogTitle', { number: installment.number, university: enrollment.university.name })}
      subtitle={t('funding.dialogSubtitle', { amount: fmt(installment.amount.amount) })}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      check={() => ({ studentShare: partWrong(parts[0]), cashback: partWrong(parts[1]), advance: !owed && partWrong(parts[2]) })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('funding.student')}</span>
        <input name="studentShare" inputMode="decimal" placeholder="0" value={student} onChange={(e) => setStudent(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('funding.cashback')}</span>
        <input name="cashback" inputMode="decimal" placeholder="0" value={cash} disabled={available <= 0 && !split?.cashback} onChange={(e) => setCash(e.target.value)} />
        <small className="muted">{available > 0 ? t('funding.cashbackAvailable', { amount: fmt(available) }) : t('funding.noCashback')}</small>
      </label>
      {/* Finance pays the advance out of the treasury: nobody else is offered one. */}
      {(pays || owed) && (
        <label className="field">
          <span>{t('funding.advance')}</span>
          <input name="advance" inputMode="decimal" placeholder="0" value={advance} disabled={owed} onChange={(e) => setAdvance(e.target.value)} />
          <small className="muted">
            {owed ? t(split?.canRemove ? 'funding.advanceFixed' : 'funding.advanceFixedAsk') : t('funding.advanceNote')}
          </small>
        </label>
      )}
      {(amountOrZero(advance) ?? 0) > 0 && (
        <>
          {newAdvance && (
            <CashSource
              label={t('funding.from')}
              currency={currency}
              locations={cashFrom.data?.locations ?? []}
              movements={cashFrom.data?.payments ?? []}
              value={source}
              onChange={setSource}
            />
          )}
          {posts && (
            <label className="field">
              <span>{t('funding.takenBy')}</span>
              <input name="actualRecipient" maxLength={200} value={takenBy} onChange={(e) => setTakenBy(e.target.value)} />
            </label>
          )}
          <label className="field">
            <span>{t('funding.dueOn')}</span>
            <input name="advanceDueOn" type="date" required min={todayIso()} disabled={owed} value={dueOn} onChange={(e) => setDueOn(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('funding.responsible')}</span>
            <select name="responsibleId" value={responsibleId} onChange={(e) => setResponsibleId(e.target.value)}>
              <option value="">{t('funding.responsibleDefault')}</option>
              {(assignees.data ?? []).map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('funding.guarantors')}</span>
            <input name="guarantors" maxLength={500} value={guarantors} onChange={(e) => setGuarantors(e.target.value)} />
          </label>
        </>
      )}
      <label className="field">
        <span>{t('services.note')}</span>
        <textarea name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
      <p className={remaining !== null && remaining < 0 ? 'notice' : 'muted'}>
        {remaining === null ? t('funding.errors.parts') : t('funding.remaining', { amount: fmt(remaining) })}
      </p>
    </Dialog>
  )
}
