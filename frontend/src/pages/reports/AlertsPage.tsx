import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Form, { type FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { formatMoney, parseAmount, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { messageText, timeAgo } from '../../notifications/text'
import { useAlertPolicy, useAlerts, useSaveAlertPolicy } from '../../reports/api'

const currencies: Currency[] = ['USD', 'EUR', 'TRY']

/** Instant alerts (R12-03): what was raised, and the CEO's thresholds for "a large amount". */
export default function AlertsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const manages = can(state.user, 'reports.manage')
  const alerts = useAlerts()
  const policy = useAlertPolicy()

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/management">{t('reports.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{t('reports.alerts.title')}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1>{t('reports.alerts.title')}</h1>
          <p>{t('reports.alerts.subtitle')}</p>
        </div>
      </div>

      <section className="card" aria-labelledby="alert-policy">
        <h2 id="alert-policy">{t('reports.alerts.thresholds')}</h2>
        <QueryState query={policy}>
          {(p) =>
            manages ? (
              <PolicyForm key={p.version} amounts={p.largeAmounts} />
            ) : (
              <p>
                {currencies
                  .filter((c) => p.largeAmounts[c] !== undefined)
                  .map((c) => formatMoney({ amount: p.largeAmounts[c]!, currency: c }, lang))
                  .join(' · ') || t('reports.alerts.noThresholds')}
              </p>
            )
          }
        </QueryState>
        {policy.data && policy.data.version > 0 && (
          <p className="muted">
            {t('reports.alerts.version', { version: policy.data.version, by: policy.data.setBy ?? '' })}
          </p>
        )}
        <p className="muted">{t('reports.alerts.always')}</p>
      </section>

      <section className="card" aria-labelledby="alert-list">
        <h2 id="alert-list">{t('reports.alerts.recent')}</h2>
        <QueryState query={alerts}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('reports.alerts.none')}</p>
            ) : (
              <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 8 }}>
                {rows.map((a) => {
                  const text = messageText(t, 'Alert', { ...a.data, kind: a.kind }, lang)
                  return (
                    <li key={a.id}>
                      {a.link ? <Link to={a.link}>{text}</Link> : text}
                      <div>
                        <small className="muted">
                          {timeAgo(a.at, lang)}
                          {a.by && ` · ${a.by}`}
                        </small>
                      </div>
                    </li>
                  )
                })}
              </ul>
            )
          }
        </QueryState>
      </section>
    </>
  )
}

function PolicyForm({ amounts }: { amounts: Partial<Record<Currency, number>> }) {
  const { t } = useTranslation()
  const save = useSaveAlertPolicy()
  const [values, setValues] = useState<Record<Currency, string>>({
    USD: amounts.USD?.toString() ?? '',
    EUR: amounts.EUR?.toString() ?? '',
    TRY: amounts.TRY?.toString() ?? '',
  })
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Form
      check={() => Object.fromEntries(currencies.map((c) => [`largeAmounts.${c}`, !!values[c].trim() && parseAmount(values[c]) === null && t('form.amount')]))}
      problem={problem}
      onSubmit={() => {
        const next: Partial<Record<Currency, number>> = {}
        for (const c of currencies) {
          const amount = parseAmount(values[c])
          if (amount !== null) next[c] = amount
        }
        save.mutate(next, { onError: (e) => setProblem(refused(e, t, { largeAmounts: t('form.amount') })) })
      }}
    >
      <div className="toolbar">
        {currencies.map((c) => (
          <label key={c} className="field">
            <span>{t('reports.alerts.largeIn', { currency: c })}</span>
            <input
              name={`largeAmounts.${c}`}
              inputMode="decimal"
              dir="ltr"
              value={values[c]}
              onChange={(e) => setValues({ ...values, [c]: e.target.value })}
            />
          </label>
        ))}
      </div>
      <div className="actions">
        <button type="submit" className="btn primary" disabled={save.isPending}>
          {t('reports.alerts.save')}
        </button>
        {save.isSuccess && <span className="muted">{t('reports.alerts.saved')}</span>}
      </div>
    </Form>
  )
}
