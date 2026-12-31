import { useState } from 'react'
import { Link, useParams } from 'react-router'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import {
  useApplication,
  useCancelApplication,
  useMoveApplication,
  useProgramSearch,
  useSetVisa,
  useUpdateApplication,
} from '../../applications/api'
import {
  intakeTerms,
  needsNote,
  requiredFile,
  visaStatuses,
  type ApplicationDetail,
  type ApplicationStage,
  type IntakeTerm,
  type VisaStatus,
} from '../../applications/types'
import { ApplicationFiles, ApplicationHistory, StagePill } from '../../applications/ui'
import Dialog from '../../components/Dialog'
import FileDrop from '../../components/FileDrop'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { fileProblem } from '../../lib/uploads'
import { useRoutes, useSetRoute } from '../../partners/api'
import NotFoundPage from '../NotFoundPage'
import DisputesCard from './DisputesCard'

export default function ApplicationPage() {
  const { id = '' } = useParams()
  const application = useApplication(id)
  if (application.error instanceof ApiError && application.error.status === 404) return <NotFoundPage />
  return <QueryState query={application}>{(data) => <Detail detail={data} />}</QueryState>
}

function applicationProblem(err: unknown, t: TFunction): FormProblem {
  if (err instanceof ApiError) {
    if (err.code === 'deputy_only') return { text: t('applications.errors.deputyOnly') }
    if (err.code === 'admissions_only') return { text: t('applications.errors.admissionsOnly') }
    if (err.code === 'open_application_exists') return { fields: { programId: t('applications.errors.openExists') } }
    if (err.code === 'papers_missing') return { fields: { programId: t('applications.errors.papersMissing') } }
    if (err.code === 'application_changed') return { text: t('applications.errors.changed') }
    if (err.code === 'stage_not_allowed') return { text: t('applications.errors.stageNotAllowed') }
    if (err.code === 'route_fixed') return { fields: { programId: t('applications.errors.routeFixed') } }
    if (err.code === 'receipt_pending') return { text: t('applications.errors.receiptPending') }
  }
  return refused(err, t, {
    programId: t('form.needsChoice'),
    fee: t('form.amount'),
    file: t('documents.badFile'),
    // Not one of the fields: it was closed meanwhile, or something behind the stage refused.
    application: t('applications.errors.changed'),
    stage: t('applications.errors.invalid'),
  })
}

