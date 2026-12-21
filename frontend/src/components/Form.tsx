import {
  createContext,
  useContext,
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type ChangeEvent,
  type FormEvent,
  type FormHTMLAttributes,
  type ReactNode,
} from 'react'
import { createPortal } from 'react-dom'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { formatDate, formatMonth } from '../lib/format'

/** Why a form was refused. `fields` is keyed by the inputs' `name`; an empty message only says the value isn't accepted. */
export interface FormProblem {
  text?: ReactNode
  fields?: Record<string, string>
}

export type FormCheck = () => Record<string, string | false | null | undefined>

type Control = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement

interface Wrong {
  input: Control
  /** What was refused: another value takes the message away, also one the page filled in by itself. */
  value: string
  /** Where its message goes: the end of its `.field`. */
  slot: HTMLElement
  message: string
}

interface FormProps extends Omit<FormHTMLAttributes<HTMLFormElement>, 'onSubmit' | 'noValidate' | 'children'> {
  /** Called once every field is right. */
  onSubmit: () => void
  /** Rules the inputs' own attributes (required, min, type…) can't say: a message per input name. */
  check?: FormCheck
  /** Why the server, or the form itself, refused what was sent. */
  problem?: FormProblem | null
  /** The form places `<FormAlert />` itself. */
  ownAlert?: boolean
  children: ReactNode
}

const AlertContext = createContext<ReactNode>(null)

/**
 * A form that says under each field what is wrong with it: everything at once, in the reader's language, instead of the
 * browser's one bubble at a time. Correcting a field takes its message away.
 */
export default function Form({ onSubmit, check, problem, ownAlert = false, children, ...props }: FormProps) {
  const { t, i18n } = useTranslation()
  const id = useId()
  const form = useRef<HTMLFormElement>(null)
  const [wrong, setWrong] = useState<Wrong[]>([])
  /** Messages about names that aren't on the form. */
  const [loose, setLoose] = useState<string[]>([])
  const [refusals, setRefusals] = useState(0)
  /** The refusal the last attempt already answered. */
  const [past, setPast] = useState<FormProblem | null>()

  function refuse(fields: Record<string, string>, already: Wrong[] = []) {
    const all = controls(form.current!)
    const found = [...already]
    const other: string[] = []
    for (const [name, message] of Object.entries(fields)) {
      const input = all.find((el) => el.name === name)
      if (!input) other.push(message || t('form.refused'))
      else if (!found.some((w) => w.input === input)) found.push({ input, value: valueOf(input), slot: slotOf(input), message: message || t('form.notAccepted') })
    }
    found.sort((a, b) => (a.input.compareDocumentPosition(b.input) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1))
    setWrong(found)
    setLoose([...new Set(other)])
    if (found.length + other.length > 0) setRefusals((n) => n + 1)
    return found.length + other.length > 0
  }

  // Each refusal is a new object, also when it says the same thing again.
  useEffect(() => {
    if (problem) refuse(problem.fields ?? {})
    // oxlint-disable-next-line react-hooks/exhaustive-deps
  }, [problem])

  // Go to the first wrong field when refused, not while the others are being corrected.
  useEffect(() => {
    if (refusals > 0 && wrong.length > 0) {
      wrong[0].input.focus({ preventScroll: true })
      // In the middle, so a bar fixed to the bottom of the page doesn't cover the message. jsdom has no scrolling.
      wrong[0].slot.scrollIntoView?.({ block: 'center' })
    }
    // oxlint-disable-next-line react-hooks/exhaustive-deps
  }, [refusals])

  useLayoutEffect(() => {
    const before = wrong.map(({ input }) => input.getAttribute('aria-describedby'))
    wrong.forEach(({ input }, i) => {
      input.setAttribute('aria-invalid', 'true')
      input.setAttribute('aria-describedby', `${id}-${i}`)
    })
    return () =>
      wrong.forEach(({ input }, i) => {
        input.removeAttribute('aria-invalid')
        if (before[i]) input.setAttribute('aria-describedby', before[i])
        else input.removeAttribute('aria-describedby')
      })
  }, [wrong, id])

  // A field that left the form (another choice hid it) takes its message with it.
  useLayoutEffect(() => {
    const left = wrong.filter((w) => w.input.isConnected && valueOf(w.input) === w.value)
    if (left.length < wrong.length) setWrong(left)
  }, [children, wrong])

  function handleSubmit(e: FormEvent) {
    e.preventDefault()
    // A form in a dialog can sit inside another form's React tree.
    e.stopPropagation()
    setPast(problem)
    const missing = broken(form.current!).map((input) => ({ input, value: valueOf(input), slot: slotOf(input), message: explain(input, t, i18n.language) }))
    const rules = Object.entries(check?.() ?? {}).filter((entry): entry is [string, string] => !!entry[1])
    if (!refuse(Object.fromEntries(rules), missing)) onSubmit()
  }

  function handleChange(e: ChangeEvent<HTMLFormElement>) {
    props.onChange?.(e)
    const changed = e.target as unknown as Control
    setLoose([])
    setWrong((list) => {
      // One message stands for a whole group of choices.
      const group = ['radio', 'checkbox'].includes(changed.type) && changed.name
      const left = list.filter((w) => w.input !== changed && !(group && w.input.name === group))
      return left.length === list.length ? list : left
    })
  }

  const names = [...new Set(wrong.map(labelOf).filter(Boolean))]
  const lines = [
    problem !== past && problem?.text,
    ...loose,
    wrong.length > 0 && (names.length > 0 ? t('form.correct', { fields: names.join(i18n.language === 'ar' ? '، ' : ', ') }) : t('form.correctMarked')),
  ].filter(Boolean)

  return (
    <form {...props} ref={form} noValidate onSubmit={handleSubmit} onChange={handleChange}>
      <AlertContext.Provider value={lines.length > 0 ? lines.map((line, i) => <span key={i}>{line} </span>) : null}>
        {children}
        {!ownAlert && <FormAlert />}
      </AlertContext.Provider>
      {wrong.map((w, i) =>
        createPortal(
          // Read as the input's description, not as part of its label.
          <span id={`${id}-${i}`} className="err" aria-hidden="true">
            {w.message}
          </span>,
          w.slot,
          `${id}-${i}`,
        ),
      )}
    </form>
  )
}

