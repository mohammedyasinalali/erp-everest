export type Role = 'Admin' | 'Staff' | 'Agent'

/** A company account's job in the organisation chart; decides its role and permissions (the API checks them). */
export const positions = [
  'Ceo',
  'Deputy',
  'MarketManager',
  'AdmissionsManager',
  'AdmissionsOfficer',
  'SalesManager',
  'SalesConsultant',
  'FollowUpOfficer',
  'UniversityRelationsManager',
  'FinanceOfficer',
  'Marketing',
  'Hospitality',
  'Employee',
] as const
export type Position = (typeof positions)[number]

/** Management positions are admins; the rest are staff. */
export function roleOf(position: Position): Role {
  return position === 'Ceo' || position === 'Deputy' ? 'Admin' : 'Staff'
}

/** Accounts of these positions are changed by the CEO only. */
export const managerPositions: Position[] = [
  'Ceo',
  'Deputy',
  'MarketManager',
  'AdmissionsManager',
  'SalesManager',
  'UniversityRelationsManager',
]

export type Permission = 'users.manage' | 'users.manage_managers' | 'agents.create' | 'agents.manage' | 'data.export' | 'audit.view' | 'agents.transfer' | 'agents.approve_transfer' | 'data.import' | 'agreements.manage' | 'applications.route' | 'commissions.manage' | 'commissions.review'
  | 'payouts.approve'
  | 'leads.manage'
  | 'leads.all'
  | 'offers.approve'
  | 'reports.view'
  | 'reports.manage'
  | 'treasury.view'
  | 'treasury.record'
  | 'treasury.supervise'
  | 'treasury.govern'
  | 'founder.account'
  | 'payroll.manage'
  | 'payroll.approve'
  | 'grants.view'
  | 'grants.manage'
  | 'grants.sell'
  | 'grants.approve-loss'
  | 'grants.value'
  | 'services.manage'
  | 'funding.manage'
  | 'admissions.process'
  | 'applications.edit_registered'
  | 'enrollments.manage'
  | 'students.change_passport'
  | 'students.see_owner'
  | 'students.direct'
  | 'students.assign'
  | 'students.edit'
  | 'programs.manage'
  | 'tasks.assign'
  | 'departures.open'

export interface CurrentUser {
  id: string
  fullName: string
  email: string
  role: Role
  agentId: string | null
  preferredLanguage: string
  /** The admin chose this user's password; they must pick their own before using the app. */
  mustChangePassword: boolean
  /** Admins, and staff working in Human Resources (they manage the work calendar). */
  isHr?: boolean
  position?: Position | null
  permissions?: Permission[]
  /** Set while a leaving employee's account is kept, narrowed, for the handover (R09-04). */
  handoverUntil?: string | null
  twoFactorEnabled?: boolean
  /** Their position needs two-step sign-in and it isn't on yet: the app waits until it is. */
  mustSetUpTwoFactor?: boolean
  /** Holds company money (a custody, a safe…): sees "my custody" to confirm what's sent and count it. */
  holdsCash?: boolean
}

/** Runs a department or the company, and isn't leaving: whoever gives permissions to employees. */
export function isManager(user: CurrentUser | null | undefined): boolean {
  return !!user?.position && managerPositions.includes(user.position) && !user.handoverUntil
}

export function can(user: CurrentUser | null | undefined, permission: Permission): boolean {
  return user?.permissions?.includes(permission) ?? false
}

/** Opening a file for a new student: whoever changes students' files, and sales, whose inquiries become students. */
export function mayOpenStudentFile(user: CurrentUser | null | undefined): boolean {
  return can(user, 'students.edit') || can(user, 'leads.manage')
}

/**
 * Adding papers to a student's file and applying for them: for whoever sees the student, except an account kept for a
 * handover, which goes on with them only when students' files, sales or admissions were named for it (R09-04).
 */
export function mayWorkOnStudentFile(user: CurrentUser | null | undefined): boolean {
  return !user?.handoverUntil || can(user, 'students.edit') || can(user, 'leads.manage') || can(user, 'admissions.process')
}

export type LoginError = 'invalid_credentials' | 'locked_out' | 'rate_limited' | 'network'

/** What the first sign-in step can lead to: signed in, an error, or asking for the authenticator code. */
export type LoginResult = LoginError | 'two_factor' | null

export type TwoFactorError = 'invalid_code' | 'expired' | 'locked_out' | 'rate_limited' | 'network'

export type AuthState =
  | { status: 'loading'; user: null }
  | { status: 'anonymous'; user: null }
  | { status: 'authenticated'; user: CurrentUser }

export interface AuthContextValue {
  state: AuthState
  login: (email: string, password: string, rememberMe: boolean) => Promise<LoginResult>
  /** The second step, after login answered 'two_factor'. */
  loginTwoFactor: (code: string, isRecoveryCode: boolean) => Promise<TwoFactorError | null>
  logout: () => Promise<void>
  /** Call after the user changed their own password. */
  passwordChanged: () => void
  /** Call after the user turned two-step sign-in on or off. */
  twoFactorChanged: (enabled: boolean) => void
}

/** Where each role lands after signing in. */
export function homeFor(role: Role): string {
  return role === 'Agent' ? '/portal' : '/'
}
