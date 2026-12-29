import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import { fileUrl } from '../agents/api'
import { useAuth } from '../auth/context'
import { mayWorkOnStudentFile } from '../auth/types'
import ContactButtons from '../components/ContactButtons'
import { PICTURE_TYPES } from '../lib/files'
import { formatDate } from '../lib/format'
import { EditStudentDialog } from './StudentDetails'
import { countryName } from './text'
import type { ApplicationFileKind, ApplicationRow, RegisteredStudent } from './types'
import { StagePill } from './ui'
import { usePaperUpload } from './usePaperUpload'

/*
 * A student's file as staff and agents see it: who they are, their details, and what came of their applications.
 * The papers themselves are in PapersChecklist.
 */

/** The last picture uploaded as the student's photo; another one takes its place here and the old one stays on file. */
function StudentPhoto({ student: s, base }: { student: RegisteredStudent; base: string }) {
  const { t } = useTranslation()
  const mayAdd = mayWorkOnStudentFile(useAuth().state.user)
  const { accept, send, error, pending } = usePaperUpload(base, 'Photo')
  const photo = s.files.filter((f) => f.kind === 'Photo' && PICTURE_TYPES.split(',').includes(f.file.contentType)).at(-1)
  // A picture that doesn't open (gone from storage, say) shows the initial, not its description in large type.
  const [broken, setBroken] = useState<string | null>(null)
  const shown = photo && photo.file.id !== broken ? photo : undefined

  return (
    <div className="student-photo">
      {shown ? (
        <a href={fileUrl(shown.file.id)} target="_blank" rel="noreferrer">
          <img
            src={fileUrl(shown.file.id)}
            alt={t('applications.photo.of', { name: s.fullName })}
            onError={() => setBroken(shown.file.id)}
          />
        </a>
      ) : (
        <span className="no-photo" aria-hidden="true">
          {s.fullName.trim().charAt(0)}
        </span>
      )}
      {mayAdd && (
        <label className="link-btn paper-pick">
          {pending ? t('applications.papersList.uploading') : t(photo ? 'applications.photo.change' : 'applications.photo.add')}
          <input
            type="file"
            className="sr-only"
            accept={accept}
            disabled={pending}
            onChange={(e) => {
              send(e.target.files?.[0])
              // The same file can be picked again after an error.
              e.target.value = ''
            }}
          />
        </label>
      )}
      {error && (
        <small className="paper-error" role="alert">
          {error}
        </small>
      )}
    </div>
  )
}

const closed = (a: ApplicationRow) => a.stage === 'Rejected' || a.stage === 'Cancelled'
const letterOf = (a: ApplicationRow, kind: ApplicationFileKind) => a.letters?.filter((l) => l.kind === kind).at(-1)

/** The first thing asked about a student: did an acceptance come out? */
function AcceptancePill({ applications }: { applications: ApplicationRow[] }) {
  const { t } = useTranslation()
  if (applications.length === 0) return null
  const out = (kind: ApplicationFileKind) => applications.filter((a) => !closed(a) && letterOf(a, kind)).map((a) => a.university.name)
  const final = out('FinalAcceptance')
  const preliminary = out('PreliminaryAcceptance')
  if (final.length > 0) return <span className="pill ok">{t('applications.acceptance.final', { university: final.join('، ') })}</span>
  if (preliminary.length > 0)
    return <span className="pill info">{t('applications.acceptance.preliminary', { university: preliminary.join('، ') })}</span>
  return <span className="pill muted">{t('applications.acceptance.none')}</span>
}

export function StudentHead({
  student: s,
  base,
  tags,
  about,
  actions,
}: {
  student: RegisteredStudent
  base: string
  /** Beside the code, and the line under it. */
  tags?: ReactNode
  about?: ReactNode
  actions: ReactNode
}) {
  return (
    <div className="page-head student-head">
      <StudentPhoto student={s} base={base} />
      <div>
        <h1>{s.fullName}</h1>
        <div className="student-tags">
          <span className="muted" dir="ltr">
            {s.code}
          </span>
          {tags}
          <AcceptancePill applications={s.applications} />
        </div>
        {about && <p>{about}</p>}
      </div>
      <div className="actions">{actions}</div>
    </div>
  )
}

