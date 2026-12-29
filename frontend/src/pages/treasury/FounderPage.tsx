import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import CashSource from '../../components/CashSource'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { currencies, formatDate, formatMoney, parseAmount, type Currency } from '../../lib/format'
import { useAddFounderEntry, useCancelFounderEntry, useFounder, useTreasury } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import {
  founderCash,
  founderEntryKinds,
  founderHas,
  noCashSource,
  type FounderAccountLine,
  type FounderEntry,
  type FounderEntryKind,
} from '../../treasury/types'

/**
 * The founder's account with the company (R08-03), for the CEO alone: capital, loans and the running account, each apart,
 * with every line behind them.
 */
export default function FounderPage() {
  const { t } = useTranslation()
  const query = useFounder()
  const [adding, setAdding] = useState(false)
  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/treasury">{t('treasury.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('founder.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('founder.title')}</h1>
          <p>{t('founder.subtitle')}</p>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => setAdding(true)}>
            {t('founder.add')}
          </button>
        </div>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            {v.lines.filter(founderHas).map((l) => (
              <section key={l.currency} className="card" aria-label={t('founder.in', { currency: l.currency })}>
                <h2>{t('founder.in', { currency: l.currency })}</h2>
                <FounderBoxes line={l} />
              </section>
            ))}
            <section className="card" aria-labelledby="f-entries">
              <h2 id="f-entries">{t('founder.history')}</h2>
              {v.entries.length === 0 ? <p className="empty">{t('founder.none')}</p> : <Entries rows={v.entries} />}
            </section>
            {adding && <EntryDialog today={v.today} onClose={() => setAdding(false)} />}
          </>
        )}
      </QueryState>
    </>
  )
}

export function FounderBoxes({ line }: { line: FounderAccountLine }) {
  const { t, i18n } = useTranslation()
  const money = (amount: number) => formatMoney({ amount, currency: line.currency }, i18n.language)
  const note = (key: string) => <small className="muted">{t(`founder.notes.${key}`)}</small>
  return (
    <div className="boxes">
      <StatBox label={t('founder.balances.Capital')} value={money(line.capital)} note={note('capital')} />
      <StatBox label={t('founder.balances.Loans')} value={money(line.loans)} note={note('loans')} />
      <StatBox label={t('founder.balances.Current')} value={money(line.current)} note={note(line.current < 0 ? 'overdrawn' : 'current')} />
      <StatBox label={t('founder.afterFounder')} value={money(line.afterFounder)} alert={line.afterFounder < 0} note={note('afterFounder')} />
    </div>
  )
}

