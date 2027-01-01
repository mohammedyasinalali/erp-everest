import { useState, type ReactNode } from 'react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import {
  assetKinds,
  useAddAsset,
  useAssets,
  useDeparture,
  useDepartureAction,
  useOpenDeparture,
  useReturnAsset,
  type AssetKind,
  type AssetRow,
  type DepartureAction,
  type DepartureMoney,
  type DepartureView,
} from '../../employees/departure'
import type { EmployeeProfile } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { endOfCompanyDay, formatDate, formatMoney, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAssignees } from '../../tasks/api'

const codes = [
  'already_left',
  'departure_open',
  'departure_closed',
  'own_departure',
  'own_asset',
  'ceo_only',
  'last_admin',
  'no_account',
  'not_decided',
  'not_settled',
  'already_returned',
]

function departureRefusal(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError && err.code && codes.includes(err.code)) return { text: t(`departure.errors.${err.code}`) }
  return refused(err, t, {
    givenOn: t('departure.errors.givenOn'),
    lastDay: t('employees.errors.leftOn'),
    // Closing: the hire date moved past the last day meanwhile.
    leftOn: t('employees.errors.leftOn'),
    handoverUntil: t('departure.errors.handoverUntil'),
    permissions: t('departure.errors.permissions'),
    toUserId: t('departure.errors.toUserId'),
  })
}

/**
 * What the employee holds and their leaving (R09-04): devices, outside accounts and keys; then, when they leave, the
 * management's decision on the account (stop, or a narrow and temporary handover) and the settlement before closing.
 */
export default function DepartureCard({ employee }: { employee: EmployeeProfile }) {
  return (
    <>
      <AssetsCard employee={employee} />
      <LeavingCard employee={employee} />
    </>
  )
}

