import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { currencies, formatMoney, parseAmount, type Currency } from '../../lib/format'
import { useParties, useSaveObligation } from '../../treasury/api'
import {
  directions,
  obligationKinds,
  partyKinds,
  type MovementRow,
  type ObligationDirection,
  type ObligationKind,
  type Booking,
  type PartyKind,
} from '../../treasury/types'
import BookingFields, { OverBudget } from './BookingFields'
import { bookingBody, bookingIncomplete, noBooking } from '../../treasury/booking'

/**
 * Enters what someone owes the company or what it owes them, or an open advance (R07-03, R07-04). Opened from a posted
 * payment or receipt, it's that money paid out or taken in ahead: the direction, currency and most it can be follow.
 */
export default function ObligationDialog({
  open,
  onClose,
  today,
  canBackdate,
  origin,
  originLeft,
}: {
  open: boolean
  onClose: () => void
  today: string
  canBackdate: boolean
  origin?: MovementRow
  /** What the origin movement still has free. */
  originLeft?: number
}) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const save = useSaveObligation()
  // Money paid out ahead is owed back to the company; money taken in ahead is owed by it.
  const [direction, setDirection] = useState<ObligationDirection>(origin?.kind === 'Receipt' ? 'OwedByUs' : 'OwedToUs')
  const [kind, setKind] = useState<ObligationKind>(origin ? 'Advance' : 'Debt')
  const [partyKind, setPartyKind] = useState<PartyKind>('Agent')
  const [search, setSearch] = useState('')
  const [partyId, setPartyId] = useState('')
  const [partyName, setPartyName] = useState(origin?.counterparty ?? '')
  const [amount, setAmount] = useState(originLeft !== undefined ? String(originLeft) : '')
  const [currency, setCurrency] = useState<Currency>(origin?.currency ?? 'USD')
  const [openedOn, setOpenedOn] = useState(today)
  const [dueOn, setDueOn] = useState('')
  const [reason, setReason] = useState(origin?.description ?? '')
  const [legacyRef, setLegacyRef] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [booking, setBooking] = useState<Booking>(noBooking)
  // Only a debt the company owes is spending (R08-02).
  const bookable = direction === 'OwedByUs' && kind === 'Debt' && !origin
  const parties = useParties(partyKind, search.trim(), open)

  function submit() {
    const value = parseAmount(amount)
    const linked = partyKind !== 'Other'
    if (value === null || !(value > 0) || !reason.trim() || (linked ? !partyId : !partyName.trim())) {
      setError(t('treasury.obligations.incomplete'))
      return
    }
    if (bookable && bookingIncomplete(booking)) {
      setError(t('budgets.booking.classNeeded'))
      return
    }
    setError(null)
    save.reset()
    save.mutate(
      {
        kind,
        direction,
        partyKind,
        partyId: linked ? partyId : null,
        partyName: linked ? null : partyName.trim(),
        amount: value,
        currency,
        openedOn,
        dueOn: dueOn || null,
        reason: reason.trim(),
        legacyRef: legacyRef.trim() || null,
        originMovementId: origin?.id ?? null,
        ...(bookable ? bookingBody(booking) : bookingBody(noBooking)),
      },
      {
        onSuccess: (row) => {
          onClose()
          void navigate(`/treasury/obligations/${row.id}`)
        },
        onError: (e) => {
          const field = e instanceof ApiError ? Object.keys(e.errors)[0] : undefined
          const code = e instanceof ApiError ? e.code : undefined
          const available = e instanceof ApiError ? Number(e.details?.available) : NaN
          if (code === 'over_budget') return
          setError(
            code === 'exceeds' && Number.isFinite(available)
              ? t('treasury.allocations.exceeds', { money: formatMoney({ amount: available, currency }, i18n.language) })
              : field === 'legacyRef' ? t('treasury.location.legacyTaken')
                : field && ['costCentreId', 'spendingClass', 'registration'].includes(field) ? (e as ApiError).errors[field][0]
                : code && ['period_closed', 'backdate_not_allowed', 'future_date'].includes(code) ? t(`treasury.errors.${code}`)
                  : t('common.saveError'),
          )
        },
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('treasury.obligations.add')}
      subtitle={origin ? t('treasury.obligations.fromMovement', { kind: t(`treasury.kinds.${origin.kind}`) }) : t('treasury.obligations.addNote')}
      submitLabel={t('treasury.obligations.save')}
      submitting={save.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <OverBudget error={save.error} />
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.direction')}</span>
          <select value={direction} disabled={!!origin} onChange={(e) => setDirection(e.target.value as ObligationDirection)}>
            {directions.map((d) => (
              <option key={d} value={d}>
                {t(`treasury.directions.${d}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('treasury.obligations.kind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as ObligationKind)}>
            {obligationKinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.obligationKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.partyKind')}</span>
          <select
            value={partyKind}
            onChange={(e) => {
              setPartyKind(e.target.value as PartyKind)
              setPartyId('')
            }}
          >
            {partyKinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.partyKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
        {partyKind === 'Other' ? (
          <label className="field">
            <span>{t('treasury.obligations.partyName')}</span>
            <input value={partyName} maxLength={200} onChange={(e) => setPartyName(e.target.value)} />
          </label>
        ) : (
          <label className="field">
            <span>{t('treasury.obligations.find')}</span>
            <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
          </label>
        )}
      </div>
      {partyKind !== 'Other' && (
        <label className="field">
          <span>{t('treasury.obligations.party')}</span>
          <select value={partyId} onChange={(e) => setPartyId(e.target.value)}>
            <option value="">—</option>
            {parties.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      )}
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.record.amount')}</span>
          <input inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select value={currency} disabled={!!origin} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
      </div>
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.openedOn')}</span>
          <input type="date" value={openedOn} max={today} disabled={!canBackdate} onChange={(e) => setOpenedOn(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.obligations.dueOn')}</span>
          <input type="date" value={dueOn} min={openedOn} onChange={(e) => setDueOn(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('treasury.obligations.reason')}</span>
        <input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      {bookable && <BookingFields value={booking} onChange={setBooking} />}
      {!origin && (
        <>
          <label className="field">
            <span>{t('treasury.location.legacyRef')}</span>
            <input value={legacyRef} maxLength={80} onChange={(e) => setLegacyRef(e.target.value)} />
          </label>
          <small className="muted">{t('treasury.location.legacyNote')}</small>
        </>
      )}
    </Dialog>
  )
}
