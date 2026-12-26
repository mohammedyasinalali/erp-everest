import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { useCreateGrant, useGrants } from '../../grants/api'
import { enteredSources, grantStatuses, type GrantRow, type GrantSource, type GrantStatus, type GrantStockTotal } from '../../grants/types'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { usePartners } from '../../partners/api'
import { useUniversities } from '../../students/api'
import { emptySale, saleBody, saleCheck, saleProblem, type SaleDraft } from '../../grants/sale'
import { SaleFields } from './SaleFields'

const statusPill: Record<GrantStatus, string> = {
  InStock: 'pill info',
  Sold: 'pill ok',
  Replaced: 'pill muted',
  Withdrawn: 'pill rejected',
}

/**
 * The grant stock (R06): every grant with its source, capital and state, the unsold stock at capital and market
 * price, and what's close to expiry. Finance enters grants; a purchase comes with its sale.
 */
export default function GrantsPage() {
  const { t } = useTranslation()
  const { state } = useAuth()
  const [params, setParams] = useSearchParams()
  const status = (grantStatuses as readonly string[]).includes(params.get('status') ?? '') ? (params.get('status') as GrantStatus) : ''
  const query = useGrants(status)
  const [adding, setAdding] = useState(false)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('grants.title')}</h1>
          <p>{t('grants.subtitle')}</p>
        </div>
        <div className="actions">
          <Link to="/grants/results" className="btn">
            {t('grants.results.title')}
          </Link>
          {can(state.user, 'grants.manage') && (
            <button type="button" className="btn primary" onClick={() => setAdding(true)}>
              {t('grants.add')}
            </button>
          )}
        </div>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.fields.status')}</span>
          <select value={status} onChange={(e) => setParams(e.target.value ? { status: e.target.value } : {})}>
            <option value="">{t('grants.statusAll')}</option>
            {grantStatuses.map((s) => (
              <option key={s} value={s}>
                {t(`grants.statuses.${s}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <QueryState query={query}>
        {(v) => (
          <>
            <StockBoxes stock={v.stock} />
            <section className="card" aria-labelledby="g-rows">
              <h2 id="g-rows">{t('grants.list')}</h2>
              {v.rows.length === 0 ? <p className="empty">{t('grants.none')}</p> : <GrantTable rows={v.rows} />}
            </section>
          </>
        )}
      </QueryState>
      {adding && <AddGrantDialog onClose={() => setAdding(false)} />}
    </>
  )
}

/** The unsold stock per currency: capital, and the market difference as an estimate, never realised (R06-05). */
export function StockBoxes({ stock }: { stock: GrantStockTotal[] }) {
  const { t, i18n } = useTranslation()
  const money = (amount: number, currency: Currency) => <bdi>{formatMoney({ amount, currency }, i18n.language)}</bdi>
  if (stock.length === 0) return null
  return (
    <div className="boxes">
      {stock.map((s) => (
        <div className="box" key={s.currency}>
          <div className="lbl">{t('grants.stock.title', { currency: s.currency, count: s.count })}</div>
          <div className="val">{money(s.capital, s.currency)}</div>
          <p className="muted">
            {t('grants.stock.nominal')}: {money(s.nominal, s.currency)}
            {s.market !== null && (
              <>
                {' · '}
                {t('grants.stock.expected')}: {money(s.expectedDifference, s.currency)}
              </>
            )}
          </p>
        </div>
      ))}
    </div>
  )
}

export function GrantTable({ rows }: { rows: GrantRow[] }) {
  const { t, i18n } = useTranslation()
  const money = (amount: number | null, currency: Currency) =>
    amount === null ? '—' : <bdi>{formatMoney({ amount, currency }, i18n.language)}</bdi>
  return (
    <div className="table-wrap">
      <table className="data">
        <thead>
          <tr>
            <th>{t('grants.fields.number')}</th>
            <th>{t('grants.fields.university')}</th>
            <th>{t('grants.fields.source')}</th>
            <th>{t('grants.fields.nominal')}</th>
            <th>{t('grants.fields.capital')}</th>
            <th>{t('grants.fields.validUntil')}</th>
            <th>{t('grants.fields.status')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((g) => (
            <tr key={g.id}>
              <td>
                <Link to={`/grants/${g.id}`}>
                  <bdi>G-{g.number}</bdi>
                </Link>
              </td>
              <td>{g.university}</td>
              <td>
                {t(`grants.sources.${g.source}`)}
                {g.partner && <small className="muted"> · {g.partner}</small>}
              </td>
              <td>{money(g.nominalValue, g.currency)}</td>
              <td>{g.valuation === null ? <span className="pill warn">{t('grants.unvalued')}</span> : money(g.valuation, g.currency)}</td>
              <td>
                {g.validUntil ? formatDate(g.validUntil, i18n.language, { withYear: true }) : '—'}
                {g.expired ? (
                  <span className="pill rejected"> {t('grants.expired')}</span>
                ) : (
                  g.expiresSoon && <span className="pill warn"> {t('grants.expiresSoon')}</span>
                )}
              </td>
              <td>
                <span className={statusPill[g.status]}>{t(`grants.statuses.${g.status}`)}</span>
                {g.sale && <small className="muted"> {g.sale.buyerName || t(`grants.buyers.${g.sale.buyer}`)}</small>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function AddGrantDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { state } = useAuth()
  const create = useCreateGrant()
  const universities = useUniversities()
  const partners = usePartners()
  const [source, setSource] = useState<GrantSource>('Target')
  const [universityId, setUniversityId] = useState('')
  const [partnerId, setPartnerId] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [nominal, setNominal] = useState('')
  const [cost, setCost] = useState('')
  const [receivedOn, setReceivedOn] = useState(todayIso())
  const [validUntil, setValidUntil] = useState('')
  const [faculties, setFaculties] = useState('')
  const [exceptions, setExceptions] = useState('')
  const [language, setLanguage] = useState('')
  const [reference, setReference] = useState('')
  const [note, setNote] = useState('')
  const [sale, setSale] = useState<SaleDraft>(emptySale)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const purchase = source === 'Purchased'
  const canSell = can(state.user, 'grants.sell')

  const check = () => ({
    nominalValue: parseAmount(nominal) === null && t('form.amount'),
    ...(purchase && { cashCost: parseAmount(cost) === null && t('form.amount'), ...saleCheck(sale, t) }),
  })

  function submit() {
    const face = parseAmount(nominal)
    const cashCost = purchase ? parseAmount(cost) : 0
    const saleRequest = purchase ? saleBody(sale) : null
    if (face === null || cashCost === null || (purchase && !saleRequest)) return
    const text = (s: string) => s.trim() || null
    create.mutate(
      {
        source,
        universityId,
        currency,
        nominalValue: face,
        receivedOn,
        partnerId: partnerId || null,
        agreementId: null,
        sourceReference: text(reference),
        cashCost,
        validUntil: validUntil || null,
        faculties: text(faculties),
        exceptions: text(exceptions),
        language: text(language),
        note: text(note),
        sale: saleRequest,
      },
      {
        onSuccess: (d) => navigate(`/grants/${d.grant.id}`),
        onError: (e) => setProblem(saleProblem(e, t, sale.kind)),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('grants.add')}
      subtitle={t('grants.addNote')}
      submitLabel={t('common.save')}
      submitting={create.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.fields.source')}</span>
          <select name="source" value={source} onChange={(e) => setSource(e.target.value as GrantSource)}>
            {enteredSources
              .filter((s) => s !== 'Purchased' || canSell)
              .map((s) => (
                <option key={s} value={s}>
                  {t(`grants.sources.${s}`)}
                </option>
              ))}
          </select>
        </label>
        <label className="field">
          <span>{t('grants.fields.university')}</span>
          <select name="universityId" required value={universityId} onChange={(e) => setUniversityId(e.target.value)}>
            <option value="">—</option>
            {(universities.data ?? []).map((u) => (
              <option key={u.id} value={u.id}>
                {u.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('grants.fields.partner')}</span>
          <select name="partnerId" required={purchase} value={partnerId} onChange={(e) => setPartnerId(e.target.value)}>
            <option value="">—</option>
            {(partners.data ?? []).map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      </div>
      {purchase && <p className="muted">{t('grants.purchaseNote')}</p>}
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select name="currency" value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('grants.fields.nominal')}</span>
          <input name="nominalValue" required inputMode="decimal" dir="ltr" value={nominal} onChange={(e) => setNominal(e.target.value)} />
        </label>
        {purchase && (
          <label className="field">
            <span>{t('grants.fields.cashCost')}</span>
            <input name="cashCost" required inputMode="decimal" dir="ltr" value={cost} onChange={(e) => setCost(e.target.value)} />
          </label>
        )}
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('grants.fields.receivedOn')}</span>
          <input name="receivedOn" type="date" required max={todayIso()} value={receivedOn} onChange={(e) => setReceivedOn(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('grants.fields.validUntil')}</span>
          <input name="validUntil" type="date" min={receivedOn} value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('grants.fields.language')}</span>
          <input name="language" maxLength={500} value={language} onChange={(e) => setLanguage(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('grants.fields.faculties')}</span>
        <input name="faculties" maxLength={500} value={faculties} onChange={(e) => setFaculties(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.exceptions')}</span>
        <input name="exceptions" maxLength={500} value={exceptions} onChange={(e) => setExceptions(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.reference')}</span>
        <input name="sourceReference" maxLength={500} value={reference} onChange={(e) => setReference(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('grants.fields.note')}</span>
        <input name="note" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
      {purchase && (
        <fieldset className="field">
          <legend>{t('grants.sell.title')}</legend>
          <SaleFields draft={sale} onChange={setSale} currency={currency} />
        </fieldset>
      )}
    </Dialog>
  )
}