function Detail({ detail: d }: { detail: ApplicationDetail }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const a = d.application
  const [moving, setMoving] = useState<ApplicationStage | null>(null)
  const [visaOpen, setVisaOpen] = useState(false)
  const [editing, setEditing] = useState(false)
  const [cancelling, setCancelling] = useState(false)
  const [routing, setRouting] = useState(false)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/applications">{t('applications.title')}</Link>
        <span aria-hidden="true">›</span>
        <span dir="ltr">{a.code}</span>
      </nav>

      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
            <span dir="ltr">{a.code}</span>
            <StagePill stage={a.stage} />
          </h1>
          <p style={{ display: 'flex', gap: '4px 18px', flexWrap: 'wrap', fontSize: 14 }}>
            <span>
              <Link to={`/students/${a.student.id}`}>{a.student.name}</Link> <small dir="ltr">{a.studentCode}</small>
            </span>
            {a.agent ? (
              <span>
                {t('students.viaAgent')} {d.canOpenAgent ? <Link to={`/agents/${a.agent.id}`}>{a.agent.name}</Link> : a.agent.name}
              </span>
            ) : (
              <span className="pill muted">{t('students.direct')}</span>
            )}
          </p>
        </div>
        <div className="actions">
          {d.canEdit && (
            <button type="button" className="btn" onClick={() => setEditing(true)}>
              {t('common.edit')}
            </button>
          )}
          {d.canCancel && (
            <button type="button" className="btn danger" onClick={() => setCancelling(true)}>
              {t('applications.cancel.action')}
            </button>
          )}
        </div>
      </div>

      {a.stageNote && (a.stage === 'MissingPapers' || a.stage === 'Rejected' || a.stage === 'Cancelled') && (
        <p className="notice" role="status">
          {a.stageNote}
        </p>
      )}

      {a.stage === 'FinalAcceptance' && d.files.some((f) => f.kind === 'StudentCertificate' && f.byAgent) && (
        <p className="notice" role="status">
          {t('applications.certificateWaiting')}
        </p>
      )}

      <section className="card">
        <dl className="app-facts">
          <div>
            <dt>{t('applications.cols.program')}</dt>
            <dd>
              <b>{a.university.name}</b> · {a.program.name}
              <small className="muted">
                {' '}
                {[t(`programs.degrees.${a.degree}`), t(`programs.languages.${a.language}`), a.faculty].filter(Boolean).join(' · ')}
              </small>
            </dd>
          </div>
          <div>
            <dt>{t('applications.cols.intake')}</dt>
            <dd>{t('applications.intake', { term: t(`applications.terms.${a.intakeTerm}`), year: a.intakeYear })}</dd>
          </div>
          <div>
            <dt>{t('applications.fee')}</dt>
            <dd dir="ltr">{formatMoney(a.fee, lang)}</dd>
          </div>
          {a.offerExpiresOn && (
            <div>
              <dt>{t('applications.offerExpires')}</dt>
              <dd>{formatDate(a.offerExpiresOn, lang, { withYear: true })}</dd>
            </div>
          )}
          <div>
            <dt>{t('applications.visa.title')}</dt>
            <dd>
              {t(`applications.visa.${a.visaStatus}`)}
              {d.visaNote && <small className="muted"> · {d.visaNote}</small>}{' '}
              {d.canProcess ? (
                <button type="button" className="link-btn" onClick={() => setVisaOpen(true)}>
                  {t('common.edit')}
                </button>
              ) : null}
            </dd>
          </div>
          {(d.route || d.canChooseRoute) && (
            <div>
              <dt>{t('applications.route.title')}</dt>
              <dd>
                {d.route ? (
                  <>
                    {d.route.partnerName}
                    <small className="muted">
                      {' '}
                      · {t(`partners.kinds.${d.route.kind}`)} · {t('partners.version', { version: d.route.version })}
                    </small>
                    {d.route.expectedCommission && (
                      <small className="muted">
                        {' '}
                        · <bdi>{formatMoney(d.route.expectedCommission, lang)}</bdi>
                      </small>
                    )}
                    {d.route.note && <small className="muted"> · {d.route.note}</small>}
                    {d.commission && (
                      <div>
                        <Link to={`/commissions/${d.commission.id}`}>{t('partnerCommissions.onApplication')}</Link>
                        <small className="muted">
                          {' '}
                          · {t(`partnerCommissions.status.${d.commission.status}`)} · <bdi>{formatMoney(d.commission.entitlement, lang)}</bdi>
                        </small>
                      </div>
                    )}
                  </>
                ) : (
                  <span className="muted">{t('applications.route.none')}</span>
                )}{' '}
                {d.canChooseRoute && (
                  <button type="button" className="link-btn" onClick={() => setRouting(true)}>
                    {d.route ? t('common.edit') : t('applications.route.choose')}
                  </button>
                )}
              </dd>
            </div>
          )}
          {d.enrollmentId && (
            <div>
              <dt>{t('applications.registration')}</dt>
              <dd>
                <Link to={`/students/${a.student.id}`}>{t('applications.registered')}</Link>
              </dd>
            </div>
          )}
        </dl>
      </section>

      {d.nextStages.length > 0 && (
        <section className="card" aria-labelledby="next-step">
          <h2 id="next-step">{t('applications.nextStep')}</h2>
          <div className="actions" style={{ justifyContent: 'flex-start', flexWrap: 'wrap' }}>
            {d.nextStages.map((s) => (
              <button
                key={s}
                type="button"
                className={`btn ${s === 'Rejected' ? 'danger' : s === 'MissingPapers' ? '' : 'primary'}`}
                onClick={() => setMoving(s)}
              >
                {t(`applications.moveTo.${s}`)}
              </button>
            ))}
          </div>
        </section>
      )}

      <DisputesCard applicationId={a.id} />

      <div className="grid-2">
        <section className="card" aria-labelledby="app-files">
          <h2 id="app-files">{t('applications.files')}</h2>
          <ApplicationFiles files={d.files} />
        </section>
        <section className="card" aria-labelledby="app-history">
          <h2 id="app-history">{t('applications.history')}</h2>
          <ApplicationHistory history={d.history} everest={t('applications.system')} />
        </section>
      </div>

      <MoveDialog detail={d} stage={moving} onClose={() => setMoving(null)} />
      <VisaDialog detail={d} open={visaOpen} onClose={() => setVisaOpen(false)} />
      <EditDialog detail={d} open={editing} onClose={() => setEditing(false)} />
      <CancelDialog detail={d} open={cancelling} onClose={() => setCancelling(false)} />
      {d.canChooseRoute && <RouteDialog detail={d} open={routing} onClose={() => setRouting(false)} />}
    </>
  )
}

