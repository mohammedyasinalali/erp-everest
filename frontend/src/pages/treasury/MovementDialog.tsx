import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import { ApiError } from '../../lib/api'
import { formatMoney, parseAmount } from '../../lib/format'
import { useRecordMovement } from '../../treasury/api'
import { enteredKinds, type Booking, type LocationRow, type MovementKind } from '../../treasury/types'
import BookingFields, { OverBudget } from './BookingFields'
import { appendBooking, bookingIncomplete, noBooking } from '../../treasury/booking'

const needsFrom = (k: MovementKind) => k === 'Payment' || k === 'Transfer' || k === 'Exchange'
const needsTo = (k: MovementKind) => k !== 'Payment'

/**
 * Enters a movement (R07-01): amount, currency rate, the day, who it's for and who took it, and the proof or the
 * reason there's none. Only the deputy and the CEO pick an earlier day; personal funding goes into the holder's own
 * custody and waits for approval.
 */
export default function MovementDialog({
  open,
  onClose,
  locations,
  today,
  canBackdate,
  preset,
}: {
  open: boolean
  onClose: () => void
  locations: LocationRow[]
  today: string
  canBackdate: boolean
  preset?: { kind?: MovementKind; fromId?: string; toId?: string }
}) {
  const { t, i18n } = useTranslation()
  const record = useRecordMovement()
  const personal = preset?.kind === 'PersonalFunding'
  const [kind, setKind] = useState<MovementKind>(preset?.kind ?? 'Receipt')
  const [fromId, setFromId] = useState(preset?.fromId ?? '')
  const [toId, setToId] = useState(preset?.toId ?? '')
  const [amount, setAmount] = useState('')
  const [toAmount, setToAmount] = useState('')
  const [rate, setRate] = useState('')
  const [on, setOn] = useState(today)
  const [counterparty, setCounterparty] = useState('')
  const [recipient, setRecipient] = useState('')
  const [description, setDescription] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [exception, setException] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [booking, setBooking] = useState<Booking>(noBooking)

  const open_ = locations.filter((l) => !l.closedOn)
  const from = needsFrom(kind) ? open_.find((l) => l.id === fromId) : undefined
  const toChoices = open_.filter((l) =>
    kind === 'Transfer' ? l.id !== fromId && (!from || l.currency === from.currency)
      : kind === 'Exchange' ? l.id !== fromId && (!from || l.currency !== from.currency)
        : true,
  )
  // Opened from a location, it's preset as both ends: a transfer from it can't also go to it.
  const to = needsTo(kind) ? toChoices.find((l) => l.id === toId) : undefined
  const currency = from?.currency ?? to?.currency
  const exchangeToUsd = kind === 'Exchange' && to?.currency === 'USD'
  const askRate = currency !== undefined && currency !== 'USD' && !exchangeToUsd

  function submit() {
    const value = parseAmount(amount)
    if ((needsFrom(kind) && !from) || (needsTo(kind) && !to) || value === null) {
      setError(t('treasury.record.incomplete'))
      return
    }
    if (kind === 'Exchange' && parseAmount(toAmount) === null) {
      setError(t('treasury.record.incomplete'))
      return
    }
    if (askRate && !(Number(rate) > 0)) {
      setError(t('treasury.record.rateNeeded', { currency }))
      return
    }
    if (!file && !exception.trim()) {
      setError(t('treasury.record.proofNeeded'))
      return
    }
    if (kind === 'Payment' && bookingIncomplete(booking)) {
      setError(t('budgets.booking.classNeeded'))
      return
    }
    if (from && value > from.balance) {
      setError(t('treasury.record.insufficient', { money: formatMoney({ amount: from.balance, currency: from.currency }, i18n.language) }))
      return
    }
    const form = new FormData()
    form.append('kind', kind)
    if (from) form.append('fromId', from.id)
    if (to) form.append('toId', to.id)
    form.append('amount', String(value))
    if (kind === 'Exchange') form.append('toAmount', toAmount.trim())
    if (askRate) form.append('usdRate', rate.trim())
    form.append('operationOn', on)
    if (counterparty.trim()) form.append('counterparty', counterparty.trim())
    if (recipient.trim()) form.append('actualRecipient', recipient.trim())
    if (description.trim()) form.append('description', description.trim())
    if (exception.trim()) form.append('exceptionReason', exception.trim())
    if (file) form.append('file', file)
    if (kind === 'Payment') appendBooking(form, booking)
    setError(null)
    record.reset()
    record.mutate(form, {
      onSuccess: onClose,
      onError: (e) => {
        const code = e instanceof ApiError ? e.code : undefined
        if (code === 'over_budget') return
        setError(code && ['insufficient', 'period_closed', 'backdate_not_allowed', 'future_date', 'location_closed'].includes(code)
          ? t(`treasury.errors.${code}`)
          : e instanceof ApiError && e.status === 400 ? Object.values(e.errors).flat()[0] ?? t('common.saveError') : t('common.saveError'))
      },
    })
  }

  return (
    <Dialog
      open={open}
      title={personal ? t('treasury.record.personalTitle') : t('treasury.record.title')}
      subtitle={personal ? t('treasury.record.personalNote') : undefined}
      submitLabel={t('treasury.record.save')}
      submitting={record.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <OverBudget error={record.error} />
      {!personal && (
        <label className="field">
          <span>{t('treasury.record.kind')}</span>
          <select value={kind} onChange={(e) => setKind(e.target.value as MovementKind)}>
            {enteredKinds.map((k) => (
              <option key={k} value={k}>
                {t(`treasury.kinds.${k}`)}
              </option>
            ))}
          </select>
        </label>
      )}
      {needsFrom(kind) && (
        <label className="field">
          <span>{t('treasury.record.from')}</span>
          <select value={fromId} onChange={(e) => setFromId(e.target.value)}>
            <option value="">—</option>
            {open_.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name} · {formatMoney({ amount: l.balance, currency: l.currency }, i18n.language)}
              </option>
            ))}
          </select>
        </label>
      )}
      {needsTo(kind) && !personal && (
        <label className="field">
          <span>{t('treasury.record.to')}</span>
          <select value={to?.id ?? ''} onChange={(e) => setToId(e.target.value)}>
            <option value="">—</option>
            {toChoices.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name} ({l.currency})
              </option>
            ))}
          </select>
        </label>
      )}
      <div className="toolbar">
        <label className="field">
          <span>{currency ? t('treasury.record.amountIn', { currency }) : t('treasury.record.amount')}</span>
          <input inputMode="decimal" dir="ltr" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        {kind === 'Exchange' && (
          <label className="field">
            <span>{to ? t('treasury.record.receivedIn', { currency: to.currency }) : t('treasury.record.received')}</span>
            <input inputMode="decimal" dir="ltr" value={toAmount} onChange={(e) => setToAmount(e.target.value)} />
          </label>
        )}
        {askRate && (
          <label className="field">
            <span>{t('treasury.record.rate', { currency })}</span>
            <input inputMode="decimal" dir="ltr" value={rate} onChange={(e) => setRate(e.target.value)} />
          </label>
        )}
        <label className="field">
          <span>{t('treasury.record.on')}</span>
          <input type="date" value={on} max={today} disabled={!canBackdate} onChange={(e) => setOn(e.target.value)} />
        </label>
      </div>
      {!canBackdate && <small className="muted">{t('treasury.record.todayOnly')}</small>}
      <div className="toolbar">
        <label className="field">
          <span>{t('treasury.record.counterparty')}</span>
          <input value={counterparty} maxLength={200} onChange={(e) => setCounterparty(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('treasury.record.recipient')}</span>
          <input value={recipient} maxLength={200} onChange={(e) => setRecipient(e.target.value)} />
        </label>
      </div>
      {kind === 'Payment' && !personal && <BookingFields value={booking} onChange={setBooking} />}
      <label className="field">
        <span>{t('treasury.record.description')}</span>
        <input value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <div className="field">
        <span>{t('treasury.record.proof')}</span>
        <FileDrop file={file} onChange={setFile} />
      </div>
      {!file && <small className="muted">{t('treasury.record.exceptionNote')}</small>}
      {!file && (
        <label className="field">
          <span>{t('treasury.record.exception')}</span>
          <input value={exception} maxLength={500} onChange={(e) => setException(e.target.value)} />
        </label>
      )}
    </Dialog>
  )
}