function AssetsCard({ employee: e }: { employee: EmployeeProfile }) {
  const { t, i18n } = useTranslation()
  const me = useAuth().state.user?.id
  // What one gave back is confirmed by someone else.
  const own = e.userId !== null && e.userId === me
  const assets = useAssets(e.id)
  const [adding, setAdding] = useState(false)
  const [returning, setReturning] = useState<AssetRow | null>(null)
  const date = (d: string) => formatDate(d, i18n.language, { withYear: true })

  return (
    <section className="card" aria-labelledby="employee-assets">
      <div className="pane-head">
        <h2 id="employee-assets">{t('departure.assets.title')}</h2>
        {e.status !== 'Left' && (
          <button type="button" className="btn" onClick={() => setAdding(true)}>
            + {t('departure.assets.add')}
          </button>
        )}
      </div>
      <QueryState query={assets}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="empty">{t('departure.assets.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th>{t('departure.assets.name')}</th>
                    <th>{t('departure.assets.kind')}</th>
                    <th>{t('departure.assets.identifier')}</th>
                    <th>{t('departure.assets.givenOn')}</th>
                    <th>{t('departure.assets.state')}</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {rows.map((a) => (
                    <tr key={a.id}>
                      <td dir="auto">{a.name}</td>
                      <td>{t(`departure.assets.kinds.${a.kind}`)}</td>
                      <td>
                        <bdi>{a.identifier ?? '—'}</bdi>
                      </td>
                      <td>{date(a.givenOn)}</td>
                      <td>
                        {a.returnedOn ? (
                          <>
                            <span className="pill ok">{t('departure.assets.returnedOn', { date: date(a.returnedOn) })}</span>
                            {a.returnNote && (
                              <div className="muted" dir="auto">
                                {a.returnNote}
                              </div>
                            )}
                          </>
                        ) : (
                          <span className="pill warn">{t('departure.assets.held')}</span>
                        )}
                      </td>
                      <td>
                        {!a.returnedOn && !own && (
                          <button
                            type="button"
                            className="btn"
                            aria-label={t('departure.assets.returnNamed', { name: a.name })}
                            onClick={() => setReturning(a)}
                          >
                            {t('departure.assets.takeBack')}
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )
        }
      </QueryState>
      <AddAssetDialog employeeId={e.id} open={adding} onClose={() => setAdding(false)} />
      <ReturnAssetDialog employeeId={e.id} asset={returning} onClose={() => setReturning(null)} />
    </section>
  )
}

function AddAssetDialog({ employeeId, open, onClose }: { employeeId: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const add = useAddAsset(employeeId)
  const [kind, setKind] = useState<AssetKind>('Device')
  const [name, setName] = useState('')
  const [identifier, setIdentifier] = useState('')
  const [givenOn, setGivenOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setKind('Device')
      setName('')
      setIdentifier('')
      setGivenOn(todayIso())
      setNote('')
      setProblem(null)
    }
  }

  function submit() {
    add.mutate(
      { kind, name: name.trim(), identifier: identifier.trim() || null, givenOn: givenOn || null, note: note.trim() || null },
      { onSuccess: onClose, onError: (err) => setProblem(departureRefusal(err, t)) },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('departure.assets.add')}
      subtitle={t('departure.assets.addHint')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('departure.assets.kind')}</span>
        <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as AssetKind)}>
          {assetKinds.map((k) => (
            <option key={k} value={k}>
              {t(`departure.assets.kinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('departure.assets.name')}</span>
        <input name="name" required dir="auto" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.assets.identifier')}</span>
        <input name="identifier" dir="auto" maxLength={200} value={identifier} onChange={(e) => setIdentifier(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.assets.givenOn')}</span>
        <input name="givenOn" type="date" max={todayIso()} value={givenOn} onChange={(e) => setGivenOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.note')}</span>
        <input name="note" dir="auto" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function ReturnAssetDialog({ employeeId, asset, onClose }: { employeeId: string; asset: AssetRow | null; onClose: () => void }) {
  const { t } = useTranslation()
  const giveBack = useReturnAsset(employeeId)
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState(asset)

  if (asset !== shown) {
    setShown(asset)
    if (asset) {
      setNote('')
      setProblem(null)
    }
  }

  return (
    <Dialog
      open={asset !== null}
      title={t('departure.assets.returnTitle', { name: asset?.name ?? '' })}
      subtitle={t('departure.assets.returnHint')}
      submitLabel={t('departure.assets.takeBack')}
      submitting={giveBack.isPending}
      problem={problem}
      onSubmit={() =>
        asset && giveBack.mutate({ id: asset.id, note: note.trim() || null }, { onSuccess: onClose, onError: (err) => setProblem(departureRefusal(err, t)) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('departure.note')}</span>
        <input name="note" dir="auto" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

type Step = 'decide' | 'reassign' | 'students' | 'complete' | 'cancel'

function LeavingCard({ employee: e }: { employee: EmployeeProfile }) {
  const { t, i18n } = useTranslation()
  const query = useDeparture(e.id)
  const user = useAuth().state.user
  const me = user?.id
  const own = e.userId !== null && e.userId === me
  const [opening, setOpening] = useState(false)
  const [step, setStep] = useState<Step | null>(null)
  const date = (d: string) => formatDate(d, i18n.language, { withYear: true })
  const when = (iso: string) => new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))

  return (
    <section className="card" aria-labelledby="employee-departure">
      <QueryState query={query}>
        {(d) => {
          const open = d?.status === 'Open'
          return (
            <>
              <div className="pane-head">
                <h2 id="employee-departure">{t('departure.title')}</h2>
                {!open && e.status !== 'Left' && e.canHandleLeaving && (
                  <button type="button" className="btn" onClick={() => setOpening(true)}>
                    {t('departure.open')}
                  </button>
                )}
              </div>
              {/* Why there is nothing to press: it is someone else's to handle. */}
              {!e.canHandleLeaving && e.status !== 'Left' && <p className="muted">{t(own ? 'departure.notYours' : 'departure.ceoHandles')}</p>}
              {!d ? (
                <p className="empty">{t('departure.none')}</p>
              ) : (
                <>
                  <p>
                    <span className={`pill ${open ? 'warn' : d.status === 'Completed' ? 'ok' : 'muted'}`}>
                      {t(`departure.status.${d.status}`)}
                    </span>{' '}
                    {t('departure.lastDay', { date: date(d.lastDay) })}
                    {d.reason && <span dir="auto"> · {d.reason}</span>}
                  </p>
                  {(open || d.decision !== 'Pending') && (
                    <p>
                      <strong>{t('departure.account')}</strong>{' '}
                      {d.decision === 'Handover' && d.handoverUntil
                        ? t(d.handoverOver ? 'departure.decisions.HandoverOver' : 'departure.decisions.Handover', { date: when(d.handoverUntil) })
                        : t(`departure.decisions.${d.decision}`)}
                      {d.decisionNote && <span dir="auto"> · {d.decisionNote}</span>}
                    </p>
                  )}
                  {d.decision === 'Handover' && d.handoverPermissions.length > 0 && (
                    <ul>
                      {d.handoverPermissions.map((p) => (
                        <li key={p}>{t(`permissions.${p}`, { defaultValue: p })}</li>
                      ))}
                    </ul>
                  )}
                  {open && <Checklist departure={d} />}
                  {d.settlementNote && (
                    <p dir="auto" className="muted">
                      {d.settlementNote}
                    </p>
                  )}
                  {open && (
                    <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 16 }}>
                      {e.canHandleLeaving && (
                        <button type="button" className={`btn ${d.decision === 'Pending' ? 'primary' : ''}`} onClick={() => setStep('decide')}>
                          {t(d.decision === 'Pending' ? 'departure.decide' : 'departure.changeDecision')}
                        </button>
                      )}
                      {d.checklist.openTasks.length > 0 && (
                        <button type="button" className="btn" onClick={() => setStep('reassign')}>
                          {t('departure.reassign')}
                        </button>
                      )}
                      {d.checklist.students > 0 && (
                        <button type="button" className="btn" onClick={() => setStep('students')}>
                          {t('departure.reassignStudents')}
                        </button>
                      )}
                      {e.canHandleLeaving && (
                        <>
                          <button
                            type="button"
                            className="btn primary"
                            disabled={d.decision === 'Pending' || !(d.checklist.settled || (onlyOwes(d) && can(user, 'payroll.approve')))}
                            onClick={() => setStep('complete')}
                          >
                            {t('departure.complete')}
                          </button>
                          <button type="button" className="btn danger" onClick={() => setStep('cancel')}>
                            {t('departure.cancel')}
                          </button>
                        </>
                      )}
                    </div>
                  )}
                  {open && <StepDialogs employeeId={e.id} departure={d} step={step} onClose={() => setStep(null)} />}
                </>
              )}
            </>
          )
        }}
      </QueryState>
      <OpenDialog employee={e} open={opening} onClose={() => setOpening(false)} />
    </section>
  )
}

/** Nothing is left with them but money they owe the company: the CEO alone closes then, in writing (R09-04). */
function onlyOwes(d: DepartureView) {
  const c = d.checklist
  return c.owesCompany > 0 && c.assetsHeld.length === 0 && c.openTasks.length === 0 && c.cashLocations.length === 0
}

function Checklist({ departure: d }: { departure: DepartureView }) {
  const { t, i18n } = useTranslation()
  const c = d.checklist
  const names = (list: string[]) => (list.length > 0 ? list.join('، ') : null)
  // The figures come only to whoever sees the treasury, so the link is theirs to follow.
  const money = (rows: DepartureMoney[] | null) =>
    rows && rows.length > 0
      ? rows.map((m, i) => (
          <span key={m.id}>
            {i > 0 && '، '}
            <Link to={`/treasury/obligations/${m.id}`}>{m.reason}</Link> <bdi>{formatMoney({ amount: m.balance, currency: m.currency }, i18n.language)}</bdi>
          </span>
        ))
      : null
  const line = (done: boolean, text: string, items: ReactNode = null) => (
    <li style={{ marginBottom: 8 }}>
      <span className={`pill ${done ? 'ok' : 'warn'}`}>{t(done ? 'departure.checklist.done' : 'departure.checklist.pending')}</span> {text}
      {items && (
        <div className="muted" dir="auto" style={{ marginInlineStart: 8, marginTop: 4 }}>
          {items}
        </div>
      )}
    </li>
  )
  return (
    <>
      <h3>{t('departure.checklist.title')}</h3>
      <ul style={{ listStyle: 'none', paddingInlineStart: 0 }}>
        {line(
          c.assetsHeld.length === 0,
          t('departure.checklist.assets', { count: c.assetsHeld.length }),
          names(c.assetsHeld.map((a) => a.name)),
        )}
        {line(
          c.openTasks.length === 0,
          t('departure.checklist.tasks', { count: c.openTasks.length }),
          names(c.openTasks.map((x) => x.name)),
        )}
        {line(
          c.cashLocations.length === 0,
          t('departure.checklist.cash', { count: c.cashLocations.length }),
          names(c.cashLocations.map((x) => x.name)),
        )}
        {line(c.students === 0, t('departure.checklist.students', { count: c.students }))}
        {line(c.owesCompany === 0, t('departure.checklist.owes', { count: c.owesCompany }), money(c.owedByThem))}
      </ul>
      {c.owesCompany > 0 && <p className="muted">{t('departure.checklist.owesNote')}</p>}
      {c.owedToThem && c.owedToThem.length > 0 && (
        <p className="muted" dir="auto">
          {t('departure.checklist.due')} {money(c.owedToThem)}
        </p>
      )}
      {c.extraPermissions > 0 && <p className="muted">{t('departure.checklist.extraPermissions', { count: c.extraPermissions })}</p>}
    </>
  )
}

function OpenDialog({ employee: e, open, onClose }: { employee: EmployeeProfile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const start = useOpenDeparture(e.id)
  const [lastDay, setLastDay] = useState(todayIso())
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setLastDay(todayIso())
      setReason('')
      setProblem(null)
    }
  }

  return (
    <Dialog
      open={open}
      title={t('departure.openTitle', { name: e.fullName })}
      subtitle={t('departure.openHint')}
      submitLabel={t('departure.open')}
      submitting={start.isPending}
      problem={problem}
      onSubmit={() =>
        start.mutate({ lastDay, reason: reason.trim() || null }, { onSuccess: onClose, onError: (err) => setProblem(departureRefusal(err, t)) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('departure.lastDayLabel')}</span>
        <input name="lastDay" type="date" required min={e.hiredOn} value={lastDay} onChange={(ev) => setLastDay(ev.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.reason')}</span>
        <input name="reason" dir="auto" maxLength={1000} value={reason} onChange={(ev) => setReason(ev.target.value)} />
      </label>
    </Dialog>
  )
}

function StepDialogs({
  employeeId,
  departure: d,
  step,
  onClose,
}: {
  employeeId: string
  departure: DepartureView
  step: Step | null
  onClose: () => void
}) {
  const { t } = useTranslation()
  const act = useDepartureAction(employeeId, d.id)
  const people = useAssignees({ enabled: step === 'reassign' || step === 'students' })
  const [decision, setDecision] = useState<'Stop' | 'Handover'>('Stop')
  const [until, setUntil] = useState('')
  const [scope, setScope] = useState<string[]>([])
  const [toUserId, setToUserId] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState<Step | null>(null)

  if (step !== shown) {
    setShown(step)
    if (step) {
      setDecision(d.decision === 'Handover' ? 'Handover' : 'Stop')
      setUntil('')
      setScope(d.handoverPermissions)
      setToUserId('')
      setNote('')
      setProblem(null)
    }
  }

  function send(body: DepartureAction) {
    act.mutate(body, { onSuccess: onClose, onError: (err) => setProblem(departureRefusal(err, t)) })
  }

  function submit() {
    const text = note.trim() || null
    if (step === 'decide') {
      if (decision === 'Stop') return send({ action: 'decide', decision, note: text })
      // Until the end of the chosen day.
      return send({ action: 'decide', decision, note: text, handoverUntil: endOfCompanyDay(until), permissions: scope })
    }
    if (step === 'reassign') return send({ action: 'reassign-tasks', toUserId })
    if (step === 'students') return send({ action: 'reassign-students', toUserId })
    if (step === 'complete' || step === 'cancel') send({ action: step, note: text })
  }

  return (
    <Dialog
      open={step !== null}
      title={step ? t(`departure.steps.${step}.title`) : ''}
      subtitle={step ? t(`departure.steps.${step}.hint`) : undefined}
      submitLabel={step ? t(`departure.steps.${step}.submit`) : ''}
      submitting={act.isPending}
      problem={problem}
      danger={step === 'cancel' || (step === 'decide' && decision === 'Stop')}
      onSubmit={submit}
      onClose={onClose}
    >
      {step === 'decide' && (
        <>
          <fieldset className="field">
            <legend>{t('departure.account')}</legend>
            <div className="checks stack">
              <label>
                <input type="radio" name="decision" checked={decision === 'Stop'} onChange={() => setDecision('Stop')} />
                {t('departure.options.Stop')}
              </label>
              <label>
                <input
                  type="radio"
                  name="decision"
                  checked={decision === 'Handover'}
                  disabled={!d.userId}
                  onChange={() => setDecision('Handover')}
                />
                {t('departure.options.Handover')}
              </label>
            </div>
          </fieldset>
          {decision === 'Handover' && (
            <>
              <label className="field">
                <span>{t('departure.untilDay')}</span>
                <input name="handoverUntil" type="date" required min={todayIso()} value={until} onChange={(e) => setUntil(e.target.value)} />
              </label>
              <fieldset className="field">
                <legend>{t('departure.scope')}</legend>
                {d.positionPermissions.length === 0 && <p className="muted">{t('departure.scopeNone')}</p>}
                <div className="checks stack">
                  {d.positionPermissions.map((p) => (
                    <label key={p}>
                      <input
                        name="permissions"
                        type="checkbox"
                        checked={scope.includes(p)}
                        onChange={(e) => setScope(e.target.checked ? [...scope, p] : scope.filter((s) => s !== p))}
                      />
                      {t(`permissions.${p}`, { defaultValue: p })}
                    </label>
                  ))}
                </div>
              </fieldset>
            </>
          )}
        </>
      )}
      {(step === 'reassign' || step === 'students') && (
        <label className="field">
          <span>{t('departure.successor')}</span>
          <select name="toUserId" required value={toUserId} onChange={(e) => setToUserId(e.target.value)}>
            <option value="">{t('departure.choose')}</option>
            {(people.data ?? [])
              .filter((p) => p.id !== d.userId)
              .map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
          </select>
        </label>
      )}
      {step === 'complete' && d.checklist.owesCompany > 0 && <p role="note">{t('departure.letGo')}</p>}
      {step !== 'reassign' && step !== 'students' && (
        <label className="field">
          <span>{t(step === 'cancel' ? 'departure.cancelReason' : step === 'complete' ? 'departure.settlement' : 'departure.note')}</span>
          <textarea
            name="note"
            required={step === 'cancel' || (step === 'complete' && d.checklist.owesCompany > 0)}
            dir="auto"
            maxLength={1000}
            rows={2}
            value={note}
            onChange={(e) => setNote(e.target.value)}
          />
        </label>
      )}
    </Dialog>
  )
}