function Entries({ rows }: { rows: FounderEntry[] }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [cancelling, setCancelling] = useState<FounderEntry | null>(null)
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('founder.on')}</th>
            <th>{t('founder.kind')}</th>
            <th>{t('founder.amount')}</th>
            <th>{t('founder.running')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map((e) => (
            <tr key={e.id} className={e.undone ? 'muted' : undefined}>
              <td>{formatDate(e.on, lang, { withYear: true })}</td>
              <td>
                <strong>{t(`founder.${e.out && e.kind !== 'Drawing' ? 'back' : 'kinds'}.${e.kind}`)}</strong>
                <div>
                  <small className="muted">
                    {e.legacyRef && t('founder.opening', { ref: e.legacyRef })}
                    {/* Its cash is undone from there. */}
                    {e.locationId && <Link to={`/treasury/locations/${e.locationId}`}>{e.location}</Link>}
                    {e.note && (
                      <>
                        {(e.legacyRef || e.locationId) && ' · '}
                        <bdi>{e.note}</bdi>
                      </>
                    )}
                    {e.undone && ` · ${t('founder.undone', { reason: e.undoneReason ?? '' })}`}
                  </small>
                </div>
              </td>
              <td>
                <span dir="ltr">
                  {e.out ? '−' : '+'}
                  {formatMoney({ amount: e.amount, currency: e.currency }, lang)}
                </span>
              </td>
              <td>
                {e.running !== null && (
                  <>
                    <span dir="ltr">{formatMoney({ amount: e.running, currency: e.currency }, lang)}</span>
                    <div>
                      <small className="muted">{t(`founder.balances.${e.balance}`)}</small>
                    </div>
                  </>
                )}
              </td>
              <td>
                {!e.undone && !e.movementId && (
                  <button type="button" className="btn small" onClick={() => setCancelling(e)}>
                    {t('founder.cancel')}
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {cancelling && <CancelDialog entry={cancelling} onClose={() => setCancelling(null)} />}
    </div>
  )
}

function CancelDialog({ entry, onClose }: { entry: FounderEntry; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const cancel = useCancelFounderEntry()
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('founder.cancel')}
      subtitle={`${t(`founder.kinds.${entry.kind}`)} · ${formatMoney({ amount: entry.amount, currency: entry.currency }, i18n.language)}`}
      submitLabel={t('founder.cancel')}
      submitting={cancel.isPending}
      problem={problem}
      onSubmit={() =>
        cancel.mutate({ id: entry.id, reason: reason.trim() }, { onSuccess: onClose, onError: (e) => setProblem(treasuryRefusal(e, t, { entry: t('founder.changed') })) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('founder.why')}</span>
        <input name="reason" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}

function EntryDialog({ today, onClose }: { today: string; onClose: () => void }) {
  const { t } = useTranslation()
  const add = useAddFounderEntry()
  const places = useTreasury()
  const [kind, setKind] = useState<FounderEntryKind>('Capital')
  const [toFounder, setToFounder] = useState(false)
  const [opening, setOpening] = useState(false)
  const [legacyRef, setLegacyRef] = useState('')
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [on, setOn] = useState(today)
  const [source, setSource] = useState(noCashSource)
  const [file, setFile] = useState<File | null>(null)
  const [exception, setException] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const cash = founderCash(kind) && !opening
  const bothWays = kind === 'Capital' || kind === 'Loan'
  const pays = kind === 'Drawing' || (bothWays && toFounder)

  function submit() {
    setProblem(null)
    const form = new FormData()
    form.set('kind', kind)
    form.set('toFounder', String(pays))
    form.set('amount', String(parseAmount(amount)))
    form.set('currency', currency)
    form.set('on', on)
    if (opening) form.set('legacyRef', legacyRef.trim())
    if (cash) {
      form.set('locationId', source.locationId)
      if (currency !== 'USD') form.set('usdRate', source.rate.trim())
      if (file) form.set('file', file)
      else form.set('exceptionReason', exception.trim())
    }
    if (note.trim()) form.set('note', note.trim())
    add.mutate(form, {
      onSuccess: onClose,
      onError: (e) => setProblem(treasuryRefusal(e, t, { legacyRef: t('treasury.location.legacyTaken') }, 'on')),
    })
  }

  return (
    <Dialog
      open
      title={t('founder.add')}
      subtitle={t('founder.addNote')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      check={() => ({ amount: parseAmount(amount) === null && t('form.amount') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('founder.kind')}</span>
        <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as FounderEntryKind)}>
          {founderEntryKinds.map((k) => (
            <option key={k} value={k}>
              {t(`founder.kinds.${k}`)}
            </option>
          ))}
        </select>
        <small className="muted">{t(`founder.kindNotes.${kind}`)}</small>
      </label>
      {bothWays && (
        <fieldset className="field">
          <legend>{t('founder.direction')}</legend>
          <div className="checks">
            {[false, true].map((out) => (
              <label key={String(out)}>
                <input type="radio" name="toFounder" checked={toFounder === out} onChange={() => setToFounder(out)} />
                {t(out ? 'founder.toFounder' : 'founder.fromFounder')}
              </label>
            ))}
          </div>
        </fieldset>
      )}
      <div className="field-row">
        <label className="field">
          <span>{t('founder.amount')}</span>
          <input name="amount" required inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select
            name="currency"
            value={currency}
            onChange={(e) => {
              setCurrency(e.target.value as Currency)
              setSource(noCashSource)
            }}
          >
            {currencies.map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
        </label>
      </div>
      <label className="field">
        <span>{t('founder.on')}</span>
        <input name="on" type="date" required max={today} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <div className="checks">
        <label>
          <input type="checkbox" checked={opening} onChange={(e) => setOpening(e.target.checked)} />
          <span>{t('founder.isOpening')}</span>
        </label>
      </div>
      {opening && (
        <label className="field">
          <span>{t('treasury.location.legacyRef')}</span>
          <input name="legacyRef" required maxLength={80} dir="ltr" value={legacyRef} onChange={(e) => setLegacyRef(e.target.value)} />
          <small className="muted">{t('treasury.location.legacyNote')}</small>
        </label>
      )}
      {cash && (
        <>
          <CashSource
            label={t(pays ? 'treasury.record.from' : 'treasury.record.to')}
            currency={currency}
            locations={(places.data?.locations ?? []).filter((l) => l.currency === currency && !l.closedOn)}
            movements={[]}
            value={source}
            onChange={setSource}
          />
          <div className="field">
            <span>{t('treasury.record.proof')}</span>
            <FileDrop file={file} onChange={setFile} />
          </div>
          {!file && (
            <label className="field">
              <span>{t('treasury.record.exception')}</span>
              <input name="exceptionReason" required maxLength={500} value={exception} onChange={(e) => setException(e.target.value)} />
            </label>
          )}
        </>
      )}
      <label className="field">
        <span>{t('founder.note')}</span>
        <input name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
        {cash && <small className="muted">{t('founder.private')}</small>}
      </label>
    </Dialog>
  )
}
