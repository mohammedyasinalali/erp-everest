import type { ApplicationCommission } from '../commissions/types'
import type { ApplicationRoute } from '../partners/types'
import type { Degree, StudyLanguage } from '../programs/types'
import type { Money } from '../lib/format'
import type { NamedRef } from '../students/types'

export type ApplicationStage =
  | 'Submitted'
  | 'MissingPapers'
  | 'PreliminaryAcceptance'
  | 'PaymentUnderReview'
  | 'FinalAcceptance'
  | 'Completed'
  | 'Rejected'
  | 'Cancelled'

export const stages: ApplicationStage[] = [
  'Submitted',
  'MissingPapers',
  'PreliminaryAcceptance',
  'PaymentUnderReview',
  'FinalAcceptance',
  'Completed',
  'Rejected',
  'Cancelled',
]

/** Still waiting on the university: one such application per university and student. */
export const openStages: ApplicationStage[] = ['Submitted', 'MissingPapers', 'PreliminaryAcceptance', 'PaymentUnderReview']

export type VisaStatus = 'NotStarted' | 'NotRequired' | 'Applied' | 'Approved' | 'Refused'
export const visaStatuses: VisaStatus[] = ['NotStarted', 'NotRequired', 'Applied', 'Approved', 'Refused']

export type IntakeTerm = 'Fall' | 'Spring' | 'Summer'
export const intakeTerms: IntakeTerm[] = ['Fall', 'Spring', 'Summer']

export type ApplicationFileKind =
  | 'PreliminaryAcceptance'
  | 'PaymentReceipt'
  | 'FinalAcceptance'
  | 'StudentCertificate'
  | 'Visa'
  | 'Other'

export type StudentFileKind = 'Passport' | 'Photo' | 'Diploma' | 'Transcript' | 'LanguageCertificate' | 'Other'
export const studentFileKinds: StudentFileKind[] = ['Passport', 'Photo', 'Diploma', 'Transcript', 'LanguageCertificate', 'Other']

/** The file a stage needs before it can be reached. */
export const requiredFile: Partial<Record<ApplicationStage, ApplicationFileKind>> = {
  PreliminaryAcceptance: 'PreliminaryAcceptance',
  PaymentUnderReview: 'PaymentReceipt',
  FinalAcceptance: 'FinalAcceptance',
  Completed: 'StudentCertificate',
}

/** Stages that need a note saying what is missing or why. */
export const needsNote: ApplicationStage[] = ['MissingPapers', 'Rejected']

export interface FileRef {
  id: string
  fileName: string
  contentType: string
  sizeBytes: number
}

export interface ApplicationRow {
  id: string
  code: string
  student: NamedRef
  studentCode: string
  university: NamedRef
  program: NamedRef
  faculty: string | null
  degree: Degree
  language: StudyLanguage
  intakeYear: number
  intakeTerm: IntakeTerm
  fee: Money
  stage: ApplicationStage
  stageChangedAt: string
  stageNote: string | null
  visaStatus: VisaStatus
  offerExpiresOn: string | null
  agent: NamedRef | null
  createdAt: string
}

export interface ApplicationStep {
  from: ApplicationStage | null
  to: ApplicationStage
  note: string | null
  /** Null for the system, or for Everest staff when an agent reads it. */
  by: string | null
  at: string
  waitedMinutes: number
}

export interface ApplicationFile {
  id: string
  kind: ApplicationFileKind
  file: FileRef
  uploadedAt: string
  byAgent: boolean
}

export interface ApplicationDetail {
  application: ApplicationRow
  history: ApplicationStep[]
  files: ApplicationFile[]
  enrollmentId: string | null
  visaNote: string | null
  cancelReason: string | null
  nextStages: ApplicationStage[]
  canEdit: boolean
  canCancel: boolean
  canProcess: boolean
  /** The agreement version it goes through (staff only). */
  route?: ApplicationRoute | null
  /** The CEO chooses the route. */
  canChooseRoute?: boolean
  /** Everest's commission on it, for those who manage commissions. */
  commission?: ApplicationCommission | null
}

export interface ApplicationsPage {
  items: ApplicationRow[]
  hasMore: boolean
  counts: Partial<Record<ApplicationStage, number>>
}

export interface StudentFile {
  id: string
  kind: StudentFileKind
  file: FileRef
  uploadedAt: string
  byAgent: boolean
}

export interface NewApplication {
  programId: string
  intakeYear: number
  intakeTerm: IntakeTerm
  fee?: number | null
}

export interface PortalStudentRow {
  id: string
  code: string
  fullName: string
  passportNumber: string | null
  passportCountry: string | null
  applications: number
  latestStage: ApplicationStage | null
  createdAt: string
}

export interface PortalStudentProfile {
  id: string
  code: string
  fullName: string
  nationality: string | null
  passportNumber: string | null
  passportCountry: string | null
  birthDate: string | null
  phone: string | null
  email: string | null
  files: StudentFile[]
  applications: ApplicationRow[]
}

export interface PortalSaveStudent {
  fullName: string
  nationality: string | null
  passportNumber: string | null
  passportCountry: string | null
  birthDate: string | null
  phone: string | null
  email: string | null
}
