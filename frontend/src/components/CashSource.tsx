import { useTranslation } from 'react-i18next'
import { formatDate, formatMoney, type Currency } from '../lib/format'
import { noCashSource, type CashSourceValue, type FreeMovement } from '../treasury/types'

/**
 * The safe or account cash goes into or comes out of, or a movement already in the treasury, so the same money is
 * entered once. A location in another currency than the dollar asks for the rate. Both must be filled; the fields are
 * `locationId` (`movementId` once a movement is picked) and `usdRate`.
 */
export default function CashSource({
  label,
  currency,
  locations,
  movements,
  value,
  onChange,
}: {
  label: string
  currency: Currency
  locations: { id: string; name: string }[]
  movements: FreeMovement[]
  value: CashSourceValue
  onChange: (v: CashSourceValue) => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const picked = value.locationId ? `l:${value.locationId}` : value.movementId ? `m:${value.movementId}` : ''
  return (
    <>
      <label className="field">
        <span>{label}</span>
        <select
          name={value.movementId ? 'movementId' : 'locationId'}
          required
          value={picked}
          onChange={(e) => {
            const [kind, id] = [e.target.value.slice(0, 1), e.target.value.slice(2)]
            onChange({ ...noCashSource, rate: value.rate, ...(kind === 'l' ? { locationId: id } : kind === 'm' ? { movementId: id } : {}) })
          }}
        >
          <option value="">—</option>
          {locations.length > 0 && (
            <optgroup label={t('cashSource.locations')}>
              {locations.map((l) => (
                <option key={l.id} value={`l:${l.id}`}>
                  {l.name}
                </option>
              ))}
            </optgroup>
          )}
          {movements.length > 0 && (
            <optgroup label={t('cashSource.movements')}>
              {movements.map((m) => (
                <option key={m.id} value={`m:${m.id}`}>
                  {[
                    formatDate(m.operationOn, lang, { withYear: true }),
                    m.counterparty,
                    t('treasury.allocations.leftOf', { money: formatMoney({ amount: m.free, currency: m.currency }, lang) }),
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </option>
              ))}
            </optgroup>
          )}
        </select>
        {locations.length === 0 && movements.length === 0 && <small className="muted">{t('cashSource.none', { currency })}</small>}
      </label>
      {value.locationId && currency !== 'USD' && (
        <label className="field">
          <span>{t('treasury.record.rate', { currency })}</span>
          <input
            name="usdRate"
            required
            inputMode="decimal"
            dir="ltr"
            pattern="\s*(?=.*[1-9])\d*\.?\d+\s*"
            title={t('treasury.record.rateNeeded', { currency })}
            value={value.rate}
            onChange={(e) => onChange({ ...value, rate: e.target.value })}
          />
        </label>
      )}
    </>
  )
}
