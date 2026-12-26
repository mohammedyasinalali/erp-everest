import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, beforeEach, vi } from 'vitest'

// Tell React this is a test environment so act() works without warnings.
;(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true

afterEach(() => cleanup())

// Every test runs on this day, as the API's do on theirs: a date written in a test never becomes the past.
// Only the date is fixed; timers run as usual.
const fixDate = () => vi.setSystemTime(new Date('2026-12-10T09:00:00Z'))
fixDate() // for what a test file works out as it loads
beforeEach(() => void fixDate())
