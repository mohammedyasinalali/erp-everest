import { useEffect, useRef } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { ApiError } from '../../lib/api'
import { formatMoney, isolated, type Currency } from '../../lib/format'
import { useCostCentres } from '../../treasury/api'
import { overrunLink } from '../../treasury/booking'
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

/**
 * Spending past the budget is refused until the CEO allows it: says by how much, and links to the overrun request
 * already filled in. It shows at the top of a long form, so it brings itself into view when it appears.
 */
export function OverBudget({ error }: { error: unknown }) {
  const { t, i18n } = useTranslation()
  const ref = useRef<HTMLParagraphElement>(null)
  const over = error instanceof ApiError && error.code === 'over_budget' ? error : null
  useEffect(() => {
    if (over) ref.current?.scrollIntoView?.({ block: 'nearest', behavior: 'smooth' })
  }, [over])
  if (!over) return null
  const d = over.details as { costCentreId?: string; overBy?: number; currency?: Currency; month?: string }
  return (
    <p className="notice" role="alert" ref={ref}>
      {t('budgets.errors.overBudget', {
        money: d.overBy !== undefined && d.currency ? isolated(formatMoney({ amount: d.overBy, currency: d.currency }, i18n.language)) : '',
      })}{' '}
      <Link to={overrunLink(d)}>{t('budgets.errors.askLeave')}</Link>
    </p>
  )
}