/** The line that says what stopped the form, near its button. */
export function FormAlert({ className = 'notice', otherwise = null }: { className?: string; otherwise?: ReactNode }) {
  const alert = useContext(AlertContext)
  if (!alert) return otherwise
  return (
    <p className={className} role="alert">
      {alert}
    </p>
  )
}

const controls = (form: HTMLFormElement) => [...form.querySelectorAll<Control>('input, select, textarea')]

/** The inputs whose own rules are broken; one per group of radio buttons. */
function broken(form: HTMLFormElement): Control[] {
  const list = controls(form).filter((el) => el.willValidate && (!el.validity.valid || blank(el)))
  return list.filter((el, i) => el.type !== 'radio' || list.findIndex((other) => other.type === 'radio' && other.name === el.name) === i)
}

/** Only spaces don't fill a required field. */
const blank = (el: Control) => el.required && el.type !== 'password' && !(el instanceof HTMLSelectElement) && el.value !== '' && !el.value.trim()

function explain(el: Control, t: TFunction, lang: string): string {
  const { validity: v, type } = el
  const { min = '', max = '', step = '' } = el instanceof HTMLInputElement ? el : {}
  const shown = (limit: string) => {
    if (type === 'date') return formatDate(limit, lang, { withYear: true })
    if (type === 'month') return formatMonth(Number(limit.slice(0, 4)), Number(limit.slice(5, 7)), lang)
    return limit
  }
  if (v.badInput) return t(type === 'date' || type === 'month' ? 'form.badDate' : 'form.badNumber')
  if (v.valueMissing || blank(el)) {
    if (type === 'file') return t('form.needsFile')
    if (type === 'checkbox') return t('form.needsCheck')
    return t(type === 'radio' || el instanceof HTMLSelectElement ? 'form.needsChoice' : 'form.required')
  }
  if (v.typeMismatch) return t(type === 'email' ? 'form.badEmail' : 'form.badUrl')
  if (v.rangeUnderflow) return t(type === 'date' || type === 'month' ? 'form.tooEarly' : 'form.tooLow', { limit: shown(min) })
  if (v.rangeOverflow) return t(type === 'date' || type === 'month' ? 'form.tooLate' : 'form.tooHigh', { limit: shown(max) })
  if (v.stepMismatch) return t(step === '' || Number.isInteger(Number(step)) ? 'form.wholeNumber' : 'form.badNumber')
  if (v.tooShort) return t('form.tooShort', { count: (el as HTMLInputElement).minLength })
  return el.title || t('form.notAccepted')
}

/** A file dropped on the box isn't in the input itself: `FileDrop` names it in `data-value`. */
const valueOf = (el: Control) => el.dataset.value ?? el.value

const slotOf = (el: Control): HTMLElement => el.closest<HTMLElement>('.field') ?? el.closest('label') ?? el.parentElement!

function labelOf({ input, slot }: Wrong): string {
  const heading = slot.querySelector(':scope > span:not(.err), :scope > legend') ?? input.labels?.[0]?.cloneNode(true)
  // The label itself holds the message, and a select's options.
  if (heading instanceof HTMLLabelElement) heading.querySelectorAll('.err, select, small').forEach((el) => el.remove())
  return (heading?.textContent ?? input.getAttribute('aria-label') ?? '').trim()
}
