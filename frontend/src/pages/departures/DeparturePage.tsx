import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import QueryState from '../../components/QueryState'
import AssetsCard from '../../departures/AssetsCard'
import { useDeparture, useDepartureAction } from '../../departures/api'
import { departurePill, departureState, type DepartureFile } from '../../departures/types'
import { ApiError } from '../../lib/api'
import { formatDate, todayIso } from '../../lib/format'
import { useAssignees } from '../../tasks/api'
import NotFoundPage from '../NotFoundPage'

function errorText(err: unknown, t: (key: string) => string): string {
  if (err instanceof ApiError) {
    if (err.code && ['own_departure', 'already_closed', 'changed', 'last_admin', 'not_settled'].includes(err.code))
      return t(`departures.errors.${err.code}`)
    if (err.status === 400) return t('departures.errors.invalid')
    if (err.status === 403) return t('departures.errors.forbidden')
  }
  return t('common.saveError')
}

export default function DeparturePage() {
  const { id = '' } = useParams()
  const file = useDeparture(id)
  if (file.error instanceof ApiError && (file.error.status === 404 || file.error.status === 403)) return <NotFoundPage />
  return <QueryState query={file}>{(data) => <File file={data} />}</QueryState>
}

type Doing = 'stop' | 'handover' | 'complete' | 'cancel' | 'reassign' | null

