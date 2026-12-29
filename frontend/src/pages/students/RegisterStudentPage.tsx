import { Navigate, useParams } from 'react-router'
import RegisterStudent from '../../applications/RegisterStudent'
import { useAuth } from '../../auth/context'
import { mayOpenStudentFile, mayWorkOnStudentFile } from '../../auth/types'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { useStudent } from '../../students/api'
import { toRegistered } from '../../students/registered'
import NotFoundPage from '../NotFoundPage'

export default function RegisterStudentPage() {
  const { id = '' } = useParams()
  const student = useStudent(id)
  const { user } = useAuth().state
  // Typing the address of a page that could only be refused lands on the list.
  if (!id) return mayOpenStudentFile(user) ? <RegisterStudent /> : <Navigate to="/students" replace />
  if (!mayWorkOnStudentFile(user)) return <Navigate to={`/students/${id}`} replace />
  if (student.error instanceof ApiError && student.error.status === 404) return <NotFoundPage />
  return <QueryState query={student}>{(s) => <RegisterStudent key={s.id} student={toRegistered(s)} />}</QueryState>
}
