import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { usePortalApplication, usePortalApplicationStep } from '../../applications/api'
import type { ApplicationDetail } from '../../applications/types'
import { ApplicationFiles, ApplicationHistory, StagePill } from '../../applications/ui'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { isAcceptedFile, MAX_FILE_BYTES } from '../../lib/files'
import { formatDate, formatMoney } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'

export default function PortalApplicationPage() {
  const { id = '' } = useParams()
  const application = usePortalApplication(id)
  if (application.error instanceof ApiError && application.error.status === 404) return <NotFoundPage />
  return <QueryState query={application}>{(data) => <Detail detail={data} />}</QueryState>
}

type Step = 'receipt' | 'certificate' | 'resubmit'

function Detail({ detail: d }: { detail: ApplicationDetail }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const a = d.application
  const [step, setStep] = useState<Step | null>(null)

  // What the agent does next, depending on where the application stands.
  const steps: Step[] = []
  if (a.stage === 'MissingPapers') steps.push('resubmit')
  if (['Submitted', 'MissingPapers', 'PreliminaryAcceptance'].includes(a.stage)) steps.push('receipt')
  if (a.stage === 'FinalAcceptance') steps.push('certificate')

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/portal/students">{t('portal.nav.students')}</Link>
        <span aria-hidden="true">›</span>
        <Link to={`/portal/students/${a.student.id}`}>{a.student.name}</Link>
        <span aria-hidden="true">›</span>
        <span dir="ltr">{a.code}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
            <span dir="ltr">{a.code}</span>
            <StagePill stage={a.stage} />
          </h1>
          <p>
            <b>{a.university.name}</b> · {a.program.name} · {t(`programs.degrees.${a.degree}`)} ·{' '}
            {t('applications.intake', { term: t(`applications.terms.${a.intakeTerm}`), year: a.intakeYear })} ·{' '}
            <span dir="ltr">{formatMoney(a.fee, lang)}</span>
          </p>
        </div>
        <div className="actions">
          {steps.map((s) => (
            <button key={s} type="button" className={`btn ${s === 'receipt' && steps.length > 1 ? '' : 'primary'}`} onClick={() => setStep(s)}>
              {t(`portal.applications.steps.${s}`)}
            </button>
          ))}
        </div>
      </div>

      {a.stageNote && ['MissingPapers', 'Rejected', 'Cancelled'].includes(a.stage) && (
        <p className="notice" role="status">
          {t(`portal.applications.noteFor.${a.stage}`)} {a.stageNote}
        </p>
      )}
      {a.stage === 'PreliminaryAcceptance' && a.offerExpiresOn && (
        <p className="notice" role="status">
          {t('portal.applications.offerUntil', { date: formatDate(a.offerExpiresOn, lang, { withYear: true }) })}
        </p>
      )}

      <div className="grid-2">
        <section className="card" aria-labelledby="papers">
          <h2 id="papers">{t('applications.files')}</h2>
          <ApplicationFiles files={d.files} />
        </section>
        <section className="card" aria-labelledby="history">
          <h2 id="history">{t('applications.history')}</h2>
          <ApplicationHistory history={d.history} everest={t('applications.everest')} />
        </section>
      </div>

      <StepDialog id={a.id} step={step} onClose={() => setStep(null)} />
    </>
  )
}

function StepDialog({ id, step, onClose }: { id: string; step: Step | null; onClose: () => void }) {
  const { t } = useTranslation()
  const run = usePortalApplicationStep(id)
  const [file, setFile] = useState<File | null>(null)
  const [note, setNote] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState<Step | null>(step)
  if (step !== shown) {
    setShown(step)
    setFile(null)
    setNote('')
    setError(null)
  }

  function submit() {
    if (!step) return
    const done = {
      onSuccess: onClose,
      onError: (err: unknown) =>
        setError(
          err instanceof ApiError && (err.code === 'stage_not_allowed' || err.code === 'application_changed')
            ? t('applications.errors.changed')
            : err instanceof ApiError && err.status === 400
              ? t('upload.errors.invalid')
              : t('upload.errors.network'),
        ),
    }
    if (step === 'resubmit') return run.mutate({ step, note }, done)
    if (!file) return setError(t('upload.errors.noFile'))
    if (file.size > MAX_FILE_BYTES) return setError(t('upload.errors.tooBig'))
    if (!isAcceptedFile(file)) return setError(t('upload.errors.type'))
    run.mutate({ step, file }, done)
  }

  return (
    <Dialog
      open={step !== null}
      title={step ? t(`portal.applications.steps.${step}`) : ''}
      subtitle={step ? t(`portal.applications.hints.${step}`) : undefined}
      submitLabel={step === 'resubmit' ? t('portal.applications.send') : t('documents.upload')}
      submitting={run.isPending}
      onSubmit={submit}
      onClose={onClose}
    >
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {step === 'resubmit' ? (
        <label className="field">
          <span>{t('applications.move.note')}</span>
          <textarea rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
      ) : (
        <FileDrop file={file} onChange={setFile} />
      )}
    </Dialog>
  )
}