/** Everything written about the student, empty or not, and the way to correct it. */
export function StudentInfoCard({ student: s, portal = false }: { student: RegisteredStudent; portal?: boolean }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const [editing, setEditing] = useState(false)
  // An agent corrects their own student; among staff, seeing a student isn't changing their file.
  const mayEdit = portal || !!s.canEdit
  const { degree, gender, fatherName, motherName } = s.applicant
  const ltr = (value: string | null) => value && <bdi dir="ltr">{value}</bdi>
  const facts: [label: string, value: ReactNode][] = [
    [t('students.form.firstName'), s.firstName],
    [t('students.form.lastName'), s.lastName],
    [t('students.form.degree'), degree && t(`programs.degrees.${degree}`)],
    [t('students.form.passport'), ltr(s.passportNumber)],
    [t('applications.passportCountry'), countryName(s.passportCountry, lang)],
    [t('students.form.nationality'), s.nationality],
    [t('applications.birthDate'), s.birthDate && formatDate(s.birthDate, lang, { withYear: true })],
    [t('students.form.gender'), gender && t(`students.form.genders.${gender}`)],
    [
      t('students.form.phone'),
      s.phone && (
        <span className="phone-line">
          {ltr(s.phone)}
          <ContactButtons phone={s.phone} name={s.fullName} />
        </span>
      ),
    ],
    [t('applications.info.email'), ltr(s.email)],
    [t('students.form.fatherName'), fatherName],
    [t('students.form.motherName'), motherName],
  ]

  return (
    <section className="card" aria-labelledby="student-info">
      <div className="pane-head">
        <h2 id="student-info">{t('applications.info.title')}</h2>
        {mayEdit && (
          <button type="button" className="btn sm" onClick={() => setEditing(true)}>
            {t('applications.info.edit')}
          </button>
        )}
      </div>
      <dl className="app-facts student-facts">
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{label}</dt>
            <dd>{value || <span className="muted">—</span>}</dd>
          </div>
        ))}
      </dl>
      {mayEdit && <EditStudentDialog portal={portal} open={editing} student={s} onClose={() => setEditing(false)} />}
    </section>
  )
}

/** Each application with where it stands, what is asked for, and the acceptance letters that came out. */
export function StudentApplicationsCard({ student: s, linkTo }: { student: RegisteredStudent; linkTo: (row: ApplicationRow) => string }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  return (
    <section className="card" aria-labelledby="student-applications">
      <h2 id="student-applications">{t('applications.info.applied')}</h2>
      {s.applications.length === 0 ? (
        <p className="empty">{t('applications.noneForStudent')}</p>
      ) : (
        <ul className="applied-list">
          {s.applications.map((a) => (
            <li key={a.id}>
              <div className="applied-head">
                <div>
                  <b>{a.university.name}</b>{' '}
                  <small className="muted" dir="ltr">
                    {a.code}
                  </small>
                  <small className="sub">
                    {a.program.name} · {t(`programs.degrees.${a.degree}`)} ·{' '}
                    {t('applications.intake', { term: t(`applications.terms.${a.intakeTerm}`), year: a.intakeYear })}
                  </small>
                </div>
                <div className="applied-stage">
                  <StagePill stage={a.stage} />
                  <small className="muted">{formatDate(a.stageChangedAt, lang, { withYear: true })}</small>
                </div>
                <Link
                  to={linkTo(a)}
                  className="btn sm"
                  aria-label={t('applications.info.openNamed', { code: a.code, university: a.university.name })}
                >
                  {t('applications.info.open')}
                </Link>
              </div>
              {(a.stage === 'MissingPapers' || a.stage === 'Rejected') && a.stageNote && <p className="note">{a.stageNote}</p>}
              <dl className="applied-letters">
                {(['PreliminaryAcceptance', 'FinalAcceptance'] as const).map((kind) => {
                  const letter = letterOf(a, kind)
                  if (!letter && closed(a)) return null
                  return (
                    <div key={kind}>
                      <dt>{t(`applications.fileKinds.${kind}`)}</dt>
                      <dd>
                        {letter ? (
                          <>
                            <a href={fileUrl(letter.file.id)} target="_blank" rel="noreferrer">
                              {t('applications.acceptance.letter')}
                            </a>{' '}
                            <small className="muted">{formatDate(letter.uploadedAt, lang, { withYear: true })}</small>
                          </>
                        ) : (
                          <span className="muted">{t('applications.acceptance.notYet')}</span>
                        )}
                      </dd>
                    </div>
                  )
                })}
                {a.offerExpiresOn && !closed(a) && (
                  <div>
                    <dt>{t('applications.offerExpires')}</dt>
                    <dd>{formatDate(a.offerExpiresOn, lang, { withYear: true })}</dd>
                  </div>
                )}
              </dl>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
