import { useParams } from 'react-router'
import { usePortalStudent } from '../../applications/api'
import RegisterStudent from '../../applications/RegisterStudent'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import NotFoundPage from '../NotFoundPage'

export default function PortalRegisterStudentPage() {
  const { id = '' } = useParams()
  const student = usePortalStudent(id)
  if (!id) return <RegisterStudent portal />
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(s) => <RegisterStudent key={s.id} portal student={s} />}</QueryState>
}
