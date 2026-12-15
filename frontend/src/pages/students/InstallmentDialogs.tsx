import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import { ApiError } from '../../lib/api'
import { isAcceptedFile, MAX_FILE_BYTES } from '../../lib/files'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { useRecordPayment, useSaveInstallment, useSetCommission } from '../../students/api'
import type { EnrollmentView, StudentInstallment } from '../../students/types'

function MoneyField({
  label,
  amount,
  currency,
  onAmount,
  onCurrency,
  placeholder,
}: {
  label: string
  amount: string
  currency: Currency
  onAmount: (v: string) => void
  onCurrency: (c: Currency) => void
  placeholder?: string
}) {
  const { t } = useTranslation()
  const id = `money-${label.length}-${label.charCodeAt(0)}`
  return (
    <div className="field">
      <span id={id}>{label}</span>
      <div className="money-input">
        <input
          aria-labelledby={id}
          dir="ltr"
          type="number"
          inputMode="decimal"
          min="0.01"
          step="0.01"
          placeholder={placeholder}
          value={amount}
          onChange={(e) => onAmount(e.target.value)}
        />
        <select aria-label={t('upload.currency')} value={currency} onChange={(e) => onCurrency(e.target.value as Currency)}>
          {currencies.map((c) => (
            <option key={c}>{c}</option>
          ))}
        </select>
      </div>
    </div>
  )
}

/** Add an installment to an enrollment, or change one's amount and due date. */
export function InstallmentDialog({
  open,
  enrollment,
  installment,
  onClose,
}: {
  open: boolean
  enrollment: EnrollmentView | null
  installment: StudentInstallment | null
  onClose: () => void
}) {
  const { t } = useTranslation()
  const save = useSaveInstallment()
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [dueOn, setDueOn] = useState(todayIso())
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      const last = enrollment?.installments.at(-1)
      setAmount(installment ? String(installment.amount.amount) : last ? String(last.amount.amount) : '')
      setCurrency(installment?.amount.currency ?? last?.amount.currency ?? 'USD')
      setDueOn(installment?.dueOn ?? todayIso())
      setError(null)
    }
  }

  function submit() {
    const value = parseAmount(amount)
    if (!enrollment) return
    if (!value) return setError(t('upload.errors.amount'))
    if (!dueOn) return setError(t('students.installment.dueRequired'))
    save.mutate(
      { enrollmentId: enrollment.id, installmentId: installment?.id, amount: value, currency, dueOn },
      {
        onSuccess: onClose,
        onError: (err) =>
          setError(err instanceof ApiError && err.status === 400 ? t('students.installment.locked') : t('common.saveError')),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={installment ? t('students.installment.editTitle', { number: installment.number }) : t('students.installment.addTitle')}
      subtitle={enrollment?.university.name}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <MoneyField label={t('students.installment.amount')} amount={amount} currency={currency} onAmount={setAmount} onCurrency={setCurrency} />
      <label className="field">
        <span>{t('students.installment.dueOn')}</span>
        <input type="date" required value={dueOn} onChange={(e) => setDueOn(e.target.value)} />
      </label>
      <p className="muted" style={{ fontSize: 13, margin: 0 }}>
        {t('students.installment.renumberHint')}
      </p>
    </Dialog>
  )
}

/** Staff record a payment with its bank receipt; it's confirmed at once. */
export function RecordPaymentDialog({
  open,
  installment,
  universityName,
  onClose,
}: {
  open: boolean
  installment: StudentInstallment | null
  universityName: string
  onClose: () => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const record = useRecordPayment()
  const [paidOn, setPaidOn] = useState(todayIso())
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setPaidOn(todayIso())
      setAmount(installment ? String(installment.amount.amount) : '')
      setCurrency(installment?.amount.currency ?? 'USD')
      setFile(null)
      setError(null)
    }
  }

  function submit() {
    const value = parseAmount(amount)
    if (!installment) return
    if (!paidOn || paidOn > todayIso()) return setError(t('upload.errors.date'))
    if (!value) return setError(t('upload.errors.amount'))
    if (!file) return setError(t('upload.errors.noFile'))
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))
    setError(null)
    record.mutate(
      { installmentId: installment.id, paidOn, amount: value, currency, file },
      {
        onSuccess: onClose,
        onError: (err) => {
          if (err instanceof ApiError && err.status === 409) setError(t('upload.errors.exists'))
          else if (err instanceof ApiError && err.status === 400) setError(t('upload.errors.invalid'))
          else setError(t('upload.errors.network'))
        },
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('students.payment.title')}
      subtitle={
        installment
          ? t('students.payment.subtitle', {
              number: installment.number,
              university: universityName,
              amount: formatMoney(installment.amount, lang),
              date: formatDate(installment.dueOn, lang, { withYear: true }),
            })
          : undefined
      }
      submitLabel={record.isPending ? t('upload.sending') : t('students.payment.submit')}
      submitting={record.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('upload.paidOn')}</span>
        <input type="date" required max={todayIso()} value={paidOn} onChange={(e) => setPaidOn(e.target.value)} />
      </label>
      <MoneyField label={t('upload.amount')} amount={amount} currency={currency} onAmount={setAmount} onCurrency={setCurrency} />
      <FileDrop
        file={file}
        onChange={(next) => {
          setFile(next)
          setError(null)
        }}
      />
      <p className="muted" style={{ fontSize: 13, margin: '10px 0 0' }}>
        {t('students.payment.hint')}
      </p>
    </Dialog>
  )
}

