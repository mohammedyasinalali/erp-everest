import { useState } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can, mayWorkOnStudentFile } from '../../auth/types'
import { fileUrl } from '../../agents/api'
import AppliedNotice from '../../applications/AppliedNotice'
import { StudentPapersCard } from '../../applications/PapersChecklist'
import { StudentApplicationsCard, StudentHead, StudentInfoCard } from '../../applications/StudentFile'
import ReceiptStatusPill from '../../agents/ReceiptStatusPill'
import { commissionStatusPill } from '../../agents/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, formatMoneyList } from '../../lib/format'
import { refused } from '../../lib/refusal'
import {
  useCancelEnrollment,
  useDeleteEnrollment,
  useDeleteInstallment,
  useDeleteStudent,
  useReviewStudentReceipt,
  useSetCommission,
  useStudent,
} from '../../students/api'
import { toRegistered } from '../../students/registered'
import type { EnrollmentView, StudentInstallment, StudentProfile } from '../../students/types'
import NotFoundPage from '../NotFoundPage'
import EnrollmentFormDialog from './EnrollmentFormDialog'
import { CommissionDialog, InstallmentDialog, RecordPaymentDialog } from './InstallmentDialogs'
import StudentDocumentsCard from './StudentDocumentsCard'
import StudentFundingCard from './StudentFundingCard'
import StudentResponsibleCard from './StudentResponsibleCard'
import StudentServicesCard from './StudentServicesCard'
import { mayGiveTasks } from '../../tasks/types'
import TaskFormDialog from '../tasks/TaskFormDialog'

export default function StudentProfilePage() {
  const { id = '' } = useParams()
  const student = useStudent(id)
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(data) => <Profile student={data} />}</QueryState>
}

type Confirm =
  | { kind: 'student' }
  | { kind: 'enrollment'; enrollment: EnrollmentView }
  | { kind: 'installment'; installment: StudentInstallment; enrollment: EnrollmentView }
  | { kind: 'share'; enrollment: EnrollmentView }

