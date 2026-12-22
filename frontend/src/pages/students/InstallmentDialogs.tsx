import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { fileProblem, uploadRefused } from '../../lib/uploads'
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
          name="amount"
          required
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
        <select name="currency" aria-label={t('upload.currency')} value={currency} onChange={(e) => onCurrency(e.target.value as Currency)}>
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
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      const last = enrollment?.installments.at(-1)
      setAmount(installment ? String(installment.amount.amount) : last ? String(last.amount.amount) : '')
      setCurrency(installment?.amount.currency ?? last?.amount.currency ?? 'USD')
      setDueOn(installment?.dueOn ?? todayIso())
      setProblem(null)
    }
  }

  function submit() {
    const value = parseAmount(amount)
    if (!enrollment || !value) return
    save.mutate(
      { enrollmentId: enrollment.id, installmentId: installment?.id, amount: value, currency, dueOn },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            refused(err, t, {
              installment: t('students.installment.locked'),
              amount: t('students.installment.belowSplit'),
              currency: t('students.installment.splitCurrency'),
            }),
          ),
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
      check={() => ({ amount: !parseAmount(amount) && t('form.amount') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <MoneyField label={t('students.installment.amount')} amount={amount} currency={currency} onAmount={setAmount} onCurrency={setCurrency} />
      <label className="field">
        <span>{t('students.installment.dueOn')}</span>
        <input name="dueOn" type="date" required value={dueOn} onChange={(e) => setDueOn(e.target.value)} />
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
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setPaidOn(todayIso())
      setAmount(installment ? String(installment.amount.amount) : '')
      setCurrency(installment?.amount.currency ?? 'USD')
      setFile(null)
      setProblem(null)
    }
  }

  function submit() {
    const value = parseAmount(amount)
    if (!installment || !value || !file) return
    setProblem(null)
    record.mutate(
      { installmentId: installment.id, paidOn, amount: value, currency, file },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            err instanceof ApiError && err.status === 409
              ? { text: t('upload.errors.exists') }
              : uploadRefused(err, t, { paidOn: t('upload.errors.date'), amount: t('form.amount') }),
          ),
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
      check={() => ({ amount: !parseAmount(amount) && t('form.amount'), file: fileProblem(file, t) })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('upload.paidOn')}</span>
        <input name="paidOn" type="date" required max={todayIso()} value={paidOn} onChange={(e) => setPaidOn(e.target.value)} />
      </label>
      <MoneyField label={t('upload.amount')} amount={amount} currency={currency} onAmount={setAmount} onCurrency={setCurrency} />
      <FileDrop file={file} onChange={setFile} />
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
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setAmount(enrollment?.commission ? String(enrollment.commission.amount.amount) : '')
      setCurrency(enrollment?.commission?.amount.currency ?? enrollment?.installments[0]?.amount.currency ?? 'USD')
      setProblem(null)
    }
  }

  function save(remove: boolean) {
    if (!enrollment) return
    const value = parseAmount(amount)
    set.mutate(
      { enrollmentId: enrollment.id, amount: remove ? null : { amount: value!, currency } },
      {
        onSuccess: onClose,
        // The API answers a commission that was just paid or changed with a validation problem on "amount" (or a
        // conflict): the amount itself was checked here. A share above Everest's own commission is named "cap".
        onError: (err) => {
          if (!(err instanceof ApiError)) setProblem({ text: t('common.saveError') })
          else if (err.status === 403) setProblem({ text: t('students.commission.ownerOnly') })
          else if ('cap' in err.errors) setProblem({ fields: { amount: t('students.commission.cap') } })
          else if (err.status === 409 || 'amount' in err.errors) setProblem({ text: t('students.commission.locked') })
          else setProblem(refused(err, t, { currency: t('students.commission.currency') }))
        },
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
      check={() => ({ amount: !parseAmount(amount) && t('form.amount') })}
      problem={problem}
      onSubmit={() => save(false)}
      onClose={onClose}
    >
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