function File({ file: d }: { file: DepartureFile }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const lang = i18n.language
  const [doing, setDoing] = useState<Doing>(null)
  const open = d.status === 'Open'
  const when = (iso: string) => new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))
  const isAdmin = state.user?.role === 'Admin'

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/departures">{t('departures.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{d.employee.name}</span>
      </nav>

      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
            {isAdmin ? <Link to={`/employees/${d.employee.id}`}>{d.employee.name}</Link> : d.employee.name}
            <span className={`pill ${departurePill(d)}`} style={{ fontSize: 13 }}>
              {t(`departures.states.${departureState(d)}`)}
            </span>
          </h1>
          <p style={{ display: 'flex', gap: 18, flexWrap: 'wrap', fontSize: 14 }}>
            <span>
              {d.jobTitle} · {t(`departments.${d.department}`)}
            </span>
            <span>{t('departures.lastDayIs', { date: formatDate(d.lastDay, lang, { withYear: true }) })}</span>
            <span>{t('departures.openedBy', { name: d.openedBy.name, date: formatDate(d.openedAt.slice(0, 10), lang, { withYear: true }) })}</span>
          </p>
          {d.reason && (
            <p className="muted" dir="auto" style={{ margin: 0 }}>
              {d.reason}
            </p>
          )}
        </div>
        {open && d.canDecide && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => setDoing('cancel')}>
              {t('departures.cancel')}
            </button>
            <button type="button" className="btn primary" disabled={d.blockers.length > 0} onClick={() => setDoing('complete')}>
              {t('departures.complete')}
            </button>
          </div>
        )}
      </div>

      <section className="card" aria-label={t('departures.accountTitle')}>
        <div className="pane-head">
          <div>
            <h2 style={{ margin: 0 }}>{t('departures.accountTitle')}</h2>
            <p>{t(d.userId ? `departures.accountHint.${departureState(d)}` : 'departures.noAccount')}</p>
          </div>
          {open && d.canDecide && (
            <div className="actions" style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              {d.userId && (
                <button type="button" className="btn" onClick={() => setDoing('handover')}>
                  {t(d.decision === 'Handover' ? 'departures.changeHandover' : 'departures.handover')}
                </button>
              )}
              {d.decision !== 'Stop' && (
                <button type="button" className="btn danger" onClick={() => setDoing('stop')}>
                  {t('departures.stop')}
                </button>
              )}
            </div>
          )}
        </div>
        {d.decision === 'Handover' && d.handoverUntil && (
          <>
            <p style={{ margin: '0 0 6px' }}>{t('departures.handoverUntil', { date: when(d.handoverUntil) })}</p>
            {d.handoverPermissions.length === 0 ? (
              <p className="muted" style={{ margin: 0 }}>
                {t('departures.handoverNothing')}
              </p>
            ) : (
              <ul style={{ margin: 0, paddingInlineStart: '1.1rem' }}>
                {d.handoverPermissions.map((p) => (
                  <li key={p}>{t(`permissions.${p}`, { defaultValue: p })}</li>
                ))}
              </ul>
            )}
          </>
        )}
        {d.decidedBy && d.decidedAt && (
          <p className="muted" dir="auto" style={{ margin: '8px 0 0' }}>
            {t('departures.decidedBy', { name: d.decidedBy.name, date: when(d.decidedAt) })}
            {d.decisionNote ? ` · ${d.decisionNote}` : ''}
          </p>
        )}
        {open && !d.canDecide && d.decision === 'Pending' && <p className="muted">{t('departures.waitingManagement')}</p>}
      </section>

      {open && d.blockers.length > 0 && (
        <section className="card" aria-label={t('departures.blockersTitle')}>
          <h2>{t('departures.blockersTitle')}</h2>
          <ul style={{ margin: 0, paddingInlineStart: '1.1rem' }}>
            {d.blockers.map((b) => (
              <li key={b}>{t(`departures.blockers.${b}`)}</li>
            ))}
          </ul>
        </section>
      )}

      {!open && d.closedBy && d.closedAt && (
        <section className="card">
          <h2>{t(`departures.closedTitle.${d.status}`)}</h2>
          <p style={{ margin: 0 }} dir="auto">
            {t('departures.decidedBy', { name: d.closedBy.name, date: when(d.closedAt) })}
            {d.settlementNote ? ` · ${d.settlementNote}` : ''}
          </p>
        </section>
      )}

      <AssetsCard employeeId={d.employee.id} assets={d.assets} canAdd={false} />

      {open && d.openTasks.length > 0 && (
        <section className="card" aria-label={t('departures.tasksTitle')}>
          <div className="pane-head">
            <div>
              <h2 style={{ margin: 0 }}>{t('departures.tasksTitle')}</h2>
              <p>{t('departures.tasksHint', { count: d.openTasks.length })}</p>
            </div>
            <button type="button" className="btn primary" onClick={() => setDoing('reassign')}>
              {t('departures.reassign')}
            </button>
          </div>
          <ul style={{ margin: 0, paddingInlineStart: '1.1rem' }}>
            {d.openTasks.map((task) => (
              <li key={task.id}>
                <bdi>{task.title}</bdi>
                {task.dueOn && <span className="muted"> · {formatDate(task.dueOn, lang)}</span>}
              </li>
            ))}
          </ul>
        </section>
      )}

      {open && d.cashHeld.length > 0 && (
        <section className="card" aria-label={t('departures.cashTitle')}>
          <h2>{t('departures.cashTitle')}</h2>
          <p className="muted">{t('departures.cashHint')}</p>
          <ul style={{ margin: 0, paddingInlineStart: '1.1rem' }}>
            {d.cashHeld.map((c) => (
              <li key={c.id}>
                {can(state.user, 'treasury.view') ? <Link to={`/treasury/locations/${c.id}`}>{c.name}</Link> : <bdi>{c.name}</bdi>}{' '}
                <span className="muted">{c.currency}</span>
              </li>
            ))}
          </ul>
        </section>
      )}

      <NoteDialog file={d} doing={doing} onClose={() => setDoing(null)} />
      <HandoverDialog file={d} open={doing === 'handover'} onClose={() => setDoing(null)} />
      <ReassignDialog file={d} open={doing === 'reassign'} onClose={() => setDoing(null)} />
    </>
  )
}

