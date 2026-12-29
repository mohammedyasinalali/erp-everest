import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useProgramSearch } from '../../applications/api'
import { passportTooShort } from '../../applications/studentForm'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import Dialog from '../../components/Dialog'
import Form, { type FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate, formatMoney, parseAmount, type Currency } from '../../lib/format'
import {
  useAddNote,
  useConvert,
  useDecideOffer,
  useLead,
  useMarkLost,
  useProgramPrice,
  useReopen,
  useSaveOffer,
  useSetFloor,
  useUpdateLead,
} from '../../sales/api'
import { leadProblem, leadRefusal } from '../../sales/text'
import { leadPill, offerPill, type LeadDetail } from '../../sales/types'
import { useStudent } from '../../students/api'
import NotFoundPage from '../NotFoundPage'
import LeadFormDialog from './LeadFormDialog'

type DialogName = 'edit' | 'convert' | 'lost' | 'offer' | 'reject' | null

function formatDateTime(iso: string, lang: string): string {
  return new Intl.DateTimeFormat(lang, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  )
}

export default function LeadPage() {
  const { id = '' } = useParams()
  const query = useLead(id)
  if (query.error instanceof ApiError && query.error.status === 404) return <NotFoundPage />
  return <QueryState query={query}>{(lead) => <Lead lead={lead} />}</QueryState>
}