/** Set, change or remove the agent's commission for an enrollment (until it's paid). */
export function CommissionDialog({
  open,
  enrollment,
  agentName,
  onClose,
}: {
  open: boolean
  enrollment: EnrollmentView | null
  agentName: string
  onClose: () => void
}) {
  const { t } = useTranslation()
  const set = useSetCommission()
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setAmount(enrollment?.commission ? String(enrollment.commission.amount.amount) : '')
      setCurrency(enrollment?.commission?.amount.currency ?? enrollment?.installments[0]?.amount.currency ?? 'USD')
      setError(null)
    }
  }

  function save(remove: boolean) {
    if (!enrollment) return
    const value = parseAmount(amount)
    if (!remove && !value) return setError(t('students.commission.invalid'))
    set.mutate(
      { enrollmentId: enrollment.id, amount: remove ? null : { amount: value!, currency } },
      {
        onSuccess: onClose,
        // The API answers a commission that was just paid or changed with a validation problem on
        // "amount" (or a conflict); anything else (network, server) is a plain save error.
        // A share above Everest's commission (cap), in another currency, or entered by someone other than the agent's
        // account owner (403) has its own message.
        onError: (err) =>
          setError(
            !(err instanceof ApiError)
              ? t('common.saveError')
              : err.status === 403
                ? t('students.commission.ownerOnly')
                : err.status === 400 && 'cap' in err.errors
                  ? t('students.commission.cap')
                  : err.status === 400 && 'currency' in err.errors
                    ? t('students.commission.currency')
                    : err.status === 409 || (err.status === 400 && 'amount' in err.errors)
                      ? t('students.commission.locked')
                      : t('common.saveError'),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('students.commission.title')}
      subtitle={enrollment ? `${enrollment.university.name} · ${agentName}` : undefined}
      submitLabel={t('common.save')}
      submitting={set.isPending}
      onSubmit={() => save(false)}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <MoneyField label={t('students.commission.amount')} amount={amount} currency={currency} onAmount={setAmount} onCurrency={setCurrency} />
      <p className="muted" style={{ fontSize: 13, margin: '0 0 10px' }}>
        {t('students.commission.hint')}
      </p>
      {enrollment?.commission && (
        <button type="button" className="link-btn danger-text" disabled={set.isPending} onClick={() => save(true)}>
          {t('students.commission.remove')}
        </button>
      )}
    </Dialog>
  )
}
