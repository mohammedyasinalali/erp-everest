import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../../agents/api'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import CashSource from '../../components/CashSource'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import FileDrop from '../../components/FileDrop'
import QueryState from '../../components/QueryState'
import {
  useCollect,
  useCollectionCash,
  useAttachToClaim,
  useCommission,
  useConfirm,
  useDecideClaim,
  useInvoice,
  useOpenClaim,
  useSaveAmounts,
  useProve,
  useWithdrawProof,
} from '../../commissions/api'
import { beforeConfirmation, commissionPill, type ClaimDecision, type ClaimReason, type ClaimRow, type CommissionDetail, type EvidenceRow } from '../../commissions/types'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { collectionTypes, type CollectionType, type EligibilityCondition } from '../../partners/types'
import { noCashSource } from '../../treasury/types'
import NotFoundPage from '../NotFoundPage'

/** Tax and additions are often nothing: empty or 0 is fine. */
function amountOrZero(value: string): number | null {
  return /^\s*0*(\.0*)?\s*$/.test(value) ? 0 : parseAmount(value)
}

function formatDateTime(iso: string, lang: string): string {
  return new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))
}

/** Why a change was refused, by field: `known` gives the reasons of the form's own fields. */
function commissionProblem(err: unknown, t: TFunction, known: Record<string, string> = {}): FormProblem {
  if (err instanceof ApiError) {
    if (err.code === 'stale') return { text: t('partnerCommissions.errors.stale') }
    if (err.code === 'finance_only') return { fields: { kind: t('partnerCommissions.errors.financeOnly') } }
    if (err.code === 'exceeds') return { fields: { movementId: t('partnerCommissions.errors.receiptUsed') } }
    if (err.code && ['period_closed', 'backdate_not_allowed'].includes(err.code)) return { fields: { receivedOn: t(`treasury.errors.${err.code}`) } }
    if (err.status === 403) return { text: t('partnerCommissions.errors.forbidden') }
  }
  return refused(err, t, { commission: t('partnerCommissions.errors.moved'), ...known })
}

export default function CommissionPage() {
  const { id = '' } = useParams()
  const query = useCommission(id)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return <QueryState query={query}>{(c) => <Commission c={c} />}</QueryState>
}

