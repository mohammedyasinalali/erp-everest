import { useQuery } from '@tanstack/react-query'
import { useEffect, useId, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import { api } from '../lib/api'
import styles from './QuickSearch.module.css'

interface Hit {
  id: string
  title: string
  subtitle: string | null
  degree: string | null
  language: string | null
}

interface Results {
  students: Hit[]
  agents: Hit[]
  programs: Hit[]
  universities: Hit[]
  employees: Hit[] | null
}

type Group = 'students' | 'agents' | 'programs' | 'universities' | 'employees'
const groups: Group[] = ['students', 'agents', 'programs', 'universities', 'employees']

function link(group: Group, hit: Hit): string {
  switch (group) {
    case 'students':
      return `/students/${hit.id}`
    case 'agents':
      return `/agents/${hit.id}`
    case 'employees':
      return `/employees/${hit.id}`
    case 'programs':
      return `/programs?${new URLSearchParams({ search: hit.title })}`
    case 'universities':
      return `/programs?${new URLSearchParams({ university: hit.id })}`
  }
}

const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform)

/** Search box in the sidebar; Ctrl+K / ⌘K opens it from anywhere. Students, agents, programs, universities, employees. */
export default function QuickSearch() {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)

  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        setOpen(true)
      }
    }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [])

  return (
    <>
      <button type="button" className={styles.trigger} onClick={() => setOpen(true)}>
        <span>{t('search.short')}</span>
        <kbd>{isMac ? '⌘K' : 'Ctrl K'}</kbd>
      </button>
      {/* On <body>, not inside the sidebar: the sidebar's layer sits below the page content. */}
      {open && createPortal(<Palette onClose={() => setOpen(false)} />, document.body)}
    </>
  )
}

function Palette({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const listId = useId()
  const input = useRef<HTMLInputElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const [text, setText] = useState('')
  const [query, setQuery] = useState('')
  const [active, setActive] = useState(0)
  // Enter pressed before the results for what's typed arrived: open the first of those once they do.
  const [enterPending, setEnterPending] = useState(false)

  // Focus the box, and give focus back to whatever had it (the trigger, a field…) when the palette closes.
  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null
    input.current?.focus()
    return () => previous?.focus()
  }, [])
  useEffect(() => {
    const timer = setTimeout(() => setQuery(text.trim()), 250)
    return () => clearTimeout(timer)
  }, [text])

  const results = useQuery({
    queryKey: ['search', query],
    queryFn: ({ signal }) => api.get<Results>(`/search?${new URLSearchParams({ q: query })}`, { signal }),
    enabled: query.length >= 2,
    staleTime: 30_000,
  })

  const flat = groups.flatMap((g) => (results.data?.[g] ?? []).map((hit) => ({ group: g, hit, to: link(g, hit) })))
  const current = Math.min(active, Math.max(0, flat.length - 1))
  // The results on screen belong to what's typed (not to the text from before the debounce).
  const upToDate = query === text.trim() && results.isSuccess && !results.isFetching

  function go(to: string) {
    onClose()
    void navigate(to)
  }

  // Enter was pressed early and the results for the typed text are in: open the selected one, or
  // stop waiting if there are none (or the search failed).
  const pendingTarget = enterPending && upToDate ? flat[current]?.to : undefined
  if (enterPending && ((upToDate && !pendingTarget) || results.isError)) setEnterPending(false)
  useEffect(() => {
    if (!pendingTarget) return
    onClose()
    void navigate(pendingTarget)
  }, [pendingTarget, onClose, navigate])

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'Escape') {
      e.preventDefault()
      onClose()
    } else if (e.key === 'ArrowDown') {
      e.preventDefault()
      setActive((current + 1) % Math.max(1, flat.length))
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      setActive((current - 1 + flat.length) % Math.max(1, flat.length))
    } else if (e.key === 'Enter') {
      e.preventDefault()
      if (upToDate) {
        if (flat[current]) go(flat[current].to)
      } else if (text.trim().length >= 2) {
        // Still waiting for the debounce or the request: search now and open the first hit when it's in.
        setQuery(text.trim())
        setEnterPending(true)
      }
    } else if (e.key === 'Tab') {
      // Keep focus inside the open palette (it's modal).
      const focusable = Array.from(
        panel.current?.querySelectorAll<HTMLElement>('input, button, a[href], [tabindex]:not([tabindex="-1"])') ?? [],
      )
      if (focusable.length === 0) return
      const index = focusable.indexOf(document.activeElement as HTMLElement)
      const next = e.shiftKey ? (index <= 0 ? focusable.length - 1 : index - 1) : (index + 1) % focusable.length
      e.preventDefault()
      focusable[next].focus()
    }
  }

  const subtitle = (hit: Hit) =>
    [hit.subtitle, hit.degree && t(`programs.degrees.${hit.degree}`), hit.language && t(`programs.languages.${hit.language}`)]
      .filter(Boolean)
      .join(' · ')

  return (
    <div className={styles.backdrop} onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div ref={panel} className={styles.panel} role="dialog" aria-modal="true" aria-label={t('search.title')} onKeyDown={onKeyDown}>
        <input
          ref={input}
          className={styles.input}
          role="combobox"
          aria-expanded={flat.length > 0}
          aria-controls={listId}
          aria-activedescendant={flat.length > 0 ? `${listId}-${current}` : undefined}
          aria-autocomplete="list"
          placeholder={t('search.placeholder')}
          value={text}
          onChange={(e) => {
            setText(e.target.value)
            setActive(0)
            setEnterPending(false)
          }}
        />
        <div id={listId} role="listbox" aria-label={t('search.title')} className={styles.results}>
          {text.trim().length < 2 ? (
            <p className={styles.hint}>{t('search.typeMore')}</p>
          ) : results.isError ? (
            <p className={styles.hint}>{t('common.loadError')}</p>
          ) : query !== text.trim() || results.isFetching ? (
            flat.length === 0 && <p className={styles.hint}>{t('common.loading')}</p>
          ) : flat.length === 0 ? (
            <p className={styles.hint}>{t('search.none')}</p>
          ) : null}
          {groups.map((g) => {
            const hits = results.data?.[g] ?? []
            if (hits.length === 0) return null
            // Position of this group's first hit in the keyboard order.
            const start = flat.findIndex((f) => f.group === g)
            return (
              <div key={g} role="group" aria-label={t(`search.groups.${g}`)}>
                <div className={styles.group}>{t(`search.groups.${g}`)}</div>
                {hits.map((hit, n) => {
                  const i = start + n
                  return (
                    <div
                      key={hit.id}
                      id={`${listId}-${i}`}
                      role="option"
                      aria-selected={i === current}
                      className={i === current ? `${styles.option} ${styles.active}` : styles.option}
                      onMouseEnter={() => setActive(i)}
                      onClick={() => go(link(g, hit))}
                    >
                      <b dir="auto">{hit.title}</b>
                      {subtitle(hit) && <small dir="auto">{subtitle(hit)}</small>}
                    </div>
                  )
                })}
              </div>
            )
          })}
        </div>
        <p className={styles.keys}>{t('search.keys')}</p>
      </div>
    </div>
  )
}
