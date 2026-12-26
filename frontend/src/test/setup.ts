import '@testing-library/jest-dom/vitest'
import { cleanup, configure } from '@testing-library/react'
import { afterEach, beforeEach, vi } from 'vitest'

// Tell React this is a test environment so act() works without warnings.
;(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true

afterEach(() => cleanup())

// A page is loaded when it is first opened, which can take more than the default second on a busy machine.
configure({ asyncUtilTimeout: 5000 })

// Every test runs on this day, as the API's do on theirs: a date written in a test never becomes the past.
// Only the date is fixed; timers run as usual.
const fixDate = () => vi.setSystemTime(new Date('2026-12-10T09:00:00Z'))
fixDate() // for what a test file works out as it loads
beforeEach(() => void fixDate())
