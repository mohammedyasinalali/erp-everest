import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { usePortalStudent } from '../../applications/api'
import type { PortalStudentProfile } from '../../applications/types'
import { countryName } from '../../applications/text'
import { ApplicationsTable, NewApplicationDialog, StudentFilesCard } from '../../applications/ui'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'
import NotFoundPage from '../NotFoundPage'
import PortalStudentFormDialog from './PortalStudentFormDialog'

export default function PortalStudentPage() {
  const { id = '' } = useParams()
  const student = usePortalStudent(id)
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(data) => <Profile student={data} />}</QueryState>
}

function Profile({ student: s }: { student: PortalStudentProfile }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const navigate = useNavigate()
  const [editing, setEditing] = useState(false)
  const [applying, setApplying] = useState(false)

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/portal/students">{t('portal.nav.students')}</Link>
        <span aria-hidden="true">›</span>
        <span>{s.fullName}</span>
      </nav>
      <div className="page-head">
        <div>
          <h1 style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
            {s.fullName}
            <small className="muted" dir="ltr" style={{ fontSize: 14 }}>
              {s.code}
            </small>
          </h1>
          <p style={{ display: 'flex', gap: '4px 18px', flexWrap: 'wrap', fontSize: 14 }}>
            {s.passportNumber && (
              <span>
                {t('students.passport')}: <span dir="ltr">{s.passportNumber}</span>
                {s.passportCountry && <> ({countryName(s.passportCountry, lang)})</>}
              </span>
            )}
            {s.nationality && <span>{s.nationality}</span>}
            {s.birthDate && (
              <span>
                {t('applications.birthDate')}: {formatDate(s.birthDate, lang, { withYear: true })}
              </span>
            )}
            {s.phone && <span dir="ltr">{s.phone}</span>}
          </p>
        </div>
        <div className="actions">
          <button type="button" className="btn" onClick={() => setEditing(true)}>
            {t('common.edit')}
          </button>
          <button type="button" className="btn primary" onClick={() => setApplying(true)}>
            + {t('applications.new.title')}
          </button>
        </div>
      </div>

      <section className="card" aria-labelledby="portal-student-applications">
        <h2 id="portal-student-applications">{t('applications.title')}</h2>
        {s.applications.length === 0 ? (
          <p className="empty">{t('portal.students.applyHint')}</p>
        ) : (
          <ApplicationsTable rows={s.applications} showStudent={false} linkTo={(a) => `/portal/applications/${a.id}`} />
        )}
      </section>

      <StudentFilesCard files={s.files} base={`/portal/students/${s.id}`} />

      <PortalStudentFormDialog open={editing} student={s} onClose={() => setEditing(false)} onSaved={() => setEditing(false)} />
      <NewApplicationDialog
        open={applying}
        base={`/portal/students/${s.id}`}
        allowFee={false}
        onClose={() => setApplying(false)}
        onCreated={(created) => {
          setApplying(false)
          void navigate(`/portal/applications/${created.application.id}`)
        }}
      />
    </>
  )
}
