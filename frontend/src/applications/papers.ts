import type { Degree } from '../programs/types'
import type { StudentFileKind } from './types'

const basic: StudentFileKind[] = ['Passport', 'NationalId', 'Diploma', 'Transcript']
const master: StudentFileKind[] = [...basic, 'BachelorDiploma', 'RecommendationLetter']

/** What a student's file needs before applying; the API enforces the same list. Translations are never required. */
export const requiredPapers: Record<Degree, StudentFileKind[]> = {
  Associate: basic,
  Bachelor: basic,
  Master: master,
  PhD: [...master, 'MasterDiploma'],
}

/** Offered besides the required ones. */
export const optionalPapers: StudentFileKind[] = ['Translation', 'LanguageCertificate', 'Photo', 'Other']

export function requiredFor(degrees: Degree[]): StudentFileKind[] {
  return [...new Set(degrees.flatMap((d) => requiredPapers[d]))]
}

export function missingPapers(degrees: Degree[], onFile: StudentFileKind[]): StudentFileKind[] {
  return requiredFor(degrees).filter((k) => !onFile.includes(k))
}