function Lead({ lead }: { lead: LeadDetail }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [dialog, setDialog] = useState<DialogName>(null)
  const update = useUpdateLead(lead.id)
  const reopen = useReopen(lead.id)
  const decide = useDecideOffer(lead.id)
  const open = lead.status !== 'Converted' && lead.status !== 'Lost'
  const close = () => setDialog(null)
  const offer = lead.offer
  const money = (amount: number) => <bdi>{formatMoney({ amount, currency: offer!.currency }, lang)}</bdi>

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/sales">{t('sales.title')}</Link>
        <span aria-hidden="true">›</span>
        <span dir="auto">{lead.fullName}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
            <span dir="auto">{lead.fullName}</span>
            <span className={`pill ${leadPill[lead.status]}`}>{t(`sales.status.${lead.status}`)}</span>
          </h1>
          <p>
            <bdi dir="ltr">{lead.phone}</bdi> · {lead.consultant.name}
          </p>
        </div>
        <div className="actions">
          {open && (
            <>
              <button type="button" className="btn" onClick={() => setDialog('edit')}>
                {t('common.edit')}
              </button>
              <button type="button" className="btn" onClick={() => setDialog('lost')}>
                {t('sales.lost.action')}
              </button>
              <button type="button" className="btn primary" onClick={() => setDialog('convert')}>
                {t('sales.convert.action')}
              </button>
            </>
          )}
          {lead.status === 'Lost' && (
            <button type="button" className="btn" disabled={reopen.isPending} onClick={() => reopen.mutate(undefined)}>
              {t('sales.reopen')}
            </button>
          )}
        </div>
      </div>

      {/* A student who was already registered with someone else shows by code only. */}
      {lead.studentCode && (
        <p className="notice" role="status">
          {t('sales.convertedTo')}{' '}
          {lead.student && (
            <Link to={`/students/${lead.student.id}`} dir="auto">
              {lead.student.name}
            </Link>
          )}{' '}
          <small className="muted" dir="ltr">
            {lead.studentCode}
          </small>
          {lead.convertedAt && <small className="muted"> · {formatDate(lead.convertedAt, lang, { withYear: true })}</small>}
        </p>
      )}

      <section className="card" aria-label={t('sales.details')}>
        <h2>{t('sales.details')}</h2>
        <dl className="app-facts">
          <Fact label={t('sales.fields.source')}>
            {t(`sales.source.${lead.source}`)}
            {lead.broadcastRef && (
              <small className="muted" dir="ltr">
                {' '}
                · {lead.broadcastRef}
              </small>
            )}
            {!lead.isAttributed && (
              <div>
                <small className="muted">{t('sales.unattributed')}</small>
              </div>
            )}
          </Fact>
          {lead.referrerName && (
            <Fact label={t('sales.fields.referrer')}>
              {lead.referrerStudent ? <Link to={`/students/${lead.referrerStudent.id}`}>{lead.referrerName}</Link> : lead.referrerName}
            </Fact>
          )}
          <Fact label={t('sales.fields.interest')}>{lead.interest ?? '—'}</Fact>
          <Fact label={t('sales.fields.followUpOn')}>{lead.followUpOn ? formatDate(lead.followUpOn, lang, { withYear: true }) : '—'}</Fact>
          <Fact label={t('sales.fields.createdAt')}>
            {formatDateTime(lead.createdAt, lang)}
            {lead.createdBy && <small className="muted"> · {lead.createdBy}</small>}
          </Fact>
          {lead.lostReason && <Fact label={t('sales.fields.lostReason')}>{lead.lostReason}</Fact>}
        </dl>
      </section>

      <section className="card" aria-label={t('sales.offer.title')}>
        <h2>{t('sales.offer.title')}</h2>
        {!offer ? (
          <p className="empty">{t('sales.offer.none')}</p>
        ) : (
          <>
            <dl className="app-facts">
              <Fact label={t('sales.offer.program')}>
                <span dir="auto">
                  {offer.universityName} · {offer.programName}
                </span>
              </Fact>
              <Fact label={t('sales.offer.status.label')}>
                <span className={`pill ${offerPill[offer.status]}`}>{t(`sales.offer.status.${offer.status}`)}</span>
                {offer.decidedBy && (
                  <div>
                    <small className="muted">
                      {offer.decidedBy}
                      {offer.decisionNote && ` · ${offer.decisionNote}`}
                    </small>
                  </div>
                )}
              </Fact>
              <Fact label={t('sales.offer.base')}>{money(offer.basePrice)}</Fact>
              <Fact label={t('sales.offer.minimum')}>{money(offer.minimumPrice)}</Fact>
              <Fact label={t('sales.offer.first')}>
                {money(offer.firstPrice)} <small className="muted">· {formatDate(offer.firstOfferedAt, lang)}</small>
              </Fact>
              <Fact label={t('sales.offer.final')}>
                <b>{money(offer.finalPrice)}</b>
                {offer.discount > 0 && <small className="muted"> · {t('sales.offer.discount', { amount: formatMoney({ amount: offer.discount, currency: offer.currency }, lang) })}</small>}
              </Fact>
              {offer.cashback > 0 && <Fact label={t('sales.offer.cashback')}>{money(offer.cashback)}</Fact>}
              {offer.validUntil && <Fact label={t('sales.offer.validUntil')}>{formatDate(offer.validUntil, lang, { withYear: true })}</Fact>}
              {offer.exception && <Fact label={t('sales.offer.exception')}>{offer.exception}</Fact>}
              <Fact label={t('sales.offer.offeredBy')}>
                {offer.offeredBy} <small className="muted">· {formatDateTime(offer.offeredAt, lang)}</small>
              </Fact>
            </dl>
            {offer.status === 'PendingApproval' && (
              <p className="notice" role="status">
                {t('sales.offer.pendingWhy')}
              </p>
            )}
            {offer.expired && offer.validUntil && (
              <p className="notice" role="status">
                {t('sales.offer.expired', { date: formatDate(offer.validUntil, lang, { withYear: true }) })}
              </p>
            )}
          </>
        )}
        {decide.isError && (
          <p className="notice" role="alert">
            {leadRefusal(decide.error, t)}
          </p>
        )}
        <div className="actions">
          {lead.status !== 'Lost' && (
            <button type="button" className="btn" onClick={() => setDialog('offer')}>
              {offer ? t('sales.offer.revise') : t('sales.offer.make')}
            </button>
          )}
          {lead.canApproveOffer && (
            <>
              <button type="button" className="btn" onClick={() => setDialog('reject')}>
                {t('sales.offer.reject')}
              </button>
              {/* An offer past its date is made again first: what would be approved is no longer what the customer holds. */}
              {!offer?.expired && (
                <button type="button" className="btn primary" disabled={decide.isPending} onClick={() => decide.mutate({ approve: true, note: null })}>
                  {t('sales.offer.approve')}
                </button>
              )}
            </>
          )}
        </div>
      </section>

      <Notes lead={lead} />

      <LeadFormDialog
        open={dialog === 'edit'}
        lead={lead}
        canReassign={lead.canReassign}
        saving={update.isPending}
        onClose={close}
        onSave={(body, onError) => update.mutate(body, { onSuccess: close, onError })}
      />
      <ConvertDialog lead={lead} open={dialog === 'convert'} onClose={close} />
      <LostDialog lead={lead} open={dialog === 'lost'} onClose={close} />
      <OfferDialog lead={lead} open={dialog === 'offer'} onClose={close} />
      <RejectDialog lead={lead} open={dialog === 'reject'} onClose={close} />
    </>
  )
}

