import type { Currency } from '../lib/format'
import type { NamedRef } from '../students/types'

export type Degree = 'Associate' | 'Bachelor' | 'Master' | 'PhD'
export type StudyLanguage = 'Turkish' | 'English' | 'Arabic' | 'German' | 'French' | 'Russian' | 'TurkishEnglish'
export type ProgramStatus = 'Available' | 'QuotaFull'

export const degrees: Degree[] = ['Associate', 'Bachelor', 'Master', 'PhD']
export const studyLanguages: StudyLanguage[] = ['Turkish', 'English', 'Arabic', 'German', 'French', 'Russian', 'TurkishEnglish']
export const programStatuses: ProgramStatus[] = ['Available', 'QuotaFull']

export interface ProgramRow {
  id: string
  universityId: string
  university: string
  universityHasLogo: boolean
  country: string
  city: string | null
  name: string
  faculty: string | null
  degree: Degree
  language: StudyLanguage
  languageNote: string | null
  currency: Currency
  annualFee: number
  advancePayment: number | null
  prepSchool: number | null
  deposit: number | null
  feesNote: string | null
  thesis: boolean | null
  distance: boolean
  evening: boolean
  status: ProgramStatus
  durationYears: number | null
  academicYear: string | null
  /** Staff only; null for agents. */
  notes: string | null
}

export interface ProgramPage {
  items: ProgramRow[]
  total: number
  page: number
  pageSize: number
}

export interface ProgramFilterOptions {
  universities: NamedRef[]
  majors: string[]
  countries: string[]
  cities: string[]
  degrees: Degree[]
  languages: StudyLanguage[]
}

/** Yes / No / Both, as in the reference filter. */
export type Tri = 'any' | 'yes' | 'no'

export interface ProgramFilter {
  degree: Degree[]
  language: StudyLanguage[]
  university: string[]
  major: string[]
  country: string[]
  city: string[]
  status: ProgramStatus[]
  currency: Currency
  priceFrom: string
  priceTo: string
  thesis: Tri
  distance: Tri
  evening: Tri
  search: string
}

export const emptyFilter: ProgramFilter = {
  degree: [],
  language: [],
  university: [],
  major: [],
  country: [],
  city: [],
  status: [],
  currency: 'USD',
  priceFrom: '',
  priceTo: '',
  thesis: 'any',
  distance: 'any',
  evening: 'any',
  search: '',
}

export interface SaveProgram {
  universityId: string
  name: string
  faculty: string | null
  degree: Degree
  language: StudyLanguage
  languageNote: string | null
  currency: Currency
  annualFee: number
  advancePayment: number | null
  prepSchool: number | null
  deposit: number | null
  feesNote: string | null
  thesis: boolean | null
  distance: boolean
  evening: boolean
  status: ProgramStatus
  durationYears: number | null
  academicYear: string | null
  notes: string | null
}
