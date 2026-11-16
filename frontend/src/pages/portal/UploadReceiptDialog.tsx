import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { InstallmentRow } from '../../agents/types'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import { ApiError } from '../../lib/api'
import { isAcceptedFile, MAX_FILE_BYTES } from '../../lib/files'
import { formatDate, formatMoney, todayIso, type Currency } from '../../lib/format'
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
  const [error, setError] = useState<string | null>(null)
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
      setError(null)
    }
  }

  const label = (row: InstallmentRow) =>
    `${row.studentName} · ${row.universityName} · ${formatMoney(row.amount, lang)} · ${formatDate(row.dueOn, lang)}`

  function send() {
    const value = Number(amount)
    if (!selected) return
    if (!paidOn || paidOn > todayIso()) return setError(t('upload.errors.date'))
    if (!(value > 0) || Math.round(value * 100) !== value * 100) return setError(t('upload.errors.amount'))
    if (!file) return setError(t('upload.errors.noFile'))
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))

    setError(null)
    submit.mutate(
      { installmentId: selected.id, paidOn, amount: value, currency, file },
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
      title={t('upload.title')}
      submitLabel={submit.isPending ? t('upload.sending') : t('upload.submit')}
      submitting={submit.isPending}
      onSubmit={send}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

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
        <input type="date" required max={todayIso()} value={paidOn} onChange={(e) => setPaidOn(e.target.value)} />
      </label>

      <div className="field">
        <span id="amount-label">{t('upload.amount')}</span>
        <div style={{ display: 'flex', gap: 10 }}>
          <input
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

      <FileDrop
        file={file}
        onChange={(next) => {
          setFile(next)
          setError(null)
        }}
      />
    </Dialog>
  )
}
