import { useEffect } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { missingPapers, optionalPapers, requiredPapers } from './papers'
import PapersChecklist from './PapersChecklist'
import ProgramsStep from './ProgramsStep'
import { StudentDetailsStep } from './StudentDetails'
import type { RegisteredStudent } from './types'

const steps = ['details', 'papers', 'programs'] as const
type Step = (typeof steps)[number]

/**
 * Registering a student in three steps: their details, the papers their degree needs, then one program or more.
 * The file is saved from the first step on, so it can be left and picked up later. Staff and agents share it.
 */
export default function RegisterStudent({ student, portal = false }: { student?: RegisteredStudent; portal?: boolean }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const root = portal ? '/portal/students' : '/students'
  const degree = student?.applicant.degree ?? null
  const missing = degree && student ? missingPapers([degree], student.papersOnFile) : []

  // How far the file allows going: no programs before the papers, no papers before the degree is known.
  const last: Step = !degree ? 'details' : missing.length > 0 ? 'papers' : 'programs'
  const asked = steps.find((s) => s === params.get('step')) ?? last
  const step = steps.indexOf(asked) > steps.indexOf(last) ? last : asked

  // The step stays put once shown: uploading the last paper must not jump ahead by itself.
  const settled = params.get('step') === step
  useEffect(() => {
    if (student && !settled) setParams({ step }, { replace: true })
  }, [student, settled, step, setParams])

  useEffect(() => {
    document.documentElement.scrollTop = 0
  }, [step])

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to={root}>{t(portal ? 'portal.nav.students' : 'students.title')}</Link>
        <span aria-hidden="true">›</span>
        {student ? <Link to={`${root}/${student.id}`}>{student.fullName}</Link> : <span>{t('applications.register.title')}</span>}
      </nav>
      <div className="page-head">
        <div>
          <h1>{student ? student.fullName : t('applications.register.title')}</h1>
          <p>{t(`applications.register.hints.${step}`)}</p>
        </div>
      </div>

      <ol className="stepper" aria-label={t('applications.register.title')}>
        {steps.map((s, i) => {
          const passed = i < steps.indexOf(last) && s !== step
          return (
            <li key={s} className={s === step ? 'now' : passed ? 'done' : ''}>
              <button
                type="button"
                disabled={i > steps.indexOf(last)}
                aria-current={s === step ? 'step' : undefined}
                onClick={() => setParams({ step: s })}
              >
                <span aria-hidden="true">{passed ? '✓' : i + 1}</span>
                {t(`applications.register.steps.${s}`)}
              </button>
            </li>
          )
        })}
      </ol>

      {step === 'details' && (
        <StudentDetailsStep
          portal={portal}
          student={student}
          onSaved={(id) => void navigate(`${root}/${id}/register?step=papers`, { replace: !student })}
        />
      )}

      {step === 'papers' && student && degree && (
        <>
          <section className="card" aria-labelledby="required-papers">
            <div className="pane-head">
              <h2 id="required-papers">{t('applications.register.required', { degree: t(`programs.degrees.${degree}`) })}</h2>
              <span className={`pill ${missing.length > 0 ? 'warn' : 'ok'}`}>
                {missing.length > 0
                  ? t('applications.papersList.missingCount', { count: missing.length })
                  : t('applications.papersList.complete')}
              </span>
            </div>
            <PapersChecklist student={student} kinds={requiredPapers[degree]} base={`${root}/${student.id}`} required />
            <h3 className="papers-more">{t('applications.papersList.optional')}</h3>
            <PapersChecklist student={student} kinds={optionalPapers} base={`${root}/${student.id}`} />
          </section>
          <footer className="register-foot">
            <button type="button" className="btn" onClick={() => setParams({ step: 'details' })}>
              {t('applications.register.back')}
            </button>
            <span className="muted">{missing.length > 0 && t('applications.register.papersFirst')}</span>
            <button type="button" className="btn primary" disabled={missing.length > 0} onClick={() => setParams({ step: 'programs' })}>
              {t('applications.register.toPrograms')}
            </button>
          </footer>
        </>
      )}

      {step === 'programs' && student && (
        <ProgramsStep
          student={student}
          base={`${root}/${student.id}`}
          allowFee={!portal}
          onBack={() => setParams({ step: 'papers' })}
          onApplied={(applied) => void navigate(`${root}/${student.id}`, { state: { applied } })}
        />
      )}
    </>
  )
}
