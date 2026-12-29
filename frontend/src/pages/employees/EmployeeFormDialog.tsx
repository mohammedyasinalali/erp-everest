import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import { useAvailableUsers, useManagers, useSaveEmployee } from '../../employees/api'
import { departments, type Department, type EmployeeProfile } from '../../employees/types'
import { ApiError } from '../../lib/api'
import { parseAmount, todayIso, type Currency } from '../../lib/format'
import { refused } from '../../lib/refusal'

/** Add an employee, or edit one when `employee` is given. */
export default function EmployeeFormDialog({
  open,
  employee,
  onClose,
  onSaved,
}: {
  open: boolean
  employee?: EmployeeProfile
  onClose: () => void
  onSaved: (employee: EmployeeProfile) => void
}) {
  const { t } = useTranslation()
  const save = useSaveEmployee(employee?.id)
  const users = useAvailableUsers(open)
  const managers = useManagers(open)
  const [form, setForm] = useState({
    fullName: '',
    jobTitle: '',
    department: 'Admissions' as Department,
    phone: '',
    email: '',
    hiredOn: todayIso(),
    annualLeaveDays: '14',
    notes: '',
    userId: '',
    managerId: '',
    salary: '',
    salaryCurrency: 'TRY' as Currency,
  })
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setForm({
        fullName: employee?.fullName ?? '',
        jobTitle: employee?.jobTitle ?? '',
        department: employee?.department ?? 'Admissions',
        phone: employee?.phone ?? '',
        email: employee?.email ?? '',
        hiredOn: employee?.hiredOn ?? todayIso(),
        annualLeaveDays: String(employee?.annualLeaveDays ?? 14),
        notes: employee?.notes ?? '',
        userId: employee?.userId ?? '',
        managerId: employee?.manager?.id ?? '',
        salary: employee?.monthlySalary ? String(employee.monthlySalary.amount) : '',
        salaryCurrency: employee?.monthlySalary?.currency ?? 'TRY',
      })
      setProblem(null)
    }
  }

  const set = (key: keyof typeof form) => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [key]: e.target.value }))

  const check = () => ({
    monthlySalary: form.salary.trim() && parseAmount(form.salary) === null && t('form.amount'),
    managerId: form.managerId && form.managerId === form.userId && t('employees.errors.manager'),
  })

  function submit() {
    const salary = parseAmount(form.salary)
    setProblem(null)
    save.mutate(
      {
        fullName: form.fullName.trim(),
        jobTitle: form.jobTitle.trim(),
        department: form.department,
        phone: form.phone.trim(),
        email: form.email.trim() || null,
        hiredOn: form.hiredOn,
        annualLeaveDays: Number(form.annualLeaveDays),
        notes: form.notes.trim() || null,
        userId: form.userId || null,
        monthlySalary: salary === null ? null : { amount: salary, currency: form.salaryCurrency },
        managerId: form.managerId || null,
      },
      {
        onSuccess: onSaved,
        onError: (err) =>
          setProblem(
            // The account a decided departure acts on isn't swapped under it.
            err instanceof ApiError && err.code === 'departure_open'
              ? { fields: { userId: t('employees.errors.departure_open') } }
              : refused(err, t, {
                  email: t('form.badEmail'),
                  hiredOn: t('employees.errors.hiredOn'),
                  monthlySalary: t('form.amount'),
                  userId: t('employees.errors.login'),
                  managerId: t('employees.errors.manager'),
                }),
          ),
      },
    )
  }

  // The current link isn't in "available users" (it's taken by this employee), so keep it as an option.
  const userOptions = [
    ...(employee?.userId && employee.loginEmail
      ? [{ id: employee.userId, label: `${employee.fullName} · ${employee.loginEmail}` }]
      : []),
    ...(users.data ?? []).map((u) => ({ id: u.id, label: `${u.fullName} · ${u.email}` })),
  ]

  return (
    <Dialog
      open={open}
      title={employee ? t('employees.form.editTitle') : t('employees.form.addTitle')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('agents.form.fullName')}</span>
        <input name="fullName" required maxLength={200} value={form.fullName} onChange={set('fullName')} />
      </label>
      <div className="field-row">
        <label className="field">
          <span>{t('employees.form.jobTitle')}</span>
          <input name="jobTitle" required maxLength={120} value={form.jobTitle} onChange={set('jobTitle')} />
        </label>
        <label className="field">
          <span>{t('employees.form.department')}</span>
          <select name="department" value={form.department} onChange={set('department')}>
            {departments.map((d) => (
              <option key={d} value={d}>
                {t(`departments.${d}`)}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('agents.form.phone')}</span>
          <input name="phone" required dir="ltr" type="tel" maxLength={40} value={form.phone} onChange={set('phone')} />
        </label>
        <label className="field">
          <span>{t('agents.form.email')}</span>
          <input name="email" dir="ltr" type="email" maxLength={254} value={form.email} onChange={set('email')} />
        </label>
      </div>
      <div className="field-row">
        <label className="field">
          <span>{t('employees.form.hiredOn')}</span>
          <input name="hiredOn" required type="date" max={employee?.leftOn ?? undefined} value={form.hiredOn} onChange={set('hiredOn')} />
        </label>
        <label className="field">
          <span>{t('employees.form.annualLeave')}</span>
          <input
            name="annualLeaveDays"
            required
            type="number"
            min={0}
            max={60}
            value={form.annualLeaveDays}
            onChange={set('annualLeaveDays')}
          />
        </label>
      </div>
      <div className="field">
        <span id="salary-label">{t('employees.form.salary')}</span>
        <div style={{ display: 'flex', gap: 10 }}>
          <input
            name="monthlySalary"
            aria-labelledby="salary-label"
            dir="ltr"
            type="number"
            inputMode="decimal"
            min="0.01"
            step="0.01"
            value={form.salary}
            onChange={set('salary')}
            style={{ flex: 1, minWidth: 0 }}
          />
          <select
            name="monthlySalary.currency"
            aria-label={t('upload.currency')}
            value={form.salaryCurrency}
            onChange={set('salaryCurrency')}
            style={{ width: 110 }}
          >
            {(['TRY', 'USD', 'EUR'] as Currency[]).map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </div>
        <small className="muted">{t('employees.form.salaryHint')}</small>
      </div>
      <label className="field">
        <span>{t('employees.form.login')}</span>
        <select name="userId" value={form.userId} onChange={set('userId')}>
          <option value="">{t('employees.form.noLogin')}</option>
          {userOptions.map((u) => (
            <option key={u.id} value={u.id}>
              {u.label}
            </option>
          ))}
        </select>
        <small className="muted">{t('employees.form.loginHint')}</small>
      </label>
      <label className="field">
        <span>{t('employees.form.manager')}</span>
        <select name="managerId" value={form.managerId} onChange={set('managerId')}>
          <option value="">{t('employees.form.noManager')}</option>
          {/* Keep the current manager even if they're no longer in a manager's position. */}
          {employee?.manager && !(managers.data ?? []).some((m) => m.id === employee.manager!.id) && (
            <option value={employee.manager.id}>{employee.manager.name}</option>
          )}
          {(managers.data ?? [])
            .filter((m) => m.id !== form.userId || m.id === form.managerId)
            .map((m) => (
              <option key={m.id} value={m.id}>
                {m.fullName}
              </option>
            ))}
        </select>
        <small className="muted">{t('employees.form.managerHint')}</small>
      </label>
      <label className="field">
        <span>{t('agents.form.notes')}</span>
        <textarea name="notes" maxLength={4000} value={form.notes} onChange={set('notes')} />
      </label>
    </Dialog>
  )
}
