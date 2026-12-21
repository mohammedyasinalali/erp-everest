import { useParams } from 'react-router'
import RegisterStudent from '../../applications/RegisterStudent'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { useStudent } from '../../students/api'
import { toRegistered } from '../../students/registered'
import NotFoundPage from '../NotFoundPage'

export default function RegisterStudentPage() {
  const { id = '' } = useParams()
  const student = useStudent(id)
  if (!id) return <RegisterStudent />
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(s) => <RegisterStudent key={s.id} student={toRegistered(s)} />}</QueryState>
}