/** Stop, complete and cancel: each a note and one button. Cancelling needs its reason. */
function NoteDialog({ file, doing, onClose }: { file: DepartureFile; doing: Doing; onClose: () => void }) {
  const { t } = useTranslation()
  const act = useDepartureAction(file.id)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(doing)
  const action = doing === 'stop' || doing === 'complete' || doing === 'cancel' ? doing : null
  // Keeps the wording while the dialog closes.
  const [last, setLast] = useState<'stop' | 'complete' | 'cancel'>('stop')

  if (doing !== shown) {
    setShown(doing)
    if (action) {
      setLast(action)
      setNote('')
      setError(null)
    }
  }

  function submit() {
    if (!action) return
    const text = note.trim()
    if (action === 'cancel' && !text) return setError(t('departures.cancelReasonRequired'))
    act.mutate(
      action === 'cancel' ? { action, note: text } : { action, note: text || null },
      { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) },
    )
  }

  return (
    <Dialog
      open={action !== null}
      title={t(`departures.${last}Title`, { name: file.employee.name })}
      subtitle={t(`departures.${last}Hint`)}
      submitLabel={t(`departures.${last}`)}
      submitting={act.isPending}
      danger={last === 'stop'}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t(`departures.${last}Note`)}</span>
        <textarea dir="auto" maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function addDays(iso: string, days: number): string {
  const date = new Date(`${iso}T12:00:00Z`)
  date.setUTCDate(date.getUTCDate() + days)
  return date.toISOString().slice(0, 10)
}

function HandoverDialog({ file, open, onClose }: { file: DepartureFile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const act = useDepartureAction(file.id)
  const [until, setUntil] = useState('')
  const [chosen, setChosen] = useState<string[]>([])
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUntil(file.handoverUntil && file.inHandover ? file.handoverUntil.slice(0, 10) : '')
      setChosen(file.handoverPermissions.filter((p) => file.handoverOptions.includes(p)))
      setNote('')
      setError(null)
    }
  }

  function submit() {
    if (!until) return setError(t('departures.untilRequired'))
    act.mutate(
      // Until the end of the chosen day.
      { action: 'handover', until: new Date(`${until}T23:59:59`).toISOString(), permissions: chosen, note: note.trim() || null },
      { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('departures.handoverTitle', { name: file.employee.name })}
      subtitle={t('departures.handoverHint', { count: file.maxHandoverDays })}
      submitLabel={t('departures.handoverSave')}
      submitting={act.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('departures.untilDay')}</span>
        <input
          type="date"
          min={todayIso()}
          max={addDays(todayIso(), file.maxHandoverDays - 1)}
          value={until}
          onChange={(e) => setUntil(e.target.value)}
        />
      </label>
      <fieldset className="field">
        <legend>{t('departures.keeps')}</legend>
        {file.handoverOptions.length === 0 && <p className="muted">{t('departures.noOptions')}</p>}
        {file.handoverOptions.map((p) => (
          <label key={p} style={{ display: 'block' }}>
            <input
              type="checkbox"
              checked={chosen.includes(p)}
              onChange={(e) => setChosen(e.target.checked ? [...chosen, p] : chosen.filter((c) => c !== p))}
            />{' '}
            {t(`permissions.${p}`, { defaultValue: p })}
          </label>
        ))}
      </fieldset>
      <label className="field">
        <span>{t('departures.stopNote')}</span>
        <textarea dir="auto" maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function ReassignDialog({ file, open, onClose }: { file: DepartureFile; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const people = useAssignees({ enabled: open })
  const act = useDepartureAction(file.id)
  const [to, setTo] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setTo('')
      setError(null)
    }
  }

  return (
    <Dialog
      open={open}
      title={t('departures.reassignTitle', { name: file.employee.name })}
      subtitle={t('departures.reassignHint', { count: file.openTasks.length })}
      submitLabel={t('departures.reassign')}
      submitting={act.isPending}
      onSubmit={() => {
        if (!to) return setError(t('departures.chooseSomeone'))
        act.mutate({ action: 'tasks/reassign', toUserId: to }, { onSuccess: onClose, onError: (err) => setError(errorText(err, t)) })
      }}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('departures.reassignTo')}</span>
        <select value={to} onChange={(e) => setTo(e.target.value)}>
          <option value="">{t('delegations.choose')}</option>
          {(people.data ?? [])
            .filter((p) => p.id !== file.userId)
            .map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
        </select>
      </label>
    </Dialog>
  )
}