function Profile({ student: s }: { student: StudentProfile }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const navigate = useNavigate()
  const { state } = useAuth()
  // What the server allows (R01-04): admissions remove an empty record; admissions, agent affairs and finance run
  // the installment plan and review the receipts agents send; only the deputy and the CEO change or remove a registration.
  // Admissions: removes a file, and downloads all its papers at once to submit them.
  const mayDeleteStudent = can(state.user, 'admissions.process')
  const mayManageEnrollments = can(state.user, 'enrollments.manage')
  const mayEditRegistered = can(state.user, 'applications.edit_registered')
  const [addingTask, setAddingTask] = useState(false)
  const [enrolling, setEnrolling] = useState(false)
  const location = useLocation()
  const registered = toRegistered(s)
  const [editingEnrollment, setEditingEnrollment] = useState<EnrollmentView | null>(null)
  const [installmentFor, setInstallmentFor] = useState<{ enrollment: EnrollmentView; installment: StudentInstallment | null } | null>(null)
  const [paying, setPaying] = useState<{ enrollment: EnrollmentView; installment: StudentInstallment } | null>(null)
  const [commissionFor, setCommissionFor] = useState<EnrollmentView | null>(null)
  const [rejecting, setRejecting] = useState<StudentInstallment | null>(null)
  const [reason, setReason] = useState('')
  const [confirm, setConfirm] = useState<Confirm | null>(null)
  const [cancelling, setCancelling] = useState<EnrollmentView | null>(null)
  const [cancelReason, setCancelReason] = useState('')
  const [cancelProblem, setCancelProblem] = useState<FormProblem | null>(null)
  const [error, setError] = useState<string | null>(null)
  const deleteStudent = useDeleteStudent()
  const deleteEnrollment = useDeleteEnrollment()
  const cancelEnrollment = useCancelEnrollment()
  const deleteInstallment = useDeleteInstallment()
  const clearShare = useSetCommission()
  const review = useReviewStudentReceipt()

  function onReviewError(err: unknown) {
    setError(err instanceof ApiError && err.code === 'already_reviewed' ? t('receipts.alreadyReviewed') : t('common.saveError'))
  }

  function runConfirm() {
    if (!confirm) return
    const done = { onSuccess: () => setConfirm(null), onError: () => (setConfirm(null), setError(t('common.saveError'))) }
    if (confirm.kind === 'student')
      deleteStudent.mutate(s.id, { ...done, onSuccess: () => void navigate('/students', { replace: true }) })
    else if (confirm.kind === 'enrollment') deleteEnrollment.mutate(confirm.enrollment.id, done)
    else if (confirm.kind === 'share') clearShare.mutate({ enrollmentId: confirm.enrollment.id, amount: null }, done)
    else deleteInstallment.mutate(confirm.installment.id, done)
  }

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/students">{t('students.title')}</Link>
        <span aria-hidden="true">›</span>
        <span>{s.fullName}</span>
      </nav>

      <StudentHead
        student={registered}
        base={`/students/${s.id}`}
        tags={
          <>
            {s.legacyCode && (
              <span className="muted" dir="ltr" title={t('students.legacyCode')}>
                {s.legacyCode}
              </span>
            )}
            {!s.agent && <span className="pill muted">{t('students.direct')}</span>}
          </>
        }
        about={
          s.agent && (
            <>
              {t('students.viaAgent')} {s.canOpenAgent ? <Link to={`/agents/${s.agent.id}`}>{s.agent.name}</Link> : s.agent.name}
            </>
          )
        }
        actions={
          <>
            {mayGiveTasks(state.user) && (
              <button type="button" className="btn" onClick={() => setAddingTask(true)}>
                + {t('tasks.short')}
              </button>
            )}
            {mayDeleteStudent && s.enrollments.length === 0 && s.applications.length === 0 && s.files.length === 0 && (
              <button type="button" className="btn danger" onClick={() => setConfirm({ kind: 'student' })}>
                {t('common.delete')}
              </button>
            )}
            {mayManageEnrollments && (
              <button type="button" className="btn" onClick={() => setEnrolling(true)}>
                + {t('students.enroll')}
              </button>
            )}
            {/* Registering starts at the details until the degree is known: not for someone who can't change them. */}
            {mayWorkOnStudentFile(state.user) && (s.canEdit || s.applicant.degree) && (
              <Link to={`/students/${s.id}/register`} className="btn primary">
                {s.applications.length + s.enrollments.length === 0 ? t('applications.register.continue') : `+ ${t('applications.new.title')}`}
              </Link>
            )}
          </>
        }
      />
      <AppliedNotice state={location.state} />

      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <StudentInfoCard student={registered} />

      <StudentResponsibleCard student={s} />

      <StudentApplicationsCard student={registered} linkTo={(a) => `/applications/${a.id}`} />

      <StudentPapersCard
        student={registered}
        base={`/students/${s.id}`}
        zip={mayDeleteStudent ? `/api/students/${s.id}/papers.zip` : undefined}
      />

      <StudentServicesCard studentId={s.id} enrollments={s.enrollments} />

      <StudentFundingCard studentId={s.id} enrollments={s.enrollments} />

      <StudentDocumentsCard studentId={s.id} />

      {s.enrollments.length === 0 && (
        <section className="card">
          <p className="empty">{t('students.noEnrollments')}</p>
        </section>
      )}

      {s.enrollments.map((e) => (
        <section className="card" key={e.id} aria-label={e.university.name}>
          <div className="enrollment-head">
            <div>
              <h2>{e.university.name}</h2>
              <p>
                {[e.program, t('students.enrolledOn', { date: formatDate(e.enrolledOn, lang, { withYear: true }) })]
                  .filter(Boolean)
                  .join(' · ')}
              </p>
            </div>
            <div className="actions">
              {e.cancelled && <span className="pill muted">{t('students.enrollment.cancelled')}</span>}
              {mayEditRegistered && !e.cancelled && (
                <button type="button" className="btn sm" onClick={() => setEditingEnrollment(e)}>
                  {t('common.edit')}
                </button>
              )}
              {mayEditRegistered && e.canDelete && (
                <button type="button" className="btn sm danger" onClick={() => setConfirm({ kind: 'enrollment', enrollment: e })}>
                  {t('common.delete')}
                </button>
              )}
              {/* Entered by hand: its documented cancellation is here. One from an application is cancelled there. */}
              {mayEditRegistered && !e.fromApplication && !e.cancelled && (
                <button
                  type="button"
                  className="btn sm danger"
                  onClick={() => {
                    setCancelReason('')
                    setCancelProblem(null)
                    setCancelling(e)
                  }}
                >
                  {t('students.enrollment.cancel')}
                </button>
              )}
              {mayManageEnrollments && !e.cancelled && (
                <button type="button" className="btn sm" onClick={() => setInstallmentFor({ enrollment: e, installment: null })}>
                  + {t('students.installment.add')}
                </button>
              )}
            </div>
          </div>

          {e.cancelled && (
            <p className="notice" role="note">
              {e.cancelled.by
                ? t('students.enrollment.cancelledBy', { date: formatDate(e.cancelled.at, lang, { withYear: true }), name: e.cancelled.by })
                : t('students.enrollment.cancelledOn', { date: formatDate(e.cancelled.at, lang, { withYear: true }) })}{' '}
              <span dir="auto">{t('commissions.reason', { reason: e.cancelled.reason })}</span>
            </p>
          )}

          <div className="enrollment-facts">
            <span>
              {t('students.paidOf')}{' '}
              <b dir="ltr">
                {formatMoneyList(e.paid, lang, e.total[0]?.currency)} / {formatMoneyList(e.total, lang)}
              </b>
            </span>
            {(e.shareAgent || e.commission) && (
              <span>
                {t('students.commission.short')}{' '}
                {e.commission ? (
                  <>
                    <b dir="ltr">{formatMoney(e.commission.amount, lang)}</b>{' '}
                    {e.cancelled && e.commission.status !== 'Paid' ? (
                      <span className="pill muted">{t('commissions.registrationCancelled')}</span>
                    ) : (
                      <span className={`pill ${commissionStatusPill[e.commission.status]}`}>
                        {e.commission.status === 'Paid'
                          ? t('students.commission.paidOn', { date: formatDate(e.commission.paidOn!, lang) })
                          : t(`commissions.${e.commission.status}`)}
                      </span>
                    )}
                    {e.commission.agent.id !== s.agent?.id && <small className="muted"> · {e.commission.agent.name}</small>}
                    {e.commission.agreed &&
                      (e.commission.agreed.amount !== e.commission.amount.amount || e.commission.agreed.currency !== e.commission.amount.currency) && (
                        <small className="muted">
                          {' '}
                          · {t('commissions.agreed', { money: formatMoney(e.commission.agreed, lang) })}
                          {e.commission.differenceReason && <span dir="auto"> · {t('commissions.reason', { reason: e.commission.differenceReason })}</span>}
                        </small>
                      )}
                    {e.creditedTo && <small className="muted"> · {t('agents.owner.creditedTo', { name: e.creditedTo })}</small>}
                  </>
                ) : (
                  <>
                    <span className="muted">{t('students.commission.none')}</span>
                    {/* A settled source dispute can give the registration to another agent than the student's (R03-03). */}
                    {e.shareAgent && e.shareAgent.id !== s.agent?.id && <small className="muted"> · {e.shareAgent.name}</small>}
                  </>
                )}{' '}
                {e.canSetCommission && e.commission?.status !== 'Paid' && e.commission?.status !== 'PayoutRequested' && (
                  <button type="button" className="link-btn" onClick={() => setCommissionFor(e)}>
                    {e.commission ? t('common.edit') : t('students.commission.set')}
                  </button>
                )}
                {e.canClearCommission && (
                  <button type="button" className="link-btn danger-text" onClick={() => setConfirm({ kind: 'share', enrollment: e })}>
                    {t('students.commission.remove')}
                  </button>
                )}
              </span>
            )}
          </div>

          {e.installments.length === 0 ? (
            <p className="empty">{t('students.installment.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="data">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>{t('receipts.cols.amount')}</th>
                    <th>{t('receipts.cols.dueOn')}</th>
                    <th>{t('receipts.cols.receipt')}</th>
                    <th>
                      <span className="sr-only">{t('common.actions')}</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {e.installments.map((i) => (
                    <tr key={i.id}>
                      <td>{i.number}</td>
                      <td>{formatMoney(i.amount, lang)}</td>
                      <td>{formatDate(i.dueOn, lang, { withYear: true })}</td>
                      <td>
                        {e.cancelled && i.status !== 'Confirmed' && i.status !== 'PendingReview' ? (
                          <span className="pill muted">{t('students.enrollment.cancelled')}</span>
                        ) : (
                          <ReceiptStatusPill row={i} />
                        )}
                      </td>
                      <td className="act">
                        {i.latestReceipt?.file && i.status !== 'Rejected' && (
                          <a className="btn sm" href={fileUrl(i.latestReceipt.file.id)} target="_blank" rel="noreferrer">
                            {t('receipts.view')}
                          </a>
                        )}
                        {mayManageEnrollments && i.status === 'PendingReview' && i.latestReceipt && (
                          <>
                            <button
                              type="button"
                              className="btn sm"
                              onClick={() => {
                                setError(null)
                                setReason('')
                                setRejecting(i)
                              }}
                            >
                              {t('receipts.reject')}
                            </button>
                            <button
                              type="button"
                              className="btn sm primary"
                              disabled={review.isPending}
                              onClick={() => {
                                setError(null)
                                review.mutate({ receiptId: i.latestReceipt!.id, action: 'confirm' }, { onError: onReviewError })
                              }}
                            >
                              {t('receipts.confirm')}
                            </button>
                          </>
                        )}
                        {mayManageEnrollments && i.canEdit && (
                          <button type="button" className="btn sm primary" onClick={() => setPaying({ enrollment: e, installment: i })}>
                            {t('students.payment.record')}
                          </button>
                        )}
                        {mayManageEnrollments && i.canEdit && (
                          <button
                            type="button"
                            className="btn sm"
                            aria-label={t('students.installment.editNamed', { number: i.number })}
                            onClick={() => setInstallmentFor({ enrollment: e, installment: i })}
                          >
                            {t('common.edit')}
                          </button>
                        )}
                        {mayManageEnrollments && i.canDelete && (
                          <button
                            type="button"
                            className="btn sm danger"
                            aria-label={t('students.installment.deleteNamed', { number: i.number })}
                            onClick={() => setConfirm({ kind: 'installment', installment: i, enrollment: e })}
                          >
                            {t('common.delete')}
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      ))}

      <TaskFormDialog open={addingTask} about={{ kind: 'student', id: s.id, name: s.fullName }} onClose={() => setAddingTask(false)} />
      <EnrollmentFormDialog open={enrolling} student={s} onClose={() => setEnrolling(false)} />
      <EnrollmentFormDialog
        open={editingEnrollment !== null}
        student={s}
        enrollment={editingEnrollment ?? undefined}
        onClose={() => setEditingEnrollment(null)}
      />
      <InstallmentDialog
        open={installmentFor !== null}
        enrollment={installmentFor?.enrollment ?? null}
        installment={installmentFor?.installment ?? null}
        onClose={() => setInstallmentFor(null)}
      />
      <RecordPaymentDialog
        open={paying !== null}
        installment={paying?.installment ?? null}
        universityName={paying?.enrollment.university.name ?? ''}
        onClose={() => setPaying(null)}
      />
      <CommissionDialog
        open={commissionFor !== null}
        enrollment={commissionFor}
        agentName={commissionFor?.shareAgent?.name ?? s.agent?.name ?? ''}
        onClose={() => setCommissionFor(null)}
      />

      <Dialog
        open={rejecting !== null}
        title={t('receipts.rejectTitle')}
        subtitle={rejecting ? t('receipts.rejectSubtitle', { student: s.fullName, amount: formatMoney(rejecting.amount, lang) }) : undefined}
        submitLabel={t('receipts.reject')}
        submitting={review.isPending}
        danger
        onClose={() => setRejecting(null)}
        onSubmit={() => {
          if (!rejecting?.latestReceipt) return
          review.mutate(
            { receiptId: rejecting.latestReceipt.id, action: 'reject', reason: reason.trim() },
            {
              onSuccess: () => setRejecting(null),
              onError: (err) => {
                setRejecting(null)
                onReviewError(err)
              },
            },
          )
        }}
      >
        <label className="field">
          <span>{t('receipts.reason')}</span>
          <textarea
            name="reason"
            required
            maxLength={500}
            placeholder={t('receipts.reasonPlaceholder')}
            value={reason}
            onChange={(ev) => setReason(ev.target.value)}
          />
        </label>
      </Dialog>

      <Dialog
        open={cancelling !== null}
        title={cancelling ? t('students.enrollment.cancelTitle', { university: cancelling.university.name }) : ''}
        subtitle={t('students.enrollment.cancelNote')}
        submitLabel={t('students.enrollment.cancel')}
        submitting={cancelEnrollment.isPending}
        danger
        problem={cancelProblem}
        onClose={() => setCancelling(null)}
        onSubmit={() => {
          if (!cancelling) return
          setCancelProblem(null)
          cancelEnrollment.mutate(
            { id: cancelling.id, reason: cancelReason.trim() },
            {
              onSuccess: () => setCancelling(null),
              onError: (err) =>
                setCancelProblem(
                  err instanceof ApiError && err.code === 'receipt_pending'
                    ? { text: t('applications.errors.receiptPending') }
                    : refused(err, t, { reason: t('form.required') }),
                ),
            },
          )
        }}
      >
        <label className="field">
          <span>{t('students.enrollment.cancelReason')}</span>
          <textarea name="reason" required dir="auto" rows={3} maxLength={500} value={cancelReason} onChange={(ev) => setCancelReason(ev.target.value)} />
        </label>
      </Dialog>

      <Dialog
        open={confirm !== null}
        title={
          confirm?.kind === 'student'
            ? t('students.confirm.student', { name: s.fullName })
            : confirm?.kind === 'enrollment'
              ? t('students.confirm.enrollment', { university: confirm.enrollment.university.name })
              : confirm?.kind === 'installment'
                ? t('students.confirm.installment', { number: confirm.installment.number, university: confirm.enrollment.university.name })
                : confirm?.kind === 'share'
                  ? t('students.confirm.share', { university: confirm.enrollment.university.name })
                  : ''
        }
        subtitle={t('students.confirm.cannotUndo')}
        submitLabel={t('common.delete')}
        submitting={deleteStudent.isPending || deleteEnrollment.isPending || deleteInstallment.isPending || clearShare.isPending}
        danger
        onClose={() => setConfirm(null)}
        onSubmit={runConfirm}
      />
    </>
  )
}
