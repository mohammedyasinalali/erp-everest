import { Link, useLocation, useParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { usePortalStudent } from '../../applications/api'
import type { PortalStudentProfile } from '../../applications/types'
import AppliedNotice from '../../applications/AppliedNotice'
import { StudentPapersCard } from '../../applications/PapersChecklist'
import { StudentApplicationsCard, StudentHead, StudentInfoCard } from '../../applications/StudentFile'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import NotFoundPage from '../NotFoundPage'

export default function PortalStudentPage() {
  const { id = '' } = useParams()
  const student = usePortalStudent(id)
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(data) => <Profile student={data} />}</QueryState>
}

function Profile({ student: s }: { student: PortalStudentProfile }) {
  const { t } = useTranslation()
  const { state } = useLocation()
  const base = `/portal/students/${s.id}`

  return (
    <>
      <nav className="crumbs" aria-label={t('common.breadcrumb')}>
        <Link to="/portal/students">{t('portal.nav.students')}</Link>
        <span aria-hidden="true">›</span>
        <span>{s.fullName}</span>
      </nav>
      <StudentHead
        student={s}
        base={base}
        actions={
          <Link to={`${base}/register`} className="btn primary">
            {s.applications.length === 0 ? t('applications.register.continue') : `+ ${t('applications.new.title')}`}
          </Link>
        }
      />
      <AppliedNotice state={state} />
      <StudentInfoCard portal student={s} />
      <StudentApplicationsCard student={s} linkTo={(a) => `/portal/applications/${a.id}`} />
      <StudentPapersCard student={s} base={base} />
    </>
  )
}
