import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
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
  type DepartureView,
} from '../../employees/departure'
import type { EmployeeProfile } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { endOfCompanyDay, formatDate, todayIso } from '../../lib/format'
import { useAssignees } from '../../tasks/api'

const codes = [
  'already_left',
  'departure_open',
  'departure_closed',
  'own_departure',
  'last_admin',
  'no_account',
  'not_decided',
  'not_settled',
  'already_returned',
]

function errorText(err: unknown, t: (key: string) => string): string {
  if (err instanceof ApiError) {
    if (err.code && codes.includes(err.code)) return t(`departure.errors.${err.code}`)
    if (err.status === 400) return t('departure.errors.invalid')
  }
  return t('common.saveError')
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
                        {!a.returnedOn && (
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
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setKind('Device')
      setName('')
      setIdentifier('')
      setGivenOn(todayIso())
      setNote('')
      setError(null)
    }
  }

  function submit() {
    if (!name.trim()) return setError(t('departure.assets.nameRequired'))
    add.mutate(
      { kind, name: name.trim(), identifier: identifier.trim() || null, givenOn: givenOn || null, note: note.trim() || null },
      { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('departure.assets.add')}
      subtitle={t('departure.assets.addHint')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('departure.assets.kind')}</span>
        <select value={kind} onChange={(e) => setKind(e.target.value as AssetKind)}>
          {assetKinds.map((k) => (
            <option key={k} value={k}>
              {t(`departure.assets.kinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('departure.assets.name')}</span>
        <input dir="auto" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.assets.identifier')}</span>
        <input dir="auto" maxLength={200} value={identifier} onChange={(e) => setIdentifier(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.assets.givenOn')}</span>
        <input type="date" max={todayIso()} value={givenOn} onChange={(e) => setGivenOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.note')}</span>
        <input dir="auto" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function ReturnAssetDialog({ employeeId, asset, onClose }: { employeeId: string; asset: AssetRow | null; onClose: () => void }) {
  const { t } = useTranslation()
  const giveBack = useReturnAsset(employeeId)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(asset)

  if (asset !== shown) {
    setShown(asset)
    if (asset) {
      setNote('')
      setError(null)
    }
  }

  return (
    <Dialog
      open={asset !== null}
      title={t('departure.assets.returnTitle', { name: asset?.name ?? '' })}
      subtitle={t('departure.assets.returnHint')}
      submitLabel={t('departure.assets.takeBack')}
      submitting={giveBack.isPending}
      onSubmit={() =>
        asset && giveBack.mutate({ id: asset.id, note: note.trim() || null }, { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) })
      }
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('departure.note')}</span>
        <input dir="auto" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

type Step = 'decide' | 'reassign' | 'complete' | 'cancel'

function LeavingCard({ employee: e }: { employee: EmployeeProfile }) {
  const { t, i18n } = useTranslation()
  const query = useDeparture(e.id)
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
                {!open && e.status !== 'Left' && (
                  <button type="button" className="btn" onClick={() => setOpening(true)}>
                    {t('departure.open')}
                  </button>
                )}
              </div>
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
                      <button type="button" className={`btn ${d.decision === 'Pending' ? 'primary' : ''}`} onClick={() => setStep('decide')}>
                        {t(d.decision === 'Pending' ? 'departure.decide' : 'departure.changeDecision')}
                      </button>
                      {d.checklist.openTasks.length > 0 && (
                        <button type="button" className="btn" onClick={() => setStep('reassign')}>
                          {t('departure.reassign')}
                        </button>
                      )}
                      <button
                        type="button"
                        className="btn primary"
                        disabled={d.decision === 'Pending' || !d.checklist.settled}
                        onClick={() => setStep('complete')}
                      >
                        {t('departure.complete')}
                      </button>
                      <button type="button" className="btn danger" onClick={() => setStep('cancel')}>
                        {t('departure.cancel')}
                      </button>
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

function Checklist({ departure: d }: { departure: DepartureView }) {
  const { t } = useTranslation()
  const c = d.checklist
  const line = (done: boolean, text: string, items: string[] = []) => (
    <li style={{ marginBottom: 8 }}>
      <span className={`pill ${done ? 'ok' : 'warn'}`}>{t(done ? 'departure.checklist.done' : 'departure.checklist.pending')}</span> {text}
      {items.length > 0 && (
        <div className="muted" dir="auto" style={{ marginInlineStart: 8, marginTop: 4 }}>
          {items.join('، ')}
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
          c.assetsHeld.map((a) => a.name),
        )}
        {line(
          c.openTasks.length === 0,
          t('departure.checklist.tasks', { count: c.openTasks.length }),
          c.openTasks.map((x) => x.name),
        )}
        {line(
          c.cashLocations.length === 0,
          t('departure.checklist.cash', { count: c.cashLocations.length }),
          c.cashLocations.map((x) => x.name),
        )}
      </ul>
      {c.delegations > 0 && <p className="muted">{t('departure.checklist.delegations', { count: c.delegations })}</p>}
    </>
  )
}

function OpenDialog({ employee: e, open, onClose }: { employee: EmployeeProfile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const start = useOpenDeparture(e.id)
  const [lastDay, setLastDay] = useState(todayIso())
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setLastDay(todayIso())
      setReason('')
      setError(null)
    }
  }

  return (
    <Dialog
      open={open}
      title={t('departure.openTitle', { name: e.fullName })}
      subtitle={t('departure.openHint')}
      submitLabel={t('departure.open')}
      submitting={start.isPending}
      onSubmit={() =>
        start.mutate({ lastDay, reason: reason.trim() || null }, { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) })
      }
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('departure.lastDayLabel')}</span>
        <input type="date" required min={e.hiredOn} value={lastDay} onChange={(ev) => setLastDay(ev.target.value)} />
      </label>
      <label className="field">
        <span>{t('departure.reason')}</span>
        <input dir="auto" maxLength={1000} value={reason} onChange={(ev) => setReason(ev.target.value)} />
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
  const people = useAssignees({ enabled: step === 'reassign' })
  const [decision, setDecision] = useState<'Stop' | 'Handover'>('Stop')
  const [until, setUntil] = useState('')
  const [scope, setScope] = useState<string[]>([])
  const [toUserId, setToUserId] = useState('')
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState<Step | null>(null)

  if (step !== shown) {
    setShown(step)
    if (step) {
      setDecision(d.decision === 'Handover' ? 'Handover' : 'Stop')
      setUntil('')
      setScope(d.handoverPermissions)
      setToUserId('')
      setNote('')
      setError(null)
    }
  }

  function send(body: DepartureAction) {
    act.mutate(body, { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) })
  }

  function submit() {
    const text = note.trim() || null
    if (step === 'decide') {
      if (decision === 'Stop') return send({ action: 'decide', decision, note: text })
      if (!until) return setError(t('departure.untilRequired'))
      // Until the end of the chosen day.
      return send({ action: 'decide', decision, note: text, handoverUntil: endOfCompanyDay(until), permissions: scope })
    }
    if (step === 'reassign') return toUserId ? send({ action: 'reassign-tasks', toUserId }) : setError(t('departure.successorRequired'))
    if (step === 'cancel' && !text) return setError(t('departure.cancelReasonRequired'))
    if (step === 'complete' || step === 'cancel') send({ action: step, note: text })
  }

  const alert = error && (
    <p className="notice" role="alert">
      {error}
    </p>
  )

  return (
    <Dialog
      open={step !== null}
      title={step ? t(`departure.steps.${step}.title`) : ''}
      subtitle={step ? t(`departure.steps.${step}.hint`) : undefined}
      submitLabel={step ? t(`departure.steps.${step}.submit`) : ''}
      submitting={act.isPending}
      danger={step === 'cancel' || (step === 'decide' && decision === 'Stop')}
      onSubmit={submit}
      onClose={onClose}
    >
      {alert}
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
                <input type="date" min={todayIso()} value={until} onChange={(e) => setUntil(e.target.value)} />
              </label>
              <fieldset className="field">
                <legend>{t('departure.scope')}</legend>
                {d.positionPermissions.length === 0 && <p className="muted">{t('departure.scopeNone')}</p>}
                <div className="checks stack">
                  {d.positionPermissions.map((p) => (
                    <label key={p}>
                      <input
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
      {step === 'reassign' && (
        <label className="field">
          <span>{t('departure.successor')}</span>
          <select value={toUserId} onChange={(e) => setToUserId(e.target.value)}>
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
      {step !== 'reassign' && (
        <label className="field">
          <span>{t(step === 'cancel' ? 'departure.cancelReason' : step === 'complete' ? 'departure.settlement' : 'departure.note')}</span>
          <textarea dir="auto" maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      )}
    </Dialog>
  )
}
