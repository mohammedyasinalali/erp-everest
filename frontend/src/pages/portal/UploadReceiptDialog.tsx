import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { InstallmentRow } from '../../agents/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { fileProblem, uploadRefused } from '../../lib/uploads'
import { useSubmitReceipt } from '../../portal/api'

const currencies: Currency[] = ['USD', 'EUR', 'TRY']

/**
 * Upload the bank receipt for an installment. Opened from a row (installment fixed) or from the
 * banner (the agent picks one of the installments still needing a receipt).
 */
export default function UploadReceiptDialog({
  open,
  installment,
  choices,
  onClose,
}: {
  open: boolean
  installment: InstallmentRow | null
  choices: InstallmentRow[]
  onClose: () => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const submit = useSubmitReceipt()
  const [selectedId, setSelectedId] = useState('')
  const [paidOn, setPaidOn] = useState(todayIso())
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  const selected = installment ?? choices.find((c) => c.id === selectedId) ?? null

  function prefill(row: InstallmentRow | null) {
    setAmount(row ? String(row.amount.amount) : '')
    setCurrency(row?.amount.currency ?? 'USD')
  }

  // Fresh form every time the dialog opens.
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      const first = installment ?? choices[0] ?? null
      setSelectedId(first?.id ?? '')
      setPaidOn(todayIso())
      prefill(first)
      setFile(null)
      setProblem(null)
    }
  }

  const label = (row: InstallmentRow) =>
    `${row.studentName} · ${row.universityName} · ${formatMoney(row.amount, lang)} · ${formatDate(row.dueOn, lang)}`

  function send() {
    const value = parseAmount(amount)
    if (!selected || !value || !file) return
    setProblem(null)
    submit.mutate(
      { installmentId: selected.id, paidOn, amount: value, currency, file },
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
      title={t('upload.title')}
      submitLabel={submit.isPending ? t('upload.sending') : t('upload.submit')}
      submitting={submit.isPending}
      check={() => ({ amount: !parseAmount(amount) && t('form.amount'), file: fileProblem(file, t) })}
      problem={problem}
      onSubmit={send}
      onClose={onClose}
    >
      {installment ? (
        <div className="field">
          <span>{t('upload.installment')}</span>
          <div className="box" style={{ background: 'var(--bg)', border: 0, padding: '10px 14px' }}>
            {installment.studentName} · {installment.universityName} · {formatMoney(installment.amount, lang)}
          </div>
        </div>
      ) : (
        <label className="field">
          <span>{t('upload.installment')}</span>
          <select
            name="installmentId"
            required
            value={selectedId}
            onChange={(e) => {
              setSelectedId(e.target.value)
              prefill(choices.find((c) => c.id === e.target.value) ?? null)
            }}
          >
            {choices.map((c) => (
              <option key={c.id} value={c.id}>
                {label(c)}
              </option>
            ))}
          </select>
        </label>
      )}

      <label className="field">
        <span>{t('upload.paidOn')}</span>
        <input name="paidOn" type="date" required max={todayIso()} value={paidOn} onChange={(e) => setPaidOn(e.target.value)} />
      </label>

      <div className="field">
        <span id="amount-label">{t('upload.amount')}</span>
        <div style={{ display: 'flex', gap: 10 }}>
          <input
            name="amount"
            aria-labelledby="amount-label"
            dir="ltr"
            type="number"
            inputMode="decimal"
            min="0.01"
            step="0.01"
            required
            value={amount}
            onChange={(e) => setAmount(e.target.value)}
            style={{ flex: 1 }}
          />
          <select
            name="currency"
            aria-label={t('upload.currency')}
            value={currency}
            onChange={(e) => setCurrency(e.target.value as Currency)}
            style={{ width: 110 }}
          >
            {currencies.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </div>
      </div>

      <FileDrop file={file} onChange={setFile} />
    </Dialog>
  )
}
