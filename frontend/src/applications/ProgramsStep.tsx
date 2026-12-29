import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import Form from '../components/Form'
import { ApiError } from '../lib/api'
import { formatMoney, parseAmount, todayIso } from '../lib/format'
import ProgramsCatalog from '../programs/ProgramsCatalog'
import type { ProgramRow } from '../programs/types'
import { useApply } from './api'
import { intakesFrom, nextFall, type Intake } from './intakes'
import { missingPapers, requiredFor, requiredPapers } from './papers'
import PapersChecklist from './PapersChecklist'
import { openStages, type RegisteredStudent } from './types'

/** The API takes no more than this at once. */
const maxPrograms = 10
const same = (a: Intake, b: Intake) => a.term === b.term && a.year === b.year

/** The last step: one semester, and one program or more, each at another university. */
export default function ProgramsStep({
  student,
  base,
  allowFee,
  onBack,
  onApplied,
}: {
  student: RegisteredStudent
  base: string
  /** Staff may agree another fee than the catalog's. */
  allowFee: boolean
  onBack: () => void
  onApplied: (count: number) => void
}) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const apply = useApply(base)
  const [intakes] = useState(() => intakesFrom(todayIso()))
  const [intake, setIntake] = useState(() => nextFall(intakes))
  const [picked, setPicked] = useState<{ program: ProgramRow; fee: string }[]>([])
  const [error, setError] = useState<string | null>(null)
  const formId = useId()

  const own = student.applicant.degree ?? 'Bachelor'
  const pickedDegrees = picked.map((p) => p.program.degree)
  const missing = missingPapers(pickedDegrees, student.papersOnFile)
  // Papers only a picked program's degree needs, beyond those of the degree the file was opened for.
  const extra = requiredFor(pickedDegrees).filter((k) => !requiredPapers[own].includes(k) || missing.includes(k))
  const open = student.applications.filter((a) => openStages.includes(a.stage)).map((a) => a.university.id)

  function toggle(program: ProgramRow) {
    setError(null)
    setPicked((list) =>
      list.some((p) => p.program.id === program.id) ? list.filter((p) => p.program.id !== program.id) : [...list, { program, fee: '' }],
    )
  }

  /** An empty fee is the catalog's. */
  const checkFees = () =>
    Object.fromEntries(picked.map(({ fee }, i) => [`programs[${i}].fee`, fee.trim() && parseAmount(fee) === null && t('form.amount')]))

  function submit() {
    setError(null)
    apply.mutate(
      {
        intakeYear: intake.year,
        intakeTerm: intake.term,
        programs: picked.map((p) => ({ programId: p.program.id, fee: parseAmount(p.fee) })),
      },
      { onSuccess: (rows) => onApplied(rows.length), onError: (err) => setError(message(err)) },
    )
  }

  function message(err: unknown): string {
    if (!(err instanceof ApiError)) return t('common.saveError')
    const program = picked.find((p) => p.program.id === err.details.programId)?.program
    const named = (text: string) => (program ? `${program.university}: ${text}` : text)
    if (err.code === 'open_application_exists') return named(t('applications.errors.openExists'))
    if (err.code === 'quota_full') return named(t('applications.register.full'))
    if (err.code === 'papers_missing') return t('applications.register.papersFirst')
    return err.status === 400 ? t('applications.errors.invalid') : t('common.saveError')
  }

  /** Why this program can't be picked now, if so. */
  function blocked(row: ProgramRow): string | null {
    if (row.status === 'QuotaFull') return t('applications.register.full')
    if (open.includes(row.universityId)) return t('applications.register.openHere')
    if (picked.some((p) => p.program.universityId === row.universityId)) return t('applications.register.pickedHere')
    return picked.length >= maxPrograms ? t('applications.register.max', { count: maxPrograms }) : null
  }

  function rowAction(row: ProgramRow) {
    const chosen = picked.some((p) => p.program.id === row.id)
    const why = chosen ? null : blocked(row)
    if (why) return <small>{why}</small>
    return (
      <button
        type="button"
        className={`btn sm ${chosen ? '' : 'primary'}`}
        aria-pressed={chosen}
        aria-label={`${t('applications.register.pick')}: ${row.university} · ${row.name}`}
        onClick={() => toggle(row)}
      >
        {chosen ? `✓ ${t('applications.register.pickedOne')}` : t('applications.register.pick')}
      </button>
    )
  }

  return (
    <>
      <section className="card">
        <fieldset className="field choice">
          <legend>{t('applications.new.term')}</legend>
          <div className="choices">
            {intakes.map((i) => (
              <label key={`${i.term}-${i.year}`}>
                <input type="radio" name="intake" checked={same(i, intake)} onChange={() => setIntake(i)} />
                <span>{t('applications.intake', { term: t(`applications.terms.${i.term}`), year: i.year })}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <h2>{t('applications.register.pickedTitle')}</h2>
        {picked.length === 0 ? (
          <p className="muted picked-none">{t('applications.register.pickHint')}</p>
        ) : (
          // Only the fees are a form: the catalog below has forms of its own. The button at the foot sends it.
          <Form id={formId} onSubmit={submit} check={checkFees}>
            <ul className="picked">
              {picked.map(({ program: p, fee }, i) => (
                <li key={p.id}>
                  <div>
                    <b>{p.university}</b>
                    <small className="muted">
                      {[p.name, t(`programs.degrees.${p.degree}`), t(`programs.languages.${p.language}`)].join(' · ')}
                    </small>
                  </div>
                  <span dir="ltr">{formatMoney({ amount: p.advancePayment ?? p.annualFee, currency: p.currency }, lang)}</span>
                  {allowFee && (
                    <span className="field picked-fee">
                      <input
                        name={`programs[${i}].fee`}
                        inputMode="decimal"
                        dir="ltr"
                        aria-label={`${t('applications.new.fee')}: ${p.university}`}
                        value={fee}
                        placeholder={t('applications.register.otherFee')}
                        onChange={(e) => {
                          const typed = e.target.value
                          setPicked((list) => list.map((x) => (x.program.id === p.id ? { ...x, fee: typed } : x)))
                        }}
                      />
                    </span>
                  )}
                  <button
                    type="button"
                    className="link-btn"
                    aria-label={`${t('applications.register.unpick')}: ${p.university} · ${p.name}`}
                    onClick={() => toggle(p)}
                  >
                    {t('applications.register.unpick')}
                  </button>
                </li>
              ))}
            </ul>
          </Form>
        )}
        {extra.length > 0 && (
          <>
            <h3 className="papers-more">{t('applications.register.extraPapers')}</h3>
            <PapersChecklist student={student} kinds={extra} base={base} required />
          </>
        )}
      </section>

      <ProgramsCatalog download={false} startWith={{ degree: [own], status: ['Available'] }} rowActions={rowAction} />

      <footer className="register-foot">
        <button type="button" className="btn" onClick={onBack}>
          {t('applications.register.back')}
        </button>
        {error ? (
          <span className="paper-error" role="alert">
            {error}
          </span>
        ) : (
          <span className="muted foot-note">
            {missing.length > 0
              ? t('applications.papersList.missingCount', { count: missing.length })
              : picked.length === 0
                ? t('applications.new.pickProgram')
                : // The list is long: what is picked stays in sight while scrolling it.
                  picked.map((p) => p.program.university).join(' · ')}
          </span>
        )}
        <button
          type="submit"
          form={formId}
          className="btn primary"
          disabled={picked.length === 0 || missing.length > 0 || apply.isPending}
        >
          {picked.length > 1 ? t('applications.register.applyMany', { count: picked.length }) : t('applications.new.submit')}
        </button>
      </footer>
    </>
  )
}
