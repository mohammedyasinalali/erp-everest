import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'
import { useSaveSeason } from '../../reports/api'
import type { SeasonRow } from '../../reports/types'

const blank = { name: '', startsOn: '', endsOn: '', target: '4000' }

/** Seasons and their targets: dates and the target stay editable until the CEO settles them. */
export default function SeasonsDialog({ open, seasons, onClose }: { open: boolean; seasons: SeasonRow[]; onClose: () => void }) {
  const { t, i18n } = useTranslation()
  const save = useSaveSeason()
  const [editing, setEditing] = useState<string | null>(null)
  const [form, setForm] = useState(blank)
  const [wasOpen, setWasOpen] = useState(false)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setEditing(null)
      setForm(blank)
      save.reset()
    }
  }

  const error = save.error instanceof ApiError
    ? save.error.errors.startsOn
      ? t('reports.seasons.overlap')
      : save.error.errors.name
        ? t('reports.seasons.nameTaken')
        : t('reports.seasons.invalid')
    : save.isError
      ? t('common.saveError')
      : null

  return (
    <Dialog
      open={open}
      title={t('reports.seasons.title')}
      subtitle={t('reports.seasons.subtitle')}
      submitLabel={editing ? t('reports.seasons.save') : t('reports.seasons.add')}
      submitting={save.isPending}
      onClose={onClose}
      onSubmit={() => {
        const target = Number(form.target)
        if (!form.name.trim() || !form.startsOn || !form.endsOn || !Number.isInteger(target) || target <= 0) return
        save.mutate(
          { id: editing ?? undefined, body: { name: form.name.trim(), startsOn: form.startsOn, endsOn: form.endsOn, target } },
          {
            onSuccess: () => {
              setEditing(null)
              setForm(blank)
            },
          },
        )
      }}
    >
      {seasons.length > 0 && (
        <ul style={{ listStyle: 'none', padding: 0, margin: '0 0 12px', display: 'grid', gap: 6 }}>
          {seasons.map((s) => (
            <li key={s.id}>
              <button
                type="button"
                className="btn sm"
                onClick={() => {
                  setEditing(s.id)
                  setForm({ name: s.name, startsOn: s.startsOn, endsOn: s.endsOn, target: String(s.target) })
                }}
              >
                {s.name}
              </button>{' '}
              <small className="muted">
                {formatDate(s.startsOn, i18n.language, { withYear: true })} – {formatDate(s.endsOn, i18n.language, { withYear: true })} ·{' '}
                {t('reports.seasons.targetOf', { target: s.target })}
              </small>
            </li>
          ))}
        </ul>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <label className="field">
        <span>{t('reports.seasons.name')}</span>
        <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} maxLength={60} placeholder="2026-2027" />
      </label>
      <label className="field">
        <span>{t('reports.seasons.startsOn')}</span>
        <input type="date" value={form.startsOn} onChange={(e) => setForm({ ...form, startsOn: e.target.value })} />
      </label>
      <label className="field">
        <span>{t('reports.seasons.endsOn')}</span>
        <input type="date" value={form.endsOn} onChange={(e) => setForm({ ...form, endsOn: e.target.value })} />
      </label>
      <label className="field">
        <span>{t('reports.seasons.target')}</span>
        <input inputMode="numeric" value={form.target} onChange={(e) => setForm({ ...form, target: e.target.value })} />
      </label>
    </Dialog>
  )
}