function Commission({ c }: { c: CommissionDetail }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const money = (amount: number) => <bdi>{formatMoney({ amount, currency: c.currency }, lang)}</bdi>
  const openClaim = c.claims.find((x) => x.decision === null) ?? null
  const editable = beforeConfirmation.includes(c.status)
  const collecting = c.status === 'Confirmed' || c.status === 'Invoiced' || c.status === 'PartlyCollected'
  // A commission the partner already paid can still be claimed back (R05-04); one written off with nothing collected can't.
  const reviewable = c.status !== 'Closed' || c.collectedTotal > 0
  const [dialog, setDialog] = useState<null | 'amounts' | 'confirm' | 'invoice' | 'collect' | 'claim' | 'decide'>(null)
  const close = () => setDialog(null)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/commissions">{t('partnerCommissions.title')}</Link>
        <span aria-hidden="true">›</span>
        <span dir="ltr">{c.applicationCode}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
            {t('partnerCommissions.heading', { code: c.applicationCode })}
            <span className={`pill ${commissionPill[c.status]}`}>{t(`partnerCommissions.status.${c.status}`)}</span>
          </h1>
          <p>
            <Link to={`/students/${c.student.id}`} dir="auto">
              {c.student.name}
            </Link>
            {' · '}
            <span dir="auto">{c.university}</span>
            {' · '}
            <Link to={`/applications/${c.applicationId}`}>{t('partnerCommissions.openApplication')}</Link>
          </p>
        </div>
      </div>

      {openClaim && (
        <p className="notice" role="status">
          {t('partnerCommissions.claims.open')}
        </p>
      )}

      <section className="card" aria-label={t('partnerCommissions.amount.title')}>
        <h2>{t('partnerCommissions.amount.title')}</h2>
        <dl className="app-facts">
          <Fact label={t('partnerCommissions.amount.agreement')}>
            <Link to={`/partners/${c.partnerId}`} dir="auto">
              {c.partner}
            </Link>{' '}
            <small className="muted">· {t('partners.version', { version: c.version })}</small>
          </Fact>
          <Fact label={t('partnerCommissions.amount.fee')}>
            <bdi>{formatMoney(c.fee, lang)}</bdi>
          </Fact>
          <Fact label={t('partnerCommissions.amount.calculated')}>
            {c.calculated !== null ? money(c.calculated) : t(`partnerCommissions.amount.${c.noRule ? 'noRule' : c.base === 'AmountPaid' ? 'waitsForPayment' : 'manual'}`)}
            {c.base === 'AmountPaid' && c.calculated !== null && <small className="muted"> · {t('partnerCommissions.amount.onPaid')}</small>}
          </Fact>
          <Fact label={t('partnerCommissions.amount.gross')}>{money(c.gross)}</Fact>
          {c.tax > 0 && <Fact label={t('partnerCommissions.amount.tax')}>{money(c.tax)}</Fact>}
          {c.bonus > 0 && <Fact label={t('partnerCommissions.amount.bonus')}>{money(c.bonus)}</Fact>}
          <Fact label={t('partnerCommissions.amount.total')}>
            <b>{money(c.total)}</b>
          </Fact>
          {c.exceptionReason && <Fact label={t('partnerCommissions.amount.reason')}>{c.exceptionReason}</Fact>}
          {c.expectedOn && <Fact label={t('partnerCommissions.amount.expectedOn')}>{formatDate(c.expectedOn, lang, { withYear: true })}</Fact>}
          {c.enteredBy && c.enteredAt && (
            <Fact label={t('partnerCommissions.amount.enteredBy')}>
              {c.enteredBy} <small className="muted">· {formatDateTime(c.enteredAt, lang)}</small>
            </Fact>
          )}
          {c.reducedFrom !== null && c.reducedOn && (
            <Fact label={t('partnerCommissions.amount.reduced')}>
              {t('partnerCommissions.amount.reducedText', { date: formatDate(c.reducedOn, lang, { withYear: true }) })} {money(c.reducedFrom)}
            </Fact>
          )}
        </dl>
        {editable && !openClaim && (
          <div className="actions">
            <button type="button" className="btn" onClick={() => setDialog('amounts')}>
              {t('partnerCommissions.amount.edit')}
            </button>
          </div>
        )}
      </section>

      <Conditions c={c} editable={editable && !openClaim} />

      <section className="card" aria-label={t('partnerCommissions.review.title')}>
        <h2>{t('partnerCommissions.review.title')}</h2>
        {c.confirmedAmount !== null ? (
          <dl className="app-facts">
            <Fact label={t('partnerCommissions.review.amount')}>
              <b>{money(c.confirmedAmount)}</b>
            </Fact>
            {c.confirmNote && <Fact label={t('partnerCommissions.review.note')}>{c.confirmNote}</Fact>}
            {c.confirmedBy && c.confirmedAt && (
              <Fact label={t('partnerCommissions.review.by')}>
                {c.confirmedBy} <small className="muted">· {formatDateTime(c.confirmedAt, lang)}</small>
              </Fact>
            )}
          </dl>
        ) : (
          <p className="muted">{c.status === 'Met' ? t('partnerCommissions.review.waiting') : t('partnerCommissions.review.notYet')}</p>
        )}
        {c.needsReconfirmation && (
          <p className="notice" role="status">
            {t('partnerCommissions.review.changed')} {money(c.calculated ?? 0)}
          </p>
        )}
        {(c.status === 'Met' || c.needsReconfirmation) && c.canReview && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setDialog('confirm')}>
              {t(c.needsReconfirmation ? 'partnerCommissions.review.again' : 'partnerCommissions.review.confirm')}
            </button>
          </div>
        )}
      </section>

      <section className="card" aria-label={t('partnerCommissions.collect.title')}>
        <h2>{t('partnerCommissions.collect.title')}</h2>
        <dl className="app-facts">
          <Fact label={t('partnerCommissions.collect.entitlement')}>{money(c.entitlement)}</Fact>
          {c.collectedByKind.map((k) => (
            <Fact key={k.kind} label={t(`partners.collections.${k.kind}`)}>
              {money(k.amount)}
            </Fact>
          ))}
          {c.losses > 0 && <Fact label={t('partnerCommissions.collect.losses')}>{money(c.losses)}</Fact>}
          <Fact label={t('partnerCommissions.collect.outstanding')}>
            <b>{money(c.outstanding)}</b>
          </Fact>
          {c.invoiceNumber && (
            <Fact label={t('partnerCommissions.collect.invoice')}>
              <span dir="ltr">{c.invoiceNumber}</span>
              {c.invoicedOn && <small className="muted"> · {formatDate(c.invoicedOn, lang, { withYear: true })}</small>}
            </Fact>
          )}
        </dl>
        {c.collections.length > 0 && (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('partnerCommissions.collect.date')}</th>
                  <th>{t('partnerCommissions.collect.kind')}</th>
                  <th>{t('partnerCommissions.collect.amount')}</th>
                  <th className="hide-sm">{t('partnerCommissions.collect.note')}</th>
                </tr>
              </thead>
              <tbody>
                {c.collections.map((x) => (
                  <tr key={x.id} className={x.reversedAt ? 'muted' : undefined}>
                    <td>{formatDate(x.receivedOn, lang, { withYear: true })}</td>
                    <td>{t(`partners.collections.${x.kind}`)}</td>
                    <td>
                      {money(x.amount)}
                      {x.reversedAt && (
                        <div>
                          <small className="pill muted">{t('partnerCommissions.collect.reversed')}</small>
                        </div>
                      )}
                    </td>
                    <td className="hide-sm">
                      {x.note}
                      {x.recordedBy && <small className="muted"> · {x.recordedBy}</small>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {collecting && (
          <div className="actions">
            {c.status === 'Confirmed' && (
              <button type="button" className="btn" onClick={() => setDialog('invoice')}>
                {t('partnerCommissions.collect.invoiceAction')}
              </button>
            )}
            <button type="button" className="btn primary" onClick={() => setDialog('collect')}>
              {t('partnerCommissions.collect.add')}
            </button>
          </div>
        )}
      </section>

      <section className="card" aria-label={t('partnerCommissions.claims.title')}>
        <h2>{t('partnerCommissions.claims.title')}</h2>
        {c.claims.length === 0 ? <p className="muted">{t('partnerCommissions.claims.none')}</p> : c.claims.map((x) => <Claim key={x.id} c={c} claim={x} />)}
        <div className="actions">
          {openClaim && c.canReview && (
            <button type="button" className="btn primary" onClick={() => setDialog('decide')}>
              {t('partnerCommissions.claims.decide')}
            </button>
          )}
          {!openClaim && reviewable && (
            <button type="button" className="btn" onClick={() => setDialog('claim')}>
              {t('partnerCommissions.claims.openAction')}
            </button>
          )}
        </div>
      </section>

      {dialog === 'amounts' && <AmountsDialog c={c} onClose={close} />}
      {dialog === 'confirm' && <ConfirmDialog c={c} onClose={close} />}
      {dialog === 'invoice' && <InvoiceDialog c={c} onClose={close} />}
      {dialog === 'collect' && <CollectDialog c={c} onClose={close} />}
      {dialog === 'claim' && <ClaimDialog c={c} onClose={close} />}
      {dialog === 'decide' && openClaim && <DecideDialog c={c} claim={openClaim} onClose={close} />}
    </>
  )
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  )
}

/** The agreement's eligibility conditions: proving each moves the commission from expected to met (R04-03). */
function Conditions({ c, editable }: { c: CommissionDetail; editable: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const withdraw = useWithdrawProof(c.id)
  const [proving, setProving] = useState<EligibilityCondition | null>(null)
  const [error, setError] = useState<ReactNode>(null)
  const remove = (condition: EligibilityCondition) => {
    setError(null)
    withdraw.mutate(condition, {
      onError: (e) => {
        const { text, fields } = commissionProblem(e, t)
        setError(text ?? Object.values(fields ?? {}).join(' '))
      },
    })
  }
  return (
    <section className="card" aria-label={t('partnerCommissions.conditions.title')}>
      <h2>{t('partnerCommissions.conditions.title')}</h2>
      {c.required.length === 0 ? (
        <p className="muted">{t('partnerCommissions.conditions.none')}</p>
      ) : (
        <dl className="app-facts">
          {c.required.map((condition) => {
            const e = c.evidence.find((x) => x.condition === condition)
            return (
              <Fact key={condition} label={t(`partners.conditions.${condition}`)}>
                {e ? (
                  <>
                    <span className="pill ok">{t('partnerCommissions.conditions.proven')}</span> {formatDate(e.provenOn, lang, { withYear: true })}
                    {e.reference && (
                      <div>
                        <bdi>{e.reference}</bdi>
                      </div>
                    )}
                    {e.file && (
                      <div>
                        <PaperLink fileId={e.file.fileId} name={e.file.name} />
                      </div>
                    )}
                    <div>
                      <small className="muted">
                        {e.recordedBy
                          ? `${e.recordedBy} · ${formatDateTime(e.recordedAt, lang)}`
                          : !e.reference && !e.file && t('partnerCommissions.conditions.noProof')}
                      </small>
                    </div>
                  </>
                ) : (
                  <span className="pill warn">{t('partnerCommissions.conditions.missing')}</span>
                )}
                {editable && (
                  <div>
                    <button
                      type="button"
                      className="link-btn"
                      aria-label={`${t(e ? 'common.edit' : 'partnerCommissions.conditions.prove')}: ${t(`partners.conditions.${condition}`)}`}
                      onClick={() => setProving(condition)}
                    >
                      {t(e ? 'common.edit' : 'partnerCommissions.conditions.prove')}
                    </button>
                    {e && (
                      <>
                        {' · '}
                        <button
                          type="button"
                          className="link-btn"
                          disabled={withdraw.isPending}
                          aria-label={`${t('partnerCommissions.conditions.withdraw')}: ${t(`partners.conditions.${condition}`)}`}
                          onClick={() => remove(condition)}
                        >
                          {t('partnerCommissions.conditions.withdraw')}
                        </button>
                      </>
                    )}
                  </div>
                )}
              </Fact>
            )
          })}
        </dl>
      )}
      {proving && (
        <ProofDialog c={c} condition={proving} proof={c.evidence.find((x) => x.condition === proving)} onClose={() => setProving(null)} />
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  )
}

function PaperLink({ fileId, name }: { fileId: string; name: string }) {
  return (
    <a href={fileUrl(fileId)} target="_blank" rel="noreferrer" dir="auto">
      {name}
    </a>
  )
}

/** What proves a condition: its date, with a new file, one already on the application, or a written reference. */
function ProofDialog({
  c,
  condition,
  proof,
  onClose,
}: {
  c: CommissionDetail
  condition: EligibilityCondition
  proof?: EvidenceRow
  onClose: () => void
}) {
  const { t } = useTranslation()
  const prove = useProve(c.id)
  const [on, setOn] = useState(proof?.provenOn ?? todayIso())
  const [reference, setReference] = useState(proof?.reference ?? '')
  const [fileId, setFileId] = useState(proof?.file?.fileId ?? '')
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  // The file it was proven with stays a choice, beside the application's.
  const papers = [
    ...(proof?.file && !c.applicationPapers.some((p) => p.fileId === proof.file!.fileId) ? [{ fileId: proof.file.fileId, label: proof.file.name }] : []),
    ...c.applicationPapers.map((p) => ({ fileId: p.fileId, label: `${t(`applications.fileKinds.${p.kind}`)} · ${p.name}` })),
  ]

  const submit = () => {
    const form = new FormData()
    form.append('condition', condition)
    form.append('provenOn', on)
    if (reference.trim()) form.append('reference', reference.trim())
    if (file) form.append('file', file)
    else if (fileId) form.append('fileId', fileId)
    prove.mutate(form, {
      onSuccess: onClose,
      onError: (e) =>
        setProblem(
          commissionProblem(e, t, {
            provenOn: t('partnerCommissions.conditions.futureDate'),
            reference: t('partnerCommissions.conditions.needsProof'),
            file: t('partnerCommissions.errors.file'),
          }),
        ),
    })
  }

  return (
    <Dialog
      open
      title={t(`partners.conditions.${condition}`)}
      subtitle={t('partnerCommissions.conditions.hint')}
      submitLabel={t('common.save')}
      submitting={prove.isPending}
      check={() => ({ reference: !reference.trim() && !file && !fileId && t('partnerCommissions.conditions.needsProof') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('partnerCommissions.conditions.provenOn')}</span>
        <input name="provenOn" type="date" required max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
      <label className="field">
        <span>{t(condition === 'AcceptanceCode' ? 'partnerCommissions.conditions.code' : 'partnerCommissions.conditions.reference')}</span>
        <input name="reference" dir="auto" maxLength={500} value={reference} onChange={(e) => setReference(e.target.value)} />
      </label>
      {papers.length > 0 && !file && (
        <label className="field">
          <span>{t('partnerCommissions.conditions.paper')}</span>
          <select name="fileId" value={fileId} onChange={(e) => setFileId(e.target.value)}>
            <option value="">{t('partnerCommissions.conditions.noPaper')}</option>
            {papers.map((p) => (
              <option key={p.fileId} value={p.fileId}>
                {p.label}
              </option>
            ))}
          </select>
        </label>
      )}
      <div className="field">
        <span>{t('partnerCommissions.conditions.newFile')}</span>
        <FileDrop file={file} onChange={setFile} />
      </div>
    </Dialog>
  )
}

function Claim({ c, claim: x }: { c: CommissionDetail; claim: ClaimRow }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const [attaching, setAttaching] = useState(false)
  const money = (amount: number) => <bdi>{formatMoney({ amount, currency: c.currency }, i18n.language)}</bdi>
  const lang = i18n.language
  return (
    <dl className="app-facts" aria-label={t(`partnerCommissions.claims.reasons.${x.reason}`)}>
      <Fact label={t(`partnerCommissions.claims.reasons.${x.reason}`)}>
        <span dir="auto">{x.details}</span>
        <div>
          <small className="muted">
            {x.openedBy ?? t('partnerCommissions.claims.system')} · {formatDateTime(x.openedAt, lang)}
          </small>
        </div>
      </Fact>
      <Fact label={t('partnerCommissions.claims.decision')}>
        {x.decision === null ? (
          <span className="pill rejected">{t('partnerCommissions.claims.pending')}</span>
        ) : (
          <>
            {t(`partnerCommissions.claims.decisions.${x.decision}`)}
            {x.approvedLoss !== null && (
              <>
                {' · '}
                <bdi>{formatMoney({ amount: x.approvedLoss, currency: c.currency }, lang)}</bdi>
              </>
            )}
            {x.recovery && (
              <div>
                {t('partnerCommissions.claims.recovered')} {money(x.recovery.recovered)} {t('partnerCommissions.claims.outOf')} {money(x.recovery.amount)}
                {x.recovery.cancelled && <small className="muted"> · {t('partnerCommissions.claims.recoveryCancelled')}</small>}
                {x.recovery.obligationId && can(state.user, 'treasury.view') && (
                  <>
                    {' · '}
                    <Link to={`/treasury/obligations/${x.recovery.obligationId}`}>{t('partnerCommissions.claims.openDebt')}</Link>
                  </>
                )}
              </div>
            )}
            {x.decisionNote && <div dir="auto">{x.decisionNote}</div>}
            <div>
              <small className="muted">
                {x.decidedBy} · {x.decidedAt && formatDateTime(x.decidedAt, lang)}
              </small>
            </div>
          </>
        )}
      </Fact>
      <Fact label={t('partnerCommissions.claims.files')}>
        {x.files.map((f) => (
          <div key={f.fileId}>
            <PaperLink fileId={f.fileId} name={f.name} />
            <small className="muted">
              {' '}
              · {f.addedBy} · {formatDateTime(f.addedAt, lang)}
            </small>
          </div>
        ))}
        <button type="button" className="link-btn" onClick={() => setAttaching(true)}>
          {t('partnerCommissions.claims.attach')}
        </button>
        {attaching && <AttachDialog c={c} claimId={x.id} onClose={() => setAttaching(false)} />}
      </Fact>
    </dl>
  )
}

function AttachDialog({ c, claimId, onClose }: { c: CommissionDetail; claimId: string; onClose: () => void }) {
  const { t } = useTranslation()
  const attach = useAttachToClaim(c.id)
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('partnerCommissions.claims.attach')}
      subtitle={t('partnerCommissions.claims.attachHint')}
      submitLabel={t('common.save')}
      submitting={attach.isPending}
      check={() => ({ file: !file && t('form.required') })}
      problem={problem}
      onSubmit={() =>
        file &&
        attach.mutate(
          { claimId, file },
          { onSuccess: onClose, onError: (e) => setProblem(commissionProblem(e, t, { file: t('partnerCommissions.errors.file') })) },
        )
      }
      onClose={onClose}
    >
      <div className="field">
        <FileDrop file={file} onChange={setFile} />
      </div>
    </Dialog>
  )
}

function AmountField({
  name,
  label,
  value,
  onChange,
  required,
}: {
  name: string
  label: string
  value: string
  onChange: (v: string) => void
  required?: boolean
}) {
  return (
    <label className="field">
      <span>{label}</span>
      <input name={name} inputMode="decimal" dir="ltr" required={required} value={value} onChange={(e) => onChange(e.target.value)} />
    </label>
  )
}

function AmountsDialog({ c, onClose }: { c: CommissionDetail; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const save = useSaveAmounts(c.id)
  const [gross, setGross] = useState(String(c.gross))
  const [tax, setTax] = useState(String(c.tax))
  const [bonus, setBonus] = useState(String(c.bonus))
  const [expectedOn, setExpectedOn] = useState(c.expectedOn ?? '')
  const [reason, setReason] = useState(c.exceptionReason ?? '')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const g = parseAmount(gross)
  const taxValue = amountOrZero(tax)
  const bonusValue = amountOrZero(bonus)
  const differs = c.calculated !== null && g !== null && g !== c.calculated

  const check = () => ({
    gross: g === null && t('form.amount'),
    tax:
      taxValue === null
        ? t('form.amount')
        : g !== null && bonusValue !== null && taxValue > g + bonusValue && t('partnerCommissions.errors.taxTooMuch'),
    bonus: bonusValue === null && t('form.amount'),
    reason: differs && !reason.trim() && t('partnerCommissions.errors.reason'),
  })

  const submit = () => {
    if (g === null || taxValue === null || bonusValue === null) return
    save.mutate(
      { gross: g, tax: taxValue, bonus: bonusValue, expectedOn: expectedOn || null, reason: differs ? reason.trim() : null },
      {
        onSuccess: onClose,
        onError: (e) =>
          setProblem(
            commissionProblem(e, t, { tax: t('partnerCommissions.errors.taxTooMuch'), reason: t('partnerCommissions.errors.reason') }),
          ),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('partnerCommissions.amount.edit')}
      submitLabel={t('common.save')}
      subtitle={t('partnerCommissions.amount.hint')}
      submitting={save.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {c.calculated !== null && (
        <p className="muted">
          {t('partnerCommissions.amount.agreementGives')} <bdi>{formatMoney({ amount: c.calculated, currency: c.currency }, i18n.language)}</bdi>
        </p>
      )}
      <AmountField name="gross" label={t('partnerCommissions.amount.gross')} value={gross} onChange={setGross} required />
      <AmountField name="tax" label={t('partnerCommissions.amount.tax')} value={tax} onChange={setTax} />
      <AmountField name="bonus" label={t('partnerCommissions.amount.bonus')} value={bonus} onChange={setBonus} />
      <label className="field">
        <span>{t('partnerCommissions.amount.expectedOn')}</span>
        <input name="expectedOn" type="date" value={expectedOn} onChange={(e) => setExpectedOn(e.target.value)} />
      </label>
      {differs && (
        <label className="field">
          <span>{t('partnerCommissions.amount.reason')}</span>
          <textarea name="reason" rows={2} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        </label>
      )}
    </Dialog>
  )
}

function ConfirmDialog({ c, onClose }: { c: CommissionDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const confirm = useConfirm(c.id)
  // The student paid more since: the agreement's new figure, with the same tax and additions.
  const total = c.needsReconfirmation && c.calculated !== null ? c.calculated - c.tax + c.bonus : c.total
  const [amount, setAmount] = useState(String(total))
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const value = parseAmount(amount)
  const differs = value !== null && value !== total

  const check = () => ({
    amount:
      value === null ? t('form.amount') : value < c.collectedTotal + c.losses && t('partnerCommissions.errors.belowCollected'),
    note: differs && !note.trim() && t('partnerCommissions.errors.note'),
  })

  const submit = () => {
    confirm.mutate(
      { amount: value, note: note.trim() || null },
      {
        onSuccess: onClose,
        onError: (e) =>
          setProblem(
            commissionProblem(e, t, { amount: t('partnerCommissions.errors.belowCollected'), note: t('partnerCommissions.errors.note') }),
          ),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('partnerCommissions.review.confirm')}
      subtitle={t('partnerCommissions.review.hint')}
      submitLabel={t('partnerCommissions.review.confirm')}
      submitting={confirm.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <AmountField name="amount" label={t('partnerCommissions.review.amount')} value={amount} onChange={setAmount} required />
      <label className="field">
        <span>{differs ? t('partnerCommissions.review.noteRequired') : t('partnerCommissions.review.note')}</span>
        <textarea name="note" rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

function InvoiceDialog({ c, onClose }: { c: CommissionDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const invoice = useInvoice(c.id)
  const [number, setNumber] = useState('')
  const [on, setOn] = useState(todayIso())
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('partnerCommissions.collect.invoiceAction')}
      submitLabel={t('common.save')}
      submitting={invoice.isPending}
      problem={problem}
      onSubmit={() => invoice.mutate({ number: number.trim(), invoicedOn: on }, { onSuccess: onClose, onError: (e) => setProblem(commissionProblem(e, t)) })}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('partnerCommissions.collect.invoice')}</span>
        <input name="number" dir="ltr" required maxLength={64} value={number} onChange={(e) => setNumber(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('partnerCommissions.collect.date')}</span>
        <input name="invoicedOn" type="date" required value={on} onChange={(e) => setOn(e.target.value)} />
      </label>
    </Dialog>
  )
}

function CollectDialog({ c, onClose }: { c: CommissionDetail; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const collect = useCollect(c.id)
  // Cash is entered by finance; grants and restricted balances never touch the treasury.
  const kinds = collectionTypes.filter((k) => k !== 'Cash' || can(state.user, 'treasury.record'))
  const [kind, setKind] = useState<CollectionType>(kinds[0])
  const inCash = kind === 'Cash'
  const cash = useCollectionCash(c.currency, inCash)
  const [source, setSource] = useState(noCashSource)
  const [file, setFile] = useState<File | null>(null)
  const [exception, setException] = useState('')
  const [amount, setAmount] = useState(String(c.outstanding))
  const [on, setOn] = useState(todayIso())
  const [note, setNote] = useState('')
  const [nominal, setNominal] = useState('')
  const [validUntil, setValidUntil] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const inGrants = kind === 'Scholarships'

  const value = parseAmount(amount)
  const face = parseAmount(nominal)

  const check = () => ({
    amount: value === null ? t('form.amount') : value > c.outstanding && t('partnerCommissions.errors.tooMuch'),
    grantNominalValue: inGrants && !!nominal.trim() && face === null && t('form.amount'),
    exceptionReason: inCash && !!source.locationId && !file && !exception.trim() && t('treasury.record.proofNeeded'),
  })

  const submit = () => {
    const form = new FormData()
    const add = (name: string, text: string) => text && form.append(name, text)
    add('kind', kind)
    add('amount', String(value))
    if (!source.movementId || !inCash) add('receivedOn', on)
    add('note', note.trim())
    if (inGrants) {
      add('grantNominalValue', face === null ? '' : String(face))
      add('grantValidUntil', validUntil)
    }
    if (inCash) {
      add('locationId', source.locationId)
      add('movementId', source.movementId)
      if (source.locationId) {
        if (c.currency !== 'USD') add('usdRate', source.rate.trim())
        add('exceptionReason', file ? '' : exception.trim())
        if (file) form.append('file', file)
      }
    }
    collect.mutate(form, {
      onSuccess: onClose,
      onError: (e) =>
        setProblem(
          commissionProblem(e, t, {
            amount: t('partnerCommissions.errors.tooMuch'),
            locationId: t('partnerCommissions.errors.cashPlace'),
            movementId: t('partnerCommissions.errors.receiptGone'),
            file: t('partnerCommissions.errors.file'),
            exceptionReason: t('treasury.record.proofNeeded'),
          }),
        ),
    })
  }

  return (
    <Dialog
      open
      title={t('partnerCommissions.collect.add')}
      submitLabel={t('common.save')}
      subtitle={t('partnerCommissions.collect.hint')}
      submitting={collect.isPending}
      check={check}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <p className="muted">
        {t('partnerCommissions.collect.outstanding')}: <bdi>{formatMoney({ amount: c.outstanding, currency: c.currency }, i18n.language)}</bdi>
      </p>
      <label className="field">
        <span>{t('partnerCommissions.collect.kind')}</span>
        <select name="kind" value={kind} onChange={(e) => setKind(e.target.value as CollectionType)}>
          {kinds.map((k) => (
            <option key={k} value={k}>
              {t(`partners.collections.${k}`)}
            </option>
          ))}
        </select>
      </label>
      <AmountField name="amount" label={t('partnerCommissions.collect.amount')} value={amount} onChange={setAmount} required />
      {inCash && (
        <>
          <CashSource
            label={t('partnerCommissions.collect.into')}
            currency={c.currency}
            locations={cash.data?.locations ?? []}
            movements={cash.data?.receipts ?? []}
            value={source}
            onChange={setSource}
          />
          {source.locationId && (
            <>
              <div className="field">
                <span>{t('treasury.record.proof')}</span>
                <FileDrop file={file} onChange={setFile} />
              </div>
              {!file && (
                <label className="field">
                  <span>{t('treasury.record.exception')}</span>
                  <input name="exceptionReason" value={exception} maxLength={500} onChange={(e) => setException(e.target.value)} />
                </label>
              )}
            </>
          )}
        </>
      )}
      {inGrants && (
        <>
          <p className="muted">{t('grants.fromCommission')}</p>
          <AmountField name="grantNominalValue" label={t('grants.fields.nominal')} value={nominal} onChange={setNominal} />
          <label className="field">
            <span>{t('grants.fields.validUntil')}</span>
            <input name="grantValidUntil" type="date" min={on} value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
          </label>
        </>
      )}
      {/* A receipt already entered has its own day. */}
      {!(inCash && source.movementId) && (
        <label className="field">
          <span>{t('partnerCommissions.collect.date')}</span>
          <input name="receivedOn" type="date" required max={todayIso()} value={on} onChange={(e) => setOn(e.target.value)} />
        </label>
      )}
      <label className="field">
        <span>{t('partnerCommissions.collect.note')}</span>
        <input name="note" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}

const openReasons: ClaimReason[] = ['PartnerRejected', 'PartnerDisputed']

function ClaimDialog({ c, onClose }: { c: CommissionDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const open = useOpenClaim(c.id)
  const [reason, setReason] = useState<ClaimReason>('PartnerRejected')
  const [details, setDetails] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  return (
    <Dialog
      open
      title={t('partnerCommissions.claims.openAction')}
      submitLabel={t('common.save')}
      subtitle={t('partnerCommissions.claims.hint')}
      submitting={open.isPending}
      problem={problem}
      onSubmit={() => {
        const form = new FormData()
        form.append('reason', reason)
        form.append('details', details.trim())
        if (file) form.append('file', file)
        open.mutate(form, {
          onSuccess: onClose,
          onError: (e) => setProblem(commissionProblem(e, t, { file: t('partnerCommissions.errors.file') })),
        })
      }}
      onClose={onClose}
    >
      <fieldset className="field">
        <legend>{t('partnerCommissions.claims.reason')}</legend>
        <div className="checks">
          {openReasons.map((r) => (
            <label key={r}>
              <input type="radio" name="reason" checked={reason === r} onChange={() => setReason(r)} />
              {t(`partnerCommissions.claims.reasons.${r}`)}
            </label>
          ))}
        </div>
      </fieldset>
      <label className="field">
        <span>{t('partnerCommissions.claims.details')}</span>
        <textarea name="details" required rows={3} maxLength={2000} value={details} onChange={(e) => setDetails(e.target.value)} />
      </label>
      <div className="field">
        <span>{t('partnerCommissions.claims.file')}</span>
        <FileDrop file={file} onChange={setFile} />
      </div>
    </Dialog>
  )
}

const decisions: ClaimDecision[] = ['Restored', 'LossApproved']

function DecideDialog({ c, claim, onClose }: { c: CommissionDetail; claim: ClaimRow; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const decide = useDecideClaim(c.id)
  const [decision, setDecision] = useState<ClaimDecision>('Restored')
  const [loss, setLoss] = useState(String(c.outstanding))
  const [recover, setRecover] = useState(false)
  const [back, setBack] = useState('')
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)

  const value = decision === 'LossApproved' ? parseAmount(loss) : null
  const recovering = decision === 'LossApproved' && recover
  const backValue = recovering ? parseAmount(back) : null

  const submit = () => {
    decide.mutate(
      { claimId: claim.id, decision, approvedLoss: value, recoverFromAgent: backValue, note: note.trim() },
      {
        onSuccess: onClose,
        onError: (e) => setProblem(commissionProblem(e, t, { approvedLoss: t('partnerCommissions.errors.loss'), recoverFromAgent: t('partnerCommissions.errors.recovery') })),
      },
    )
  }

  return (
    <Dialog
      open
      title={t('partnerCommissions.claims.decide')}
      submitLabel={t('common.save')}
      subtitle={claim.details}
      submitting={decide.isPending}
      check={() => ({
        approvedLoss: decision === 'LossApproved' && (value === null || value > c.outstanding) && t('partnerCommissions.errors.loss'),
        recoverFromAgent: recovering && (backValue === null || (value !== null && backValue > value)) && t('partnerCommissions.errors.recovery'),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <fieldset className="field">
        <legend>{t('partnerCommissions.claims.decision')}</legend>
        <div className="checks">
          {decisions.map((d) => (
            <label key={d}>
              <input type="radio" name="decision" checked={decision === d} onChange={() => setDecision(d)} />
              {t(`partnerCommissions.claims.decisions.${d}`)}
            </label>
          ))}
        </div>
      </fieldset>
      {decision === 'LossApproved' && (
        <>
          <AmountField name="approvedLoss" label={t('partnerCommissions.claims.loss')} value={loss} onChange={setLoss} required />
          <p className="muted">
            {t('partnerCommissions.collect.outstanding')}: <bdi>{formatMoney({ amount: c.outstanding, currency: c.currency }, i18n.language)}</bdi>
          </p>
          {c.outstanding === 0 && c.collectedTotal > 0 && (
            <p className="notice" role="status">
              {t('partnerCommissions.claims.collectedHint')}
            </p>
          )}
          {c.agent && (
            <fieldset className="field">
              <legend>{t('partnerCommissions.claims.recovery')}</legend>
              <div className="checks">
                <label>
                  <input
                    type="checkbox"
                    name="recover"
                    checked={recover}
                    onChange={(e) => {
                      setRecover(e.target.checked)
                      setBack(loss)
                    }}
                  />
                  <span>
                    {t('partnerCommissions.claims.recover')} <bdi>{c.agent}</bdi>
                  </span>
                </label>
              </div>
            </fieldset>
          )}
          {recovering && (
            <>
              <AmountField name="recoverFromAgent" label={t('partnerCommissions.claims.recoverAmount')} value={back} onChange={setBack} required />
              <p className="muted">{t('partnerCommissions.claims.recoverHint')}</p>
            </>
          )}
        </>
      )}
      <label className="field">
        <span>{t('partnerCommissions.claims.decisionNote')}</span>
        <textarea name="note" required rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </Dialog>
  )
}