function MoveDialog({ detail, stage, onClose }: { detail: ApplicationDetail; stage: ApplicationStage | null; onClose: () => void }) {
  const { t } = useTranslation()
  const move = useMoveApplication(detail.application.id)
  const [note, setNote] = useState('')
  const [offerExpiresOn, setOfferExpiresOn] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState<ApplicationStage | null>(stage)

  if (stage !== shown) {
    setShown(stage)
    setNote('')
    setOfferExpiresOn('')
    setFile(null)
    setProblem(null)
  }

  const fileKind = stage ? requiredFile[stage] : undefined
  const hasFile = fileKind ? detail.files.some((f) => f.kind === fileKind) : false

  function submit() {
    if (!stage) return
    move.mutate({ stage, note, offerExpiresOn, file }, { onSuccess: onClose, onError: (err) => setProblem(applicationProblem(err, t)) })
  }

  return (
    <Dialog
      open={stage !== null}
      title={stage ? t(`applications.moveTo.${stage}`) : ''}
      subtitle={stage === 'FinalAcceptance' ? t('applications.move.finalHint') : undefined}
      submitLabel={t('common.save')}
      submitting={move.isPending}
      check={() => ({ file: fileKind && (file || !hasFile) && fileProblem(file, t) })}
      problem={problem}
      danger={stage === 'Rejected'}
      onSubmit={submit}
      onClose={onClose}
    >
      {fileKind && (
        <div className="field">
          <span>
            {t(`applications.fileKinds.${fileKind}`)}
            {hasFile && <small className="muted"> · {t('applications.move.fileOnFile')}</small>}
          </span>
          <FileDrop file={file} onChange={setFile} />
        </div>
      )}
      {stage === 'PreliminaryAcceptance' && (
        <label className="field">
          <span>{t('applications.offerExpires')}</span>
          <input name="offerExpiresOn" type="date" value={offerExpiresOn} onChange={(e) => setOfferExpiresOn(e.target.value)} />
        </label>
      )}
      <label className="field">
        <span>{stage && needsNote.includes(stage) ? t(`applications.move.noteFor.${stage}`) : t('applications.move.note')}</span>
        <textarea
          name="note"
          required={stage !== null && needsNote.includes(stage)}
          rows={3}
          maxLength={2000}
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </label>
    </Dialog>
  )
}

