import type { ApplicationCommission } from '../commissions/types'
import type { ApplicationRoute } from '../partners/types'
import type { Degree, StudyLanguage } from '../programs/types'
import type { Money } from '../lib/format'
import type { NamedRef, SaveStudentRequest } from '../students/types'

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

export type StudentFileKind =
  | 'Passport'
  | 'NationalId'
  | 'Photo'
  /** The high school diploma, and its grades. */
  | 'Diploma'
  | 'Transcript'
  | 'BachelorDiploma'
  | 'MasterDiploma'
  | 'RecommendationLetter'
  | 'LanguageCertificate'
  | 'Translation'
  | 'Other'

export type Gender = 'Male' | 'Female'

export interface ApplicantDetails {
  /** The degree they want to study: it decides which papers their file needs. */
  degree: Degree | null
  gender: Gender | null
  fatherName: string | null
  motherName: string | null
}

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
  /** The acceptance letters that came out; on a student's file only. */
  letters?: ApplicationFile[] | null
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
  /** The viewer sees the agent's page too. */
  canOpenAgent?: boolean
  /** The agreement version it goes through (staff only). */
  route?: ApplicationRoute | null
  /** The CEO chooses the route. */
  canChooseRoute?: boolean
  /** Another route now needs its reason in writing: the student has paid, and a route is chosen or was withdrawn since. */
  routeNeedsReason?: boolean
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
  /** The viewer may take it off the file (only before the student applies). */
  canRemove: boolean
}

/** Several programs for one student in one step: all are applied to, or none. */
export interface ApplyToPrograms {
  intakeYear: number
  intakeTerm: IntakeTerm
  programs: { programId: string; fee: number | null }[]
}

/** What registering needs to know of a student, the same for staff and agents. */
export interface RegisteredStudent {
  id: string
  code: string
  fullName: string
  firstName: string
  /** Null only for a name that came from an old file as a single word. */
  lastName: string | null
  nationality: string | null
  passportNumber: string | null
  passportCountry: string | null
  birthDate: string | null
  phone: string | null
  email: string | null
  files: StudentFile[]
  applications: ApplicationRow[]
  applicant: ApplicantDetails
  /** Includes papers another agent sent, which this one doesn't open. */
  papersOnFile: StudentFileKind[]
  /** Staff only. */
  agent?: NamedRef | null
  canChangePassport?: boolean
  canEdit?: boolean
  canMoveAgent?: boolean
}

export interface PortalStudentRow {
  id: string
  code: string
  fullName: string
  passportNumber: string | null
  passportCountry: string | null
  /** Where each of their applications stands, the latest change first. */
  stages: ApplicationStage[]
  createdAt: string
  /** Papers still missing for the degree they want. */
  missingPapers: number
}

export type PortalStudentProfile = RegisteredStudent

export type PortalSaveStudent = Omit<SaveStudentRequest, 'agentId'>
