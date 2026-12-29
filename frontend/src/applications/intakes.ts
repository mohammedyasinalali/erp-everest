import type { IntakeTerm } from './types'

export interface Intake {
  term: IntakeTerm
  year: number
}

/** When each semester starts (month, 1-based), in the order they come within a calendar year. */
const starts: { term: IntakeTerm; month: number }[] = [
  { term: 'Spring', month: 2 },
  { term: 'Summer', month: 6 },
  { term: 'Fall', month: 9 },
]

/** The semester running now and the four after it. `today` is an ISO date. */
export function intakesFrom(today: string): Intake[] {
  const year = Number(today.slice(0, 4))
  const month = Number(today.slice(5, 7))
  const all = [year - 1, year, year + 1, year + 2].flatMap((y) => starts.map((s) => ({ ...s, year: y })))
  const running = all.filter((i) => i.year < year || (i.year === year && i.month <= month)).length - 1
  return all.slice(running, running + 5).map(({ term, year: y }) => ({ term, year: y }))
}

/** Most students register for the next fall. */
export function nextFall(intakes: Intake[]): Intake {
  return intakes.slice(1).find((i) => i.term === 'Fall') ?? intakes[0]
}
