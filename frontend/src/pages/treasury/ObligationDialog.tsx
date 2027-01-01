import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, type Currency } from '../../lib/format'
import { useSaveObligation } from '../../treasury/api'
import { bookingBody, bookingRefusals, noBooking } from '../../treasury/booking'
import { treasuryRefusal } from '../../treasury/refusal'
import {
  directions,
  obligationKinds,
  owingKinds,
  partyKinds,
  type MovementRow,
  type ObligationDirection,
  type ObligationKind,
  type Booking,
  type Party,
} from '../../treasury/types'
import BookingFields, { OverBudget } from './BookingFields'
import PartyFields from './PartyFields'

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
  booksOpenedOn = null,
}: {
  open: boolean
  onClose: () => void
  today: string
  canBackdate: boolean
  origin?: MovementRow
  /** What the origin movement still has free. */
  originLeft?: number
  /** The day the books opened, if they have: only what's dated before it is an opening balance. */
  booksOpenedOn?: string | null
}) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const save = useSaveObligation()
  const { state } = useAuth()
  // What an agent will owe is the CEO's to open (R05-01): nobody else is offered the agent on that side.
  const owing = owingKinds(can(state.user, 'payouts.approve'))
  const kindsFor = (d: ObligationDirection) => (d === 'OwedToUs' ? owing : partyKinds)
  // Money paid out ahead is owed back to the company; money taken in ahead is owed by it.
  const [direction, setDirection] = useState<ObligationDirection>(origin?.kind === 'Receipt' ? 'OwedByUs' : 'OwedToUs')
  const [kind, setKind] = useState<ObligationKind>(origin ? 'Advance' : 'Debt')
  const [party, setParty] = useState<Party>({ kind: kindsFor(direction)[0], id: '', name: origin?.counterparty ?? '' })
  const [amount, setAmount] = useState(originLeft !== undefined ? String(originLeft) : '')
  const [currency, setCurrency] = useState<Currency>(origin?.currency ?? 'USD')
  const [openedOn, setOpenedOn] = useState(today)
  const [dueOn, setDueOn] = useState('')
  const [reason, setReason] = useState(origin?.description ?? '')
  const [legacyRef, setLegacyRef] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [booking, setBooking] = useState<Booking>(noBooking)
  // Only a debt the company owes is spending (R08-02).
  const bookable = direction === 'OwedByUs' && kind === 'Debt' && !origin
  // An opening balance isn't this period's spending (R08-01): it has its old reference and a day before the books opened.
  // The reference alone doesn't make a debt old.
  const opening = legacyRef.trim() !== '' && (!booksOpenedOn || openedOn < booksOpenedOn)

  function submit() {
    const linked = party.kind !== 'Other'
    setProblem(null)
    save.reset()
    save.mutate(
      {
        kind,
        direction,
        partyKind: party.kind,
        partyId: linked ? party.id : null,
        partyName: linked ? null : party.name.trim(),
        amount: parseAmount(amount)!,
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
          const code = e instanceof ApiError ? e.code : undefined
          const available = e instanceof ApiError ? Number(e.details?.available) : NaN
          if (code === 'over_budget') return
          if (code === 'exceeds' && Number.isFinite(available)) {
            const money = formatMoney({ amount: available, currency }, i18n.language)
            return setProblem({ fields: { amount: t('treasury.allocations.exceeds', { money }) } })
          }
          const known = {
            ...bookingRefusals(t),
            partyId: t('form.needsChoice'),
            dueOn: t('treasury.obligations.dueTooEarly'),
            legacyRef: t('treasury.location.legacyTaken'),
            originMovementId: t('treasury.obligations.originGone'),
          }
          setProblem(treasuryRefusal(e, t, known, canBackdate && 'openedOn'))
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
      check={() => ({ amount: parseAmount(amount) === null && t('form.amount') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <OverBudget error={save.error} />
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.obligations.direction')}</span>
          <select
            name="direction"
            value={direction}
            disabled={!!origin}
            onChange={(e) => {
              const next = e.target.value as ObligationDirection
              setDirection(next)
              if (!kindsFor(next).includes(party.kind)) setParty({ ...party, kind: kindsFor(next)[0], id: '' })
            }}
          >
            {directions.map((d) => (
              <option key={d} value={d}>
                {t(`treasury.directions.${d}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('treasury.obligations.kind')}</span>
          <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as ObligationKind)}>
            {obligationKinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.obligationKinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <PartyFields value={party} onChange={setParty} kinds={kindsFor(direction)} names={{ kind: 'partyKind', id: 'partyId', name: 'partyName' }} />
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.record.amount')}</span>
          <input name="amount" required inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.location.currency')}</span>
          <select name="currency" value={currency} disabled={!!origin} onChange={(e) => setCurrency(e.target.value as Currency)}>
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </label>
      </div>
      <div className="toolbar">
        {canBackdate ? (
          <label className="field">
            <span>{t('treasury.obligations.openedOn')}</span>
            <input name="openedOn" type="date" required value={openedOn} max={today} onChange={(e) => setOpenedOn(e.target.value)} />
          </label>
        ) : (
          <div className="field">
            <span>{t('treasury.obligations.openedOn')}</span>
            <p className="field-text">{formatDate(openedOn, i18n.language, { withYear: true })}</p>
          </div>
        )}
        <label className="field">
          <span>{t('treasury.obligations.dueOn')}</span>
          <input name="dueOn" type="date" value={dueOn} min={openedOn} onChange={(e) => setDueOn(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>{t('treasury.obligations.reason')}</span>
        <input name="reason" required value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      </label>
      {bookable && <BookingFields required={!opening} value={booking} onChange={setBooking} />}
      {!origin && (
        <>
          <label className="field">
            <span>{t('treasury.location.legacyRef')}</span>
            <input name="legacyRef" value={legacyRef} maxLength={80} onChange={(e) => setLegacyRef(e.target.value)} />
          </label>
          <small className="muted">{t('treasury.location.legacyNote')}</small>
          {bookable && booksOpenedOn && (
            <>
              {' '}
              <small className="muted">
                {t('treasury.obligations.openingNote', { date: formatDate(booksOpenedOn, i18n.language, { withYear: true }) })}
              </small>
            </>
          )}
        </>
      )}
    </Dialog>
  )
}
