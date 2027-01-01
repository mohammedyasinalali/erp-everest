import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import AgreedShareNote from '../../agents/AgreedShareNote'
import { differsFromAgreed } from '../../agents/agreedShare'
import { useRateMatch } from '../../agents/api'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { ApiError } from '../../lib/api'
import { currencies, formatDate, formatMoney, parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { buildPlan, useAddEnrollment, useSaveUniversity, useUniversities, useUpdateEnrollment } from '../../students/api'
import type { EnrollmentView, StudentProfile } from '../../students/types'

const NEW_UNIVERSITY = '__new__'

/** The day before an ISO day. */
function dayBefore(day: string): string {
  const [year, month, date] = day.split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, date - 1)).toISOString().slice(0, 10)
}

/**
 * Enter a student's old registration at a university with an installment plan (and the agent's commission), or edit
 * a registration's university, program and date when `enrollment` is given. One entered by hand is dated before the
 * books opened: a new one comes from an application.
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
  const [commissionReason, setCommissionReason] = useState('')
  // The program asked about once the field is left, not on every key.
  const [programAsked, setProgramAsked] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUniversityId(enrollment?.university.id ?? '')
      setNewName('')
      setNewCountry('')
      setProgram(enrollment?.program ?? '')
      // An old registration's day is never today once the books are open: it is asked for.
      setEnrolledOn(enrollment?.enrolledOn ?? (student.handRegistrationsBefore ? '' : todayIso()))
      setCount('2')
      setAmount('')
      setCurrency('USD')
      setFirstDueOn(todayIso())
      setEvery('6')
      setCommission('')
      setCommissionCurrency('USD')
      setCommissionReason('')
      setProgramAsked('')
      setProblem(null)
    }
  }

  const editing = enrollment !== undefined
  // An application's registration follows it: here only its date is corrected.
  const follows = !!enrollment?.fromApplication
  // Entered by hand it is an old registration, dated before the books opened.
  const before = follows ? null : (student.handRegistrationsBefore ?? null)
  const entersShare = !editing && !!student.agent && student.canSetCommission
  // What the agent's own commission table gives for this university, program and day.
  const agreed = useRateMatch(
    student.agent?.id,
    universityId === NEW_UNIVERSITY ? '' : universityId,
    programAsked,
    enrolledOn,
    open && entersShare,
  ).data
  const shareDiffers = commission.trim() !== '' && differsFromAgreed(agreed, parseAmount(commission), commissionCurrency)
  const installmentCount = Number(count)
  const installmentAmount = parseAmount(amount)
  const plan =
    !editing && installmentAmount && installmentCount >= 1 && installmentCount <= 60 && firstDueOn
      ? buildPlan(installmentCount, installmentAmount, currency, firstDueOn, Math.max(1, Number(every) || 1))
      : []
  const pending = add.isPending || update.isPending || saveUniversity.isPending

  const check = () => ({
    amount: !editing && installmentCount > 0 && !installmentAmount && t('form.amount'),
    commission: !editing && commission.trim() && !parseAmount(commission) && t('form.amount'),
  })

  async function submit() {
    setProblem(null)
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
          ...(shareDiffers ? { commissionReason: commissionReason.trim() } : {}),
        })
      }
      onClose()
    } catch (err) {
      setProblem(
        err instanceof ApiError && err.code === 'duplicate_name'
          ? { fields: { name: t('settings.universities.duplicate') } }
          : err instanceof ApiError && err.code === 'from_application'
            ? { text: t('students.enrollment.fromApplication') }
            : refused(err, t, {
                universityId: t('form.needsChoice'),
                enrolledOn: t('students.enrollment.oldDate'),
                commission: t('students.commission.ownerOnly'),
                commissionReason: t('students.commission.reasonNeeded'),
              }),
      )
    }
  }

  return (
    <Dialog
      open={open}
      title={editing ? t('students.enrollment.editTitle') : t('students.enrollment.addTitle')}
      subtitle={follows ? `${student.fullName} · ${t('students.enrollment.fromApplication')}` : student.fullName}
      submitLabel={t('common.save')}
      submitting={pending}
      check={check}
      problem={problem}
      onSubmit={() => void submit()}
      onClose={onClose}
    >
      {!follows && (
        <p className="notice" role="note">
          {before
            ? t('students.enrollment.oldOnly', { date: formatDate(before, lang, { withYear: true }) })
            : t('students.enrollment.oldOnlyOpen')}
        </p>
      )}
      <label className="field">
        <span>{t('students.enrollment.university')}</span>
        <select name="universityId" required disabled={follows} value={universityId} onChange={(e) => setUniversityId(e.target.value)}>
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
            <input name="name" required dir="auto" maxLength={200} value={newName} onChange={(e) => setNewName(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('settings.universities.country')}</span>
            <input name="country" required maxLength={100} value={newCountry} onChange={(e) => setNewCountry(e.target.value)} />
          </label>
        </div>
      )}

      <div className="field-row">
        <label className="field">
          <span>{t('students.enrollment.program')}</span>
          <input
            name="program"
            maxLength={200}
            disabled={follows}
            value={program}
            onChange={(e) => setProgram(e.target.value)}
            onBlur={() => setProgramAsked(program)}
          />
        </label>
        <label className="field">
          <span>{t('students.enrollment.enrolledOn')}</span>
          <input
            name="enrolledOn"
            type="date"
            required
            max={before ? dayBefore(before) : undefined}
            value={enrolledOn}
            onChange={(e) => setEnrolledOn(e.target.value)}
          />
        </label>
      </div>

      {!editing && (
        <>
          <h3 className="form-section">{t('students.enrollment.plan')}</h3>
          <div className="field-row">
            <label className="field">
              <span>{t('students.enrollment.count')}</span>
              <input name="count" type="number" min={0} max={60} step={1} value={count} onChange={(e) => setCount(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('students.enrollment.every')}</span>
              <select name="every" value={every} onChange={(e) => setEvery(e.target.value)}>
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
                    name="amount"
                    required
                    aria-labelledby="plan-amount"
                    dir="ltr"
                    type="number"
                    inputMode="decimal"
                    min="0.01"
                    step="0.01"
                    value={amount}
                    onChange={(e) => setAmount(e.target.value)}
                  />
                  <select name="currency" aria-label={t('upload.currency')} value={currency} onChange={(e) => setCurrency(e.target.value as Currency)}>
                    {currencies.map((c) => (
                      <option key={c}>{c}</option>
                    ))}
                  </select>
                </div>
              </div>
              <label className="field">
                <span>{t('students.enrollment.firstDue')}</span>
                <input name="firstDueOn" type="date" required value={firstDueOn} onChange={(e) => setFirstDueOn(e.target.value)} />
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

          {entersShare && student.agent && (
            <div className="field">
              <span id="commission-amount">{t('students.commission.label', { agent: student.agent.name })}</span>
              <div className="money-input">
                <input
                  name="commission"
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
                  name="commissionCurrency"
                  aria-label={t('upload.currency')}
                  value={commissionCurrency}
                  onChange={(e) => setCommissionCurrency(e.target.value as Currency)}
                >
                  {currencies.map((c) => (
                    <option key={c}>{c}</option>
                  ))}
                </select>
              </div>
              <AgreedShareNote
                agreed={agreed}
                onUse={
                  agreed?.amount && (commission.trim() === '' || shareDiffers)
                    ? () => {
                        setCommission(String(agreed.amount!.amount))
                        setCommissionCurrency(agreed.amount!.currency)
                      }
                    : undefined
                }
              />
            </div>
          )}
          {entersShare && shareDiffers && (
            <label className="field">
              <span>{t('students.commission.reason')}</span>
              <textarea name="commissionReason" required rows={2} maxLength={500} value={commissionReason} onChange={(e) => setCommissionReason(e.target.value)} />
            </label>
          )}
        </>
      )}
    </Dialog>
  )
}