function Notes({ lead }: { lead: LeadDetail }) {
  const { t, i18n } = useTranslation()
  const add = useAddNote(lead.id)
  const [text, setText] = useState('')
  const [next, setNext] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const open = lead.status !== 'Converted' && lead.status !== 'Lost'

  return (
    <section className="card" aria-label={t('sales.notes.title')}>
      <h2>{t('sales.notes.title')}</h2>
      {open && (
        <Form
          problem={problem}
          onSubmit={() =>
            add.mutate(
              { text: text.trim(), nextFollowUpOn: next || null },
              {
                onSuccess: () => {
                  setText('')
                  setNext('')
                },
                onError: (e) => setProblem(leadProblem(e, t)),
              },
            )
          }
        >
          <label className="field">
            <span>{t('sales.notes.text')}</span>
            <textarea name="text" required rows={2} value={text} onChange={(e) => setText(e.target.value)} maxLength={2000} />
          </label>
          <label className="field">
            <span>{t('sales.notes.next')}</span>
            <input name="nextFollowUpOn" type="date" value={next} onChange={(e) => setNext(e.target.value)} />
          </label>
          <div className="actions">
            <button type="submit" className="btn sm primary" disabled={add.isPending}>
              {t('sales.notes.add')}
            </button>
          </div>
        </Form>
      )}
      {lead.notes.length === 0 ? (
        <p className="empty">{t('sales.notes.none')}</p>
      ) : (
        <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: 12 }}>
          {lead.notes.map((n) => (
            <li key={n.id}>
              <div dir="auto">{n.text}</div>
              <small className="muted">
                {n.by} · {formatDateTime(n.at, i18n.language)}
              </small>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function ConvertDialog({ lead, open, onClose }: { lead: LeadDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const convert = useConvert(lead.id)
  const [passport, setPassport] = useState('')
  const [country, setCountry] = useState('SY')
  const [nationality, setNationality] = useState('')
  const [birthDate, setBirthDate] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setPassport('')
      setCountry('SY')
      setNationality('')
      setBirthDate('')
      setProblem(null)
    }
  }

  return (
    <Dialog
      open={open}
      title={t('sales.convert.title')}
      subtitle={t('sales.convert.subtitle', { name: lead.fullName })}
      submitLabel={t('sales.convert.submit')}
      submitting={convert.isPending}
      check={() => ({
        passportNumber: passportTooShort(passport) && t('students.form.errors.passportNumber'),
        passportCountry: !/^[a-z]{2}$/i.test(country.trim()) && t('sales.errors.country'),
      })}
      problem={problem}
      onClose={onClose}
      onSubmit={() =>
        convert.mutate(
          { passportNumber: passport.trim(), passportCountry: country.trim().toUpperCase(), nationality: nationality.trim() || null, birthDate: birthDate || null },
          { onSuccess: onClose, onError: (e) => setProblem(leadProblem(e, t)) },
        )
      }
    >
      <label className="field">
        <span>{t('sales.convert.passport')}</span>
        <input name="passportNumber" required dir="ltr" value={passport} onChange={(e) => setPassport(e.target.value)} maxLength={50} />
      </label>
      <label className="field">
        <span>{t('sales.convert.country')}</span>
        <input name="passportCountry" required dir="ltr" value={country} onChange={(e) => setCountry(e.target.value)} maxLength={2} style={{ width: 80 }} />
      </label>
      <label className="field">
        <span>{t('sales.convert.nationality')}</span>
        <input name="nationality" value={nationality} onChange={(e) => setNationality(e.target.value)} maxLength={100} />
      </label>
      <label className="field">
        <span>{t('sales.convert.birthDate')}</span>
        <input name="birthDate" type="date" value={birthDate} onChange={(e) => setBirthDate(e.target.value)} />
      </label>
      <p className="muted" style={{ fontSize: 13, margin: 0 }}>
        {t('sales.convert.hint')}
      </p>
    </Dialog>
  )
}

function LostDialog({ lead, open, onClose }: { lead: LeadDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const lost = useMarkLost(lead.id)
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setReason('')
      setProblem(null)
    }
  }
  return (
    <Dialog
      open={open}
      title={t('sales.lost.title')}
      submitLabel={t('sales.lost.submit')}
      submitting={lost.isPending}
      danger
      problem={problem}
      onClose={onClose}
      onSubmit={() => lost.mutate(reason.trim(), { onSuccess: onClose, onError: (e) => setProblem(leadProblem(e, t)) })}
    >
      <label className="field">
        <span>{t('sales.fields.lostReason')}</span>
        <input name="reason" required value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
      </label>
    </Dialog>
  )
}

function RejectDialog({ lead, open, onClose }: { lead: LeadDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const decide = useDecideOffer(lead.id)
  const [note, setNote] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setNote('')
      setProblem(null)
    }
  }
  return (
    <Dialog
      open={open}
      title={t('sales.offer.rejectTitle')}
      submitLabel={t('sales.offer.reject')}
      submitting={decide.isPending}
      danger
      problem={problem}
      onClose={onClose}
      onSubmit={() => decide.mutate({ approve: false, note: note.trim() }, { onSuccess: onClose, onError: (e) => setProblem(leadProblem(e, t)) })}
    >
      <label className="field">
        <span>{t('sales.offer.rejectNote')}</span>
        <input name="note" required value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />
      </label>
    </Dialog>
  )
}

/** A price offer: base and minimum come from the program; going below, cashback or an exception wait for approval. */
function OfferDialog({ lead, open, onClose }: { lead: LeadDetail; open: boolean; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const save = useSaveOffer(lead.id)
  const [programId, setProgramId] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  const [price, setPrice] = useState('')
  const [cashback, setCashback] = useState('')
  const [validUntil, setValidUntil] = useState('')
  const [exception, setException] = useState('')
  const [applicationId, setApplicationId] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(false)
  const programs = useProgramSearch(search, open && search.trim().length > 1)
  const priceInfo = useProgramPrice(open ? programId : null)
  const student = useStudent(lead.student?.id ?? '')
  const p = priceInfo.data

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      const o = lead.offer
      setProgramId(o?.programId ?? null)
      setSearch('')
      setPrice(o ? String(o.finalPrice) : '')
      setCashback(o && o.cashback > 0 ? String(o.cashback) : '')
      setValidUntil(o?.validUntil ?? '')
      setException(o?.exception ?? '')
      setApplicationId(o?.applicationId ?? '')
      setProblem(null)
    }
  }

  const amount = parseAmount(price)
  const back = cashback.trim() ? parseAmount(cashback) : 0
  const otherCurrency = !!p && !!lead.offer && p.currency !== lead.offer.currency
  const needsApproval = !!p && amount !== null && (amount < p.minimumPrice || (back ?? 0) > 0 || !!exception.trim())

  return (
    <Dialog
      open={open}
      title={lead.offer ? t('sales.offer.revise') : t('sales.offer.make')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      check={() => ({
        programId: otherCurrency && t('sales.errors.program'),
        price: amount === null ? t('form.amount') : !!p && amount > p.basePrice && t('sales.errors.price'),
        cashback: back === null ? t('form.amount') : amount !== null && back >= amount && t('sales.errors.cashback'),
      })}
      problem={problem}
      onClose={onClose}
      onSubmit={() => {
        if (!programId || amount === null || back === null) return
        save.mutate(
          { programId, price: amount, cashback: back, validUntil: validUntil || null, exception: exception.trim() || null, applicationId: applicationId || null },
          { onSuccess: onClose, onError: (e) => setProblem(leadProblem(e, t)) },
        )
      }}
    >
      <div className="field">
        <span>{t('sales.offer.program')}</span>
        <input type="search" placeholder={t('applications.new.searchHint')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <select
          name="programId"
          required
          value={programId ?? ''}
          onChange={(e) => setProgramId(e.target.value || null)}
          aria-label={t('sales.offer.program')}
        >
          <option value={lead.offer?.programId ?? ''}>{lead.offer?.programName ? `${lead.offer.universityName} · ${lead.offer.programName}` : '—'}</option>
          {(programs.data?.items ?? [])
            .filter((x) => x.id !== lead.offer?.programId)
            .slice(0, 20)
            .map((x) => (
              <option key={x.id} value={x.id}>
                {x.university} · {x.name}
              </option>
            ))}
        </select>
      </div>
      {p && (
        <p className="muted" style={{ fontSize: 13, margin: '0 0 10px' }}>
          {t('sales.offer.limits', {
            base: formatMoney({ amount: p.basePrice, currency: p.currency }, lang),
            minimum: formatMoney({ amount: p.minimumPrice, currency: p.currency }, lang),
          })}
        </p>
      )}
      {p && can(state.user, 'offers.approve') && <FloorField programId={p.programId} current={p.salesFloor} currency={p.currency} />}
      <label className="field">
        <span>
          {t('sales.offer.final')} {p && <small className="muted">({p.currency})</small>}
        </span>
        <input name="price" required inputMode="decimal" dir="ltr" value={price} onChange={(e) => setPrice(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('sales.offer.cashback')}</span>
        <input name="cashback" inputMode="decimal" dir="ltr" value={cashback} onChange={(e) => setCashback(e.target.value)} placeholder="0" />
      </label>
      <label className="field">
        <span>{t('sales.offer.validUntil')}</span>
        <input name="validUntil" type="date" value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('sales.offer.exception')}</span>
        <input name="exception" value={exception} onChange={(e) => setException(e.target.value)} maxLength={1000} />
      </label>
      {lead.student && (student.data?.applications.length ?? 0) > 0 && (
        <label className="field">
          <span>{t('sales.offer.application')}</span>
          <select name="applicationId" value={applicationId} onChange={(e) => setApplicationId(e.target.value)}>
            <option value="">—</option>
            {student.data!.applications.map((a) => (
              <option key={a.id} value={a.id}>
                {a.code} · {a.university.name} · {a.program.name}
              </option>
            ))}
          </select>
        </label>
      )}
      {needsApproval && (
        <p className="notice" role="status">
          {t('sales.offer.willWait')}
        </p>
      )}
    </Dialog>
  )
}

/** The sales manager sets the program's minimum price right where it matters. */
function FloorField({ programId, current, currency }: { programId: string; current: number | null; currency: Currency }) {
  const { t } = useTranslation()
  const set = useSetFloor(programId)
  const [value, setValue] = useState(current === null ? '' : String(current))
  const [wrong, setWrong] = useState(false)

  function save() {
    const floor = parseAmount(value)
    const invalid = !!value.trim() && floor === null
    setWrong(invalid)
    if (!invalid) set.mutate(floor)
  }

  return (
    <div className="field">
      <span>
        {t('sales.offer.floor')} <small className="muted">({currency})</small>
      </span>
      <div style={{ display: 'flex', gap: 8 }}>
        <input inputMode="decimal" dir="ltr" value={value} onChange={(e) => setValue(e.target.value)} aria-label={t('sales.offer.floor')} name="minimumPrice" />
        <button
          type="button"
          className="btn sm"
          disabled={set.isPending}
          onClick={save}
        >
          {t('sales.offer.setFloor')}
        </button>
      </div>
      {(wrong || set.isError) && <small className="danger-text">{t('sales.errors.floor')}</small>}
    </div>
  )
}
