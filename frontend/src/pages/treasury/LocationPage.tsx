import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Form, { type FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'
import { useCount, useLocation, useTreasury } from '../../treasury/api'
import { treasuryRefusal } from '../../treasury/refusal'
import { zeroOrMore, type LocationView } from '../../treasury/types'
import LocationDialog from './LocationDialog'
import MovementDialog from './MovementDialog'
import Movements from './Movements'
import { Differences } from './TreasuryPage'

/** One location: its balance, what's on its way, its movements, and counting it against the books (R07-02, R07-05). */
export default function LocationPage() {
  const { id = '' } = useParams()
  const query = useLocation(id)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return <QueryState query={query}>{(view) => <Location view={view} />}</QueryState>
}

function Location({ view }: { view: LocationView }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const user = state.user
  const l = view.location
  const holder = l.holderId === user?.id
  const seesTreasury = can(user, 'treasury.view')
  const record = can(user, 'treasury.record')
  const supervise = can(user, 'treasury.supervise')
  // Moving money needs the other locations: only finance and the management see them.
  const all = useTreasury(seesTreasury)
  const [recording, setRecording] = useState(false)
  const [funding, setFunding] = useState(false)
  const [editing, setEditing] = useState(false)
  const money = (amount: number) => formatMoney({ amount, currency: l.currency }, lang)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to={seesTreasury ? '/treasury' : '/treasury/mine'}>{seesTreasury ? t('treasury.title') : t('treasury.mine.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{l.name}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{l.name}</h1>
          <p>
            {t(`treasury.locationKinds.${l.kind}`)} · {l.currency} · {t('treasury.location.heldBy', { name: l.holder })}
            {l.closedOn && ` · ${t('treasury.locations.closed')}`}
          </p>
        </div>
        <div className="actions">
          {supervise && (
            <button type="button" className="btn" onClick={() => setEditing(true)}>
              {t('treasury.location.edit')}
            </button>
          )}
          {holder && l.kind === 'Custody' && !l.closedOn && (
            <button type="button" className="btn" onClick={() => setFunding(true)}>
              {t('treasury.record.personalTitle')}
            </button>
          )}
          {record && !l.closedOn && all.data && (
            <button type="button" className="btn primary" onClick={() => setRecording(true)}>
              {t('treasury.record.title')}
            </button>
          )}
        </div>
      </div>

      <section className="card">
        <div className="boxes">
          <StatBox label={t('treasury.locations.balance')} value={money(l.balance)} />
          <StatBox label={t('treasury.location.incoming')} value={money(l.incoming)} />
          <StatBox label={t('treasury.location.sending')} value={money(l.sending)} />
        </div>
        <p className="muted">
          {t('treasury.location.opened', { money: money(l.openingBalance), date: formatDate(l.openedOn, lang, { withYear: true }) })}
          {l.legacyRef && ` · ${t('treasury.location.legacy', { ref: l.legacyRef })}`}
        </p>
      </section>

      {!l.closedOn && (holder || record) && <CountForm view={view} />}

      <section className="card" aria-labelledby="loc-moves">
        <h2 id="loc-moves">{t('treasury.movements.title')}</h2>
        <Movements
          rows={view.movements}
          rights={{ holds: holder ? [l.id] : [], me: user?.id ?? '', supervise, record }}
          empty={t('treasury.movements.none')}
          today={view.today}
        />
      </section>

      {view.counts.length > 0 && (
        <section className="card" aria-labelledby="loc-counts">
          <h2 id="loc-counts">{t('treasury.counts.title')}</h2>
          <Differences rows={view.counts} canResolve={supervise} />
        </section>
      )}

      {recording && all.data && (
        <MovementDialog open onClose={() => setRecording(false)} locations={all.data.locations} today={view.today} canBackdate={supervise}
          preset={{ fromId: l.id, toId: l.id }} />
      )}
      {funding && (
        <MovementDialog open onClose={() => setFunding(false)} locations={[l]} today={view.today} canBackdate={supervise}
          preset={{ kind: 'PersonalFunding', toId: l.id }} />
      )}
      {editing && <LocationDialog open onClose={() => setEditing(false)} today={view.today} location={l} />}
    </>
  )
}

/** Counting the cash (R07-05): a difference stays open for the deputy to look into; nothing is taken from the holder. */
function CountForm({ view }: { view: LocationView }) {
  const { t, i18n } = useTranslation()
  const count = useCount()
  const [counted, setCounted] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const l = view.location
  const last = count.data
  return (
    <section className="card" aria-labelledby="loc-count">
      <h2 id="loc-count">{t('treasury.counts.now')}</h2>
      <p className="muted">{l.countedToday ? t('treasury.counts.doneToday') : t('treasury.counts.daily')}</p>
      <Form
        check={() => ({ counted: !zeroOrMore(counted) && t('treasury.zeroOrMore') })}
        problem={problem}
        onSubmit={() => {
          setProblem(null)
          count.mutate({ id: l.id, counted: Number(counted) }, { onSuccess: () => setCounted(''), onError: (e) => setProblem(treasuryRefusal(e, t)) })
        }}
      >
        <div className="toolbar">
          <label className="field">
            <span>{t('treasury.counts.counted', { currency: l.currency })}</span>
            <input name="counted" required inputMode="decimal" dir="ltr" value={counted} onChange={(e) => setCounted(e.target.value)} />
          </label>
          <button type="submit" className="btn" disabled={count.isPending}>
            {t('treasury.counts.save')}
          </button>
        </div>
      </Form>
      {last && (
        <p role="status" className={last.difference === 0 ? 'muted' : 'notice'}>
          {last.difference === 0
            ? t('treasury.counts.matchedNow')
            : t('treasury.counts.openNow', { difference: formatMoney({ amount: last.difference, currency: l.currency }, i18n.language) })}
        </p>
      )}
    </section>
  )
}
