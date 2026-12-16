import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { ApiError } from '../../lib/api'
import { formatMoney, type Currency } from '../../lib/format'
import { useCostCentres } from '../../treasury/api'
import { spendingClasses, type Booking, type SpendingClass } from '../../treasury/types'

/**
 * What spending is booked to (R08-02): the cost centre and its class, both or neither, and the application code when
 * it's a service for one student.
 */
export default function BookingFields({ value, onChange }: { value: Booking; onChange: (b: Booking) => void }) {
  const { t } = useTranslation()
  const centres = useCostCentres(true).data?.filter((c) => c.isActive) ?? []
  return (
    <fieldset className="field">
      <legend>{t('budgets.booking.title')}</legend>
      <div className="toolbar">
        <label className="field">
          <span>{t('budgets.booking.centre')}</span>
          <select value={value.costCentreId} onChange={(e) => onChange({ ...value, costCentreId: e.target.value })}>
            <option value="">{t('budgets.booking.none')}</option>
            {centres.map((c) => (
              <option key={c.id} value={c.id}>
                {c.code} · {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('budgets.booking.class')}</span>
          <select
            value={value.spendingClass}
            disabled={!value.costCentreId}
            onChange={(e) => onChange({ ...value, spendingClass: e.target.value as SpendingClass | '' })}
          >
            <option value="">—</option>
            {spendingClasses.map((c) => (
              <option key={c} value={c}>
                {t(`budgets.classes.${c}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('budgets.booking.registration')}</span>
          <input
            dir="ltr"
            placeholder="EVER-000123"
            maxLength={20}
            disabled={!value.costCentreId}
            value={value.registration}
            onChange={(e) => onChange({ ...value, registration: e.target.value })}
          />
        </label>
      </div>
      <small className="muted">{t('budgets.booking.note')}</small>
    </fieldset>
  )
}

/** Spending past the budget is refused until the CEO allows it: says by how much, and where to ask. */
export function OverBudget({ error }: { error: unknown }) {
  const { t, i18n } = useTranslation()
  if (!(error instanceof ApiError) || error.code !== 'over_budget') return null
  const d = error.details as { overBy?: number; currency?: Currency; month?: string }
  return (
    <p className="notice" role="alert">
      {t('budgets.errors.overBudget', {
        money: d.overBy !== undefined && d.currency ? formatMoney({ amount: d.overBy, currency: d.currency }, i18n.language) : '',
      })}{' '}
      <Link to={`/treasury/budgets${d.month ? `?month=${d.month.slice(0, 7)}` : ''}`}>{t('budgets.errors.askLeave')}</Link>
    </p>
  )
}
