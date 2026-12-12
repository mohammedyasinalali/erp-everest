import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { buildPlan, useAddEnrollment, useSaveUniversity, useUniversities, useUpdateEnrollment } from '../../students/api'
import type { EnrollmentView, StudentProfile } from '../../students/types'

const NEW_UNIVERSITY = '__new__'

/**
 * Enroll a student at a university with an installment plan (and the agent's commission), or edit
 * an enrollment's university, program and date when `enrollment` is given.
 */
export default function EnrollmentFormDialog({
  open,
  student,
  enrollment,
  onClose,
}: {
  open: boolean
  student: StudentProfile
  enrollment?: EnrollmentView
  onClose: () => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const universities = useUniversities()
  const add = useAddEnrollment(student.id)
  const update = useUpdateEnrollment()
  const saveUniversity = useSaveUniversity()

  const [universityId, setUniversityId] = useState('')
  const [newName, setNewName] = useState('')
  const [newCountry, setNewCountry] = useState('')
  const [program, setProgram] = useState('')
  const [enrolledOn, setEnrolledOn] = useState(todayIso())
  const [count, setCount] = useState('2')
  const [amount, setAmount] = useState('')
  const [currency, setCurrency] = useState<Currency>('USD')
  const [firstDueOn, setFirstDueOn] = useState(todayIso())
  const [every, setEvery] = useState('6')
  const [commission, setCommission] = useState('')
  const [commissionCurrency, setCommissionCurrency] = useState<Currency>('USD')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUniversityId(enrollment?.university.id ?? '')
      setNewName('')
      setNewCountry('')
      setProgram(enrollment?.program ?? '')
      setEnrolledOn(enrollment?.enrolledOn ?? todayIso())
      setCount('2')
      setAmount('')
      setCurrency('USD')
      setFirstDueOn(todayIso())
      setEvery('6')
      setCommission('')
      setCommissionCurrency('USD')
      setError(null)
    }
  }

  const editing = enrollment !== undefined
  const installmentCount = Number(count)
  const installmentAmount = parseAmount(amount)
  const plan =
    !editing && installmentAmount && installmentCount >= 1 && installmentCount <= 60 && firstDueOn
      ? buildPlan(installmentCount, installmentAmount, currency, firstDueOn, Math.max(1, Number(every) || 1))
      : []
  const pending = add.isPending || update.isPending || saveUniversity.isPending

  function fail(err: unknown) {
    setError(err instanceof ApiError && err.status === 400 ? t('students.enrollment.invalid') : t('common.saveError'))
  }

  async function submit() {
    setError(null)
    if (!universityId) return setError(t('students.enrollment.chooseUniversity'))
    if (universityId === NEW_UNIVERSITY && (!newName.trim() || !newCountry.trim()))
      return setError(t('students.enrollment.newUniversityRequired'))
    if (!editing) {
      if (!(installmentCount >= 0 && installmentCount <= 60 && Number.isInteger(installmentCount)))
        return setError(t('students.enrollment.countInvalid'))
      if (installmentCount > 0 && !installmentAmount) return setError(t('upload.errors.amount'))
      if (installmentCount > 0 && !firstDueOn) return setError(t('students.enrollment.firstDueRequired'))
      if (commission.trim() && !parseAmount(commission)) return setError(t('students.commission.invalid'))
    }

    try {
      let id = universityId
      if (universityId === NEW_UNIVERSITY) {
        const created = await saveUniversity.mutateAsync({ name: newName.trim(), country: newCountry.trim(), city: null })
        id = created.id
        setUniversityId(id)
      }
      if (editing) {
        await update.mutateAsync({ id: enrollment.id, universityId: id, program: program.trim() || null, enrolledOn })
      } else {
        await add.mutateAsync({
          universityId: id,
          program: program.trim() || null,
          enrolledOn,
          installments: installmentCount > 0 ? plan : [],
          commission: commission.trim() ? { amount: parseAmount(commission)!, currency: commissionCurrency } : null,
        })
      }
      onClose()
    } catch (err) {
      if (err instanceof ApiError && err.code === 'duplicate_name') setError(t('settings.universities.duplicate'))
      else fail(err)
    }
  }

  return (
    <Dialog
      open={open}
      title={editing ? t('students.enrollment.editTitle') : t('students.enrollment.addTitle')}
      subtitle={student.fullName}
      submitLabel={t('common.save')}
      submitting={pending}
      onSubmit={() => void submit()}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <label className="field">
        <span>{t('students.enrollment.university')}</span>
        <select required value={universityId} onChange={(e) => setUniversityId(e.target.value)}>
          <option value="" disabled>
            {t('students.enrollment.chooseUniversity')}
          </option>
          {(universities.data ?? []).map((u) => (
            <option key={u.id} value={u.id}>
              {u.name}
            </option>
          ))}
          <option value={NEW_UNIVERSITY}>+ {t('settings.universities.add')}</option>
        </select>
      </label>
      {universityId === NEW_UNIVERSITY && (
        <div className="field-row">
          <label className="field">
            <span>{t('settings.universities.name')}</span>
            <input dir="auto" maxLength={200} value={newName} onChange={(e) => setNewName(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('settings.universities.country')}</span>
            <input maxLength={100} value={newCountry} onChange={(e) => setNewCountry(e.target.value)} />
          </label>
        </div>
      )}

      <div className="field-row">
        <label className="field">
          <span>{t('students.enrollment.program')}</span>
          <input maxLength={200} value={program} onChange={(e) => setProgram(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('students.enrollment.enrolledOn')}</span>
          <input type="date" required value={enrolledOn} onChange={(e) => setEnrolledOn(e.target.value)} />
        </label>
      </div>

      {!editing && (
        <>
          <h3 className="form-section">{t('students.enrollment.plan')}</h3>
          <div className="field-row">
            <label className="field">
              <span>{t('students.enrollment.count')}</span>
              <input type="number" min={0} max={60} step={1} value={count} onChange={(e) => setCount(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('students.enrollment.every')}</span>
              <select value={every} onChange={(e) => setEvery(e.target.value)}>
                {[1, 2, 3, 4, 6, 12].map((m) => (
                  <option key={m} value={m}>
                    {t('students.enrollment.months', { count: m })}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {installmentCount > 0 && (
            <div className="field-row">
              <div className="field">
                <span id="plan-amount">{t('students.enrollment.amountEach')}</span>
                <div className="money-input">
                  <input
                    aria-labelledby="plan-amount"
                    dir="ltr"
                    type="number"
                    inputMode="decimal"
                    min="0.01"
                    step="0.01"
                    value={amount}
                    onChange={(e) => setAmount(e.target.value)}
                  />
                  <select aria-label={t('upload.currency')} value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
                    {currencies.map((c) => (
                      <option key={c}>{c}</option>
                    ))}
                  </select>
                </div>
              </div>
              <label className="field">
                <span>{t('students.enrollment.firstDue')}</span>
                <input type="date" value={firstDueOn} onChange={(e) => setFirstDueOn(e.target.value)} />
              </label>
            </div>
          )}
          {plan.length > 0 && (
            <p className="muted plan-preview" aria-live="polite">
              {plan.map((p) => formatDate(p.dueOn, lang, { withYear: true })).join(' · ')}
              <br />
              {t('students.enrollment.planTotal', {
                // Isolated (LRI…PDI) so "$7,500" doesn't flip inside Arabic text.
                total: `\u2066${formatMoney({ amount: plan.reduce((sum, p) => sum + p.amount, 0), currency }, lang)}\u2069`,
              })}
            </p>
          )}

          {student.agent && (
            <div className="field">
              <span id="commission-amount">{t('students.commission.label', { agent: student.agent.name })}</span>
              <div className="money-input">
                <input
                  aria-labelledby="commission-amount"
                  dir="ltr"
                  type="number"
                  inputMode="decimal"
                  min="0.01"
                  step="0.01"
                  placeholder={t('students.commission.optional')}
                  value={commission}
                  onChange={(e) => setCommission(e.target.value)}
                />
                <select
                  aria-label={t('upload.currency')}
                  value={commissionCurrency}
                  onChange={(e) => setCommissionCurrency(e.target.value as Currency)}
                >
                  {currencies.map((c) => (
                    <option key={c}>{c}</option>
                  ))}
                </select>
              </div>
            </div>
          )}
        </>
      )}
    </Dialog>
  )
}
