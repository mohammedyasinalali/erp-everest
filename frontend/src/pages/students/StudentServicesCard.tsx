import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { currencies, formatDate, formatMoney, formatMoneyList, isolated, todayIso, type Currency } from '../../lib/format'
import {
  useAddDocument,
  useAddService,
  useCancelService,
  useGiveBackDocument,
  useMoveService,
  useStudentServices,
  useUpdateService,
} from '../../studentServices/api'
import { amountOrZero, serviceError, serviceProblem } from '../../studentServices/text'
import { movableStatuses, serviceKinds, type DocumentRow, type ServiceKind, type ServiceRow, type ServiceStatus } from '../../studentServices/types'
import type { EnrollmentView } from '../../students/types'
import { useAssignees } from '../../tasks/api'

type Open =
  | { kind: 'add' }
  | { kind: 'edit'; service: ServiceRow }
  | { kind: 'cancel'; service: ServiceRow }
  | { kind: 'document' }
  | { kind: 'giveBack'; document: DocumentRow }
  | null

/** Services after the sale and the original documents held for the student (R02-03). */
export default function StudentServicesCard({ studentId, enrollments }: { studentId: string; enrollments: EnrollmentView[] }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const manage = can(state.user, 'services.manage')
  const query = useStudentServices(studentId)
  const move = useMoveService()
  const [open, setOpen] = useState<Open>(null)
  const [error, setError] = useState<string | null>(null)
  const date = (d: string) => formatDate(d, lang, { withYear: true })
  const money = (amount: number, currency: Currency) => <bdi>{formatMoney({ amount, currency }, lang)}</bdi>

  function changeStatus(service: ServiceRow, status: ServiceStatus) {
    setError(null)
    move.mutate({ id: service.id, status }, { onError: (e) => setError(serviceError(e, t)) })
  }

  return (
    <section className="card" aria-labelledby="student-services">
      <div className="pane-head">
        <h2 id="student-services">{t('services.title')}</h2>
        {manage && (
          <div className="actions">
            <button type="button" className="btn sm" onClick={() => setOpen({ kind: 'document' })}>
              + {t('services.addDocument')}
            </button>
            <button type="button" className="btn sm primary" onClick={() => setOpen({ kind: 'add' })}>
              + {t('services.add')}
            </button>
          </div>
        )}
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <QueryState query={query}>
        {(view) => (
          <>
            {view.services.length === 0 ? (
              <p className="empty">{t('services.none')}</p>
            ) : (
              <>
                <p className="muted">
                  {t('services.totals', {
                    cost: isolated(formatMoneyList(view.cost, lang)),
                    charged: isolated(formatMoneyList(view.charged, lang)),
                    net: isolated(formatMoneyList(view.net, lang)),
                  })}
                </p>
                <div className="table-wrap">
                  <table className="data">
                    <thead>
                      <tr>
                        <th>{t('services.kind')}</th>
                        <th>{t('services.assignedTo')}</th>
                        <th>{t('services.dueOn')}</th>
                        <th>{t('services.status')}</th>
                        <th>{t('services.cost')}</th>
                        <th>{t('services.price')}</th>
                        <th>{t('services.owed')}</th>
                        <th />
                      </tr>
                    </thead>
                    <tbody>
                      {view.services.map((s) => (
                        <tr key={s.id}>
                          <td>
                            <strong>{t(`services.kinds.${s.kind}`)}</strong>
                            {(s.description || s.university) && (
                              <div className="muted">{[s.description, s.university].filter(Boolean).join(' · ')}</div>
                            )}
                            {s.note && <div className="muted">{s.note}</div>}
                          </td>
                          <td>{s.assignedTo?.name ?? '—'}</td>
                          <td>
                            {s.dueOn ? date(s.dueOn) : '—'}
                            {s.late && <span className="pill warn"> {t('services.late')}</span>}
                          </td>
                          <td>
                            {manage && s.status !== 'Cancelled' ? (
                              <select
                                aria-label={t('services.status')}
                                value={s.status}
                                disabled={move.isPending}
                                onChange={(e) => changeStatus(s, e.target.value as ServiceStatus)}
                              >
                                {movableStatuses.map((x) => (
                                  <option key={x} value={x}>
                                    {t(`services.statuses.${x}`)}
                                  </option>
                                ))}
                              </select>
                            ) : (
                              <span className={`pill ${s.status === 'Done' ? 'ok' : s.status === 'Cancelled' ? 'muted' : 'info'}`}>
                                {t(`services.statuses.${s.status}`)}
                              </span>
                            )}
                            {s.doneOn && <div className="muted">{date(s.doneOn)}</div>}
                          </td>
                          <td>{money(s.cost, s.currency)}</td>
                          <td>{s.price === 0 ? <span className="pill muted">{t('services.free')}</span> : money(s.price, s.currency)}</td>
                          <td>{s.owed === null ? '—' : money(s.owed, s.currency)}</td>
                          <td>
                            {manage && s.status !== 'Cancelled' && (
                              <div className="actions">
                                <button type="button" className="btn sm" onClick={() => setOpen({ kind: 'edit', service: s })}>
                                  {t('common.edit')}
                                </button>
                                <button type="button" className="btn sm" onClick={() => setOpen({ kind: 'cancel', service: s })}>
                                  {t('services.cancel')}
                                </button>
                              </div>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </>
            )}

            <h3>{t('services.documents')}</h3>
            {view.documents.length === 0 ? (
              <p className="empty">{t('services.noDocuments')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('services.item')}</th>
                      <th>{t('services.receivedOn')}</th>
                      <th>{t('services.heldBy')}</th>
                      <th>{t('services.returnDue')}</th>
                      <th>{t('services.returnedOn')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {view.documents.map((d) => (
                      <tr key={d.id}>
                        <td>
                          {d.item}
                          {d.note && <div className="muted">{d.note}</div>}
                        </td>
                        <td>{date(d.receivedOn)}</td>
                        <td>{d.heldBy?.name ?? '—'}</td>
                        <td>
                          {d.returnDue ? date(d.returnDue) : '—'}
                          {d.overdue && <span className="pill rejected"> {t('services.overdue')}</span>}
                        </td>
                        <td>
                          {d.returnedOn ? (
                            date(d.returnedOn)
                          ) : manage ? (
                            <button type="button" className="btn sm" onClick={() => setOpen({ kind: 'giveBack', document: d })}>
                              {t('services.giveBack')}
                            </button>
                          ) : (
                            <span className="pill info">{t('services.held')}</span>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </QueryState>

      {(open?.kind === 'add' || open?.kind === 'edit') && (
        <ServiceDialog
          studentId={studentId}
          enrollments={enrollments}
          service={open.kind === 'edit' ? open.service : null}
          onClose={() => setOpen(null)}
        />
      )}
      {open?.kind === 'cancel' && <CancelDialog service={open.service} onClose={() => setOpen(null)} />}
      {open?.kind === 'document' && <DocumentDialog studentId={studentId} onClose={() => setOpen(null)} />}
      {open?.kind === 'giveBack' && <GiveBackDialog document={open.document} onClose={() => setOpen(null)} />}
    </section>
  )
}

function ServiceDialog({
  studentId,
  enrollments,
  service,
  onClose,
}: {
  studentId: string
  enrollments: EnrollmentView[]
  service: ServiceRow | null
  onClose: () => void
}) {
  const { t } = useTranslation()
  const add = useAddService(studentId)
  const update = useUpdateService()
  const assignees = useAssignees()
  const [kind, setKind] = useState<ServiceKind>(service?.kind ?? 'Visa')
  const [enrollmentId, setEnrollmentId] = useState(service?.enrollmentId ?? '')
  const [description, setDescription] = useState(service?.description ?? '')
  const [assignedToId, setAssignedToId] = useState(service?.assignedTo?.id ?? '')
  const [dueOn, setDueOn] = useState(service?.dueOn ?? '')
  const [currency, setCurrency] = useState<Currency>(service?.currency ?? 'USD')
  const [cost, setCost] = useState(service ? String(service.cost) : '')
  const [price, setPrice] = useState(service ? String(service.price) : '')
  const [note, setNote] = useState(service?.note ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const owed = service?.obligationId != null
  const free = amountOrZero(price) === 0
  // A new service isn't put on a cancelled registration; one that was already on it still names it.
  const registrations = enrollments.filter((e) => !e.cancelled || e.id === service?.enrollmentId)

  function submit() {
    const c = amountOrZero(cost)
    const p = amountOrZero(price)
    if (c === null || p === null) return
    const body = {
      enrollmentId: enrollmentId || null,
      kind,
      description: description.trim() || null,
      assignedToId: assignedToId || null,
      dueOn: dueOn || null,
      currency,
      cost: c,
      price: p,
      note: note.trim() || null,
    }
    const options = { onSuccess: onClose, onError: (e: unknown) => setProblem(serviceProblem(e, t)) }
    if (service) update.mutate({ id: service.id, ...body }, options)
    else add.mutate(body, options)
  }

  return (
    <Dialog
      open
      title={service ? t('services.edit') : t('services.add')}
      subtitle={t('services.freeHint')}
      submitLabel={t('common.save')}
      submitting={add.isPending || update.isPending}
      check={() => ({
        cost: amountOrZero(cost) === null && t('services.errors.amount'),
        price: amountOrZero(price) === null && t('services.errors.amount'),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('services.kind')}</span>
        <select name="kind" value={kind} disabled={!!service} onChange={(e) => setKind(e.target.value as ServiceKind)}>
          {serviceKinds.map((k) => (
            <option key={k} value={k}>
              {t(`services.kinds.${k}`)}
            </option>
          ))}
        </select>
      </label>
      {registrations.length > 0 && (
        <label className="field">
          <span>{t('services.enrollment')}</span>
          <select name="enrollmentId" value={enrollmentId} disabled={!!service} onChange={(e) => setEnrollmentId(e.target.value)}>
            <option value="">{t('services.noEnrollment')}</option>
            {registrations.map((e) => (
              <option key={e.id} value={e.id}>
                {e.university.name}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="field">
        <span>{t('services.description')}</span>
        <input name="description" maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('services.assignedTo')}</span>
        <select name="assignedToId" value={assignedToId} onChange={(e) => setAssignedToId(e.target.value)}>
          <option value="">—</option>
          {(assignees.data ?? []).map((a) => (
            <option key={a.id} value={a.id}>
              {a.name}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('services.dueOn')}</span>
        <input name="dueOn" type="date" value={dueOn} onChange={(e) => setDueOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('services.currency')}</span>
        <select name="currency" value={currency} disabled={owed} onChange={(e) => setCurrency(e.target.value as Currency)}>
          {currencies.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('services.cost')}</span>
        <input name="cost" inputMode="decimal" value={cost} onChange={(e) => setCost(e.target.value)} placeholder="0" />
      </label>
      <label className="field">
        <span>{t('services.price')}</span>
        <input name="price" inputMode="decimal" value={price} disabled={owed} onChange={(e) => setPrice(e.target.value)} placeholder="0" />
        <small className="muted">{owed ? t('services.priceFixed') : free ? t('services.freeNote') : t('services.chargedNote')}</small>
      </label>
      <label className="field">
        <span>{t('services.note')}</span>
        <textarea name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function CancelDialog({ service, onClose }: { service: ServiceRow; onClose: () => void }) {
  const { t } = useTranslation()
  const cancel = useCancelService()
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  return (
    <Dialog
      open
      danger
      title={t('services.cancelTitle', { kind: t(`services.kinds.${service.kind}`) })}
      subtitle={service.obligationId ? t('services.cancelOwed') : undefined}
      submitLabel={t('services.cancel')}
      submitting={cancel.isPending}
      problem={problem}
      onClose={onClose}
      onSubmit={() =>
        cancel.mutate({ id: service.id, reason: reason.trim() }, { onSuccess: onClose, onError: (e) => setProblem(serviceProblem(e, t)) })
      }
    >
      <label className="field">
        <span>{t('services.reason')}</span>
        <textarea name="reason" required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}

function DocumentDialog({ studentId, onClose }: { studentId: string; onClose: () => void }) {
  const { t } = useTranslation()
  const add = useAddDocument(studentId)
  const assignees = useAssignees()
  const [item, setItem] = useState('')
  const [receivedOn, setReceivedOn] = useState(todayIso())
  const [heldById, setHeldById] = useState('')
  const [returnDue, setReturnDue] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  return (
    <Dialog
      open
      title={t('services.addDocument')}
      subtitle={t('services.documentHint')}
      submitLabel={t('common.save')}
      submitting={add.isPending}
      problem={problem}
      onClose={onClose}
      onSubmit={() =>
        add.mutate(
          {
            item: item.trim() || null,
            receivedOn: receivedOn || null,
            heldById: heldById || null,
            returnDue: returnDue || null,
            note: note.trim() || null,
          },
          { onSuccess: onClose, onError: (e) => setProblem(serviceProblem(e, t)) },
        )
      }
    >
      <label className="field">
        <span>{t('services.item')}</span>
        <input name="item" required maxLength={500} value={item} onChange={(e) => setItem(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('services.receivedOn')}</span>
        <input name="receivedOn" type="date" required max={todayIso()} value={receivedOn} onChange={(e) => setReceivedOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('services.heldBy')}</span>
        <select name="heldById" value={heldById} onChange={(e) => setHeldById(e.target.value)}>
          <option value="">—</option>
          {(assignees.data ?? []).map((a) => (
            <option key={a.id} value={a.id}>
              {a.name}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('services.returnDue')}</span>
        <input name="returnDue" type="date" min={receivedOn} value={returnDue} onChange={(e) => setReturnDue(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('services.note')}</span>
        <textarea name="note" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function GiveBackDialog({ document, onClose }: { document: DocumentRow; onClose: () => void }) {
  const { t } = useTranslation()
  const giveBack = useGiveBackDocument()
  const [on, setOn] = useState(todayIso())
  const [problem, setProblem] = useState<FormProblem | null>(null)

  return (
    <Dialog
      open
      title={t('services.giveBackTitle', { item: document.item })}
      submitLabel={t('services.giveBack')}
      submitting={giveBack.isPending}
      problem={problem}
      onClose={onClose}
      onSubmit={() => giveBack.mutate({ id: document.id, on: on || null }, { onSuccess: onClose, onError: (e) => setProblem(serviceProblem(e, t)) })}
    >
      <label className="field">
        <span>{t('services.returnedOn')}</span>
        <input name="on" type="date" required min={document.receivedOn} max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
    </Dialog>
  )
}
