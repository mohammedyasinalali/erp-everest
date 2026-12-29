import type { RegisteredStudent } from '../applications/types'
import type { StudentProfile } from './types'

/** Staff open every paper, so what is on file is what they see. */
export function toRegistered(s: StudentProfile): RegisteredStudent {
  return { ...s, papersOnFile: [...new Set(s.files.map((f) => f.kind))] }
}