function VisaDialog({ detail, open, onClose }: { detail: ApplicationDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const save = useSetVisa(detail.application.id)
  const [status, setStatus] = useState<VisaStatus>(detail.application.visaStatus)
  const [note, setNote] = useState(detail.visaNote ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setStatus(detail.application.visaStatus)
      setNote(detail.visaNote ?? '')
      setProblem(null)
    }
  }
  return (
    <Dialog
      open={open}
      title={t('applications.visa.title')}
      subtitle={t('applications.visa.hint')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={() =>
        save.mutate({ status, note: note.trim() || null }, { onSuccess: onClose, onError: (err) => setProblem(applicationProblem(err, t)) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('applications.visa.status')}</span>
        <select name="status" value={status} onChange={(e) => setStatus(e.target.value as VisaStatus)}>
          {visaStatuses.map((v) => (
            <option key={v} value={v}>
              {t(`applications.visa.${v}`)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('applications.move.note')}</span>
        <input name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

/** Before registration admissions correct it (the admissions manager is told); after, only the deputy or CEO. */
function EditDialog({ detail, open, onClose }: { detail: ApplicationDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const a = detail.application
  const update = useUpdateApplication(a.id)
  const [programId, setProgramId] = useState(a.program.id)
  const [term, setTerm] = useState<IntakeTerm>(a.intakeTerm)
  const [year, setYear] = useState(String(a.intakeYear))
  const [fee, setFee] = useState(String(a.fee.amount))
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setProgramId(a.program.id)
      setTerm(a.intakeTerm)
      setYear(String(a.intakeYear))
      setFee(String(a.fee.amount))
      setProblem(null)
    }
  }

  function submit() {
    const amount = parseAmount(fee)
    if (amount === null) return
    update.mutate({ programId, intakeYear: Number(year), intakeTerm: term, fee: amount }, { onSuccess: onClose, onError: (err) => setProblem(applicationProblem(err, t)) })
  }

  return (
    <Dialog
      open={open}
      title={t('applications.edit.title')}
      subtitle={[
        detail.enrollmentId ? t('applications.edit.afterRegistration') : t('applications.edit.beforeRegistration'),
        detail.route && t('applications.edit.routeHint'),
      ]
        .filter(Boolean)
        .join(' ')}
      submitLabel={t('common.save')}
      submitting={update.isPending}
      check={() => ({ fee: parseAmount(fee) === null && t('form.amount') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <ProgramField value={programId} current={`${a.university.name} · ${a.program.name}`} onChange={setProgramId} />
      <div className="field-row">
        <label className="field">
          <span>{t('applications.new.term')}</span>
          <select name="intakeTerm" value={term} onChange={(e) => setTerm(e.target.value as IntakeTerm)}>
            {intakeTerms.map((x) => (
              <option key={x} value={x}>
                {t(`applications.terms.${x}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('applications.new.year')}</span>
          <input name="intakeYear" type="number" required min={2000} max={2100} value={year} onChange={(e) => setYear(e.target.value)} />
        </label>
      </div>
      <label className="field">
        <span>
          {t('applications.fee')} ({a.fee.currency})
        </span>
        <input name="fee" required inputMode="decimal" dir="ltr" value={fee} onChange={(e) => setFee(e.target.value)} />
      </label>
    </Dialog>
  )
}

/** Keep the program, or search for another (another university too). */
function ProgramField({ value, current, onChange }: { value: string; current: string; onChange: (id: string) => void }) {
  const { t } = useTranslation()
  const [search, setSearch] = useState('')
  const programs = useProgramSearchLazy(search)
  return (
    <div className="field">
      <span>{t('applications.cols.program')}</span>
      <input
        name="programSearch"
        type="search"
        placeholder={t('applications.new.searchHint')}
        value={search}
        onChange={(e) => setSearch(e.target.value)}
      />
      <select name="programId" value={value} onChange={(e) => onChange(e.target.value)} aria-label={t('applications.cols.program')}>
        <option value={value}>{current}</option>
        {(programs.data?.items ?? [])
          .filter((p) => p.id !== value)
          .slice(0, 20)
          .map((p) => (
            <option key={p.id} value={p.id}>
              {p.university} · {p.name}
            </option>
          ))}
      </select>
    </div>
  )
}

function useProgramSearchLazy(search: string) {
  return useProgramSearch(search, search.trim().length > 1)
}

function CancelDialog({ detail, open, onClose }: { detail: ApplicationDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const cancel = useCancelApplication(detail.application.id)
  const [reason, setReason] = useState('')
  const [notes, setNotes] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setReason('')
      setNotes('')
      setProblem(null)
    }
  }
  return (
    <Dialog
      open={open}
      title={t('applications.cancel.title', { code: detail.application.code })}
      subtitle={t('applications.cancel.hint')}
      submitLabel={t('applications.cancel.action')}
      danger
      submitting={cancel.isPending}
      problem={problem}
      onSubmit={() =>
        cancel.mutate({ reason: reason.trim(), notes: notes.trim() }, { onSuccess: onClose, onError: (err) => setProblem(applicationProblem(err, t)) })
      }
      onClose={onClose}
    >
      <label className="field">
        <span>{t('applications.cancel.reason')}</span>
        <input name="reason" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('applications.cancel.notes')}</span>
        <textarea name="notes" required rows={3} maxLength={1500} value={notes} onChange={(e) => setNotes(e.target.value)} />
      </label>
    </Dialog>
  )
}

/** R04-01: the CEO picks the agreement version the application goes through; after payment, with the reason. */
function RouteDialog({ detail, open, onClose }: { detail: ApplicationDetail; open: boolean; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const a = detail.application
  const options = useRoutes(a.id, open)
  const setRoute = useSetRoute(a.id)
  const [agreementId, setAgreementId] = useState(detail.route?.agreementId ?? '')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  // After payment another route is an exception, also when the old one was withdrawn with the application's university.
  const exception = !!detail.routeNeedsReason && agreementId !== (detail.route?.agreementId ?? '')
  // Another partner has such students alone: going around them is an exception too (R04-02).
  const chosen = options.data?.find((o) => o.agreementId === agreementId)
  const around = chosen && !chosen.exclusive && agreementId !== detail.route?.agreementId ? options.data?.find((o) => o.exclusive) : undefined
  const needsReason = exception || !!around

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setAgreementId(detail.route?.agreementId ?? '')
      setNote('')
      setProblem(null)
    }
  }

  function submit() {
    setRoute.mutate(
      { agreementId, note: note.trim() || null },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            err instanceof ApiError && err.code === 'stale'
              ? { text: t('applications.errors.changed') }
              : refused(err, t, {
                  note: t(around ? 'applications.route.exclusiveReason' : 'applications.route.reasonRequired'),
                  agreementId: t('applications.route.notCovered'),
                  commission: t('applications.route.commissionFixed'),
                }),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('applications.route.title')}
      subtitle={t('applications.route.hint')}
      submitLabel={t('common.save')}
      submitting={setRoute.isPending}
      check={() => ({ agreementId: !agreementId && t('applications.route.pick') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {options.isPending && <p className="muted">{t('common.loading')}</p>}
      {options.data && options.data.length === 0 && <p className="notice">{t('applications.route.noOptions')}</p>}
      {options.data && options.data.length > 0 && (
        <fieldset className="field">
          <legend>{t('applications.route.options')}</legend>
          <div className="checks" style={{ flexDirection: 'column', alignItems: 'flex-start' }}>
            {options.data.map((o) => (
              <label key={o.agreementId}>
                <input
                  type="radio"
                  name="agreementId"
                  required
                  checked={agreementId === o.agreementId}
                  onChange={() => setAgreementId(o.agreementId)}
                />{' '}
                {o.partnerName} <small className="muted">· {t(`partners.kinds.${o.kind}`)} · {t('partners.version', { version: o.version })}</small>
                {o.expectedCommission && (
                  <small>
                    {' '}
                    · <bdi>{formatMoney(o.expectedCommission, i18n.language)}</bdi>
                  </small>
                )}
                {!o.fits && <small className="muted"> · {t('applications.route.noRule')}</small>}
                {o.exclusive && <span className="pill info">{t('partners.exclusive.title')}</span>}
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {exception && <p className="notice">{t('applications.route.paidHint')}</p>}
      {around && <p className="notice">{t('applications.route.exclusiveHint', { partner: around.partnerName })}</p>}
      <label className="field">
        <span>{needsReason ? t('applications.route.reason') : t('applications.route.note')}</span>
        <textarea name="note" required={needsReason} rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
