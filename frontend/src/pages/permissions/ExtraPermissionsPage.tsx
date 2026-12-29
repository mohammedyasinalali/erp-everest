import { useState } from 'react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { companyDay, formatDate } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useExtraPermissions, useGrantOptions, useGrantPermissions, useRevokePermission } from '../../permissions/api'
import { permissionArea, permissionAreas, type ExtraPermissionRow } from '../../permissions/types'

const label = (t: TFunction, permission: string) => t(`permissions.${permission}`, { defaultValue: permission })

/**
 * What managers gave employees on top of their positions. It works at once and stays until it's taken back: by the
 * manager who gave it, the deputy or the CEO.
 */
export default function ExtraPermissionsPage() {
  const { t, i18n } = useTranslation()
  const list = useExtraPermissions()
  const revoke = useRevokePermission()
  const [giving, setGiving] = useState(false)
  const [revoking, setRevoking] = useState<ExtraPermissionRow | null>(null)
  const [error, setError] = useState<string | null>(null)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('extraPermissions.title')}</h1>
          <p>{t('extraPermissions.subtitle')}</p>
        </div>
        <button type="button" className="btn primary" onClick={() => setGiving(true)}>
          + {t('extraPermissions.give')}
        </button>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <QueryState query={list}>
        {(rows) => (
          <section className="card">
            {rows.length === 0 ? (
              <p className="empty">{t('extraPermissions.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('extraPermissions.employee')}</th>
                      <th>{t('extraPermissions.permission')}</th>
                      <th>{t('extraPermissions.givenBy')}</th>
                      <th>{t('extraPermissions.since')}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((p) => (
                      <tr key={p.id}>
                        <td>
                          <bdi>{p.user.name}</bdi>
                          {p.position && (
                            <div>
                              <small className="muted">{t(`positions.${p.position}`)}</small>
                            </div>
                          )}
                        </td>
                        <td>{label(t, p.permission)}</td>
                        <td>
                          <bdi>{p.grantedBy.name}</bdi>
                        </td>
                        <td>{formatDate(companyDay(p.grantedAt), i18n.language, { withYear: true })}</td>
                        <td>
                          <button
                            type="button"
                            className="btn sm danger"
                            aria-label={t('extraPermissions.revokeNamed', { permission: label(t, p.permission), name: p.user.name })}
                            onClick={() => {
                              setError(null)
                              setRevoking(p)
                            }}
                          >
                            {t('extraPermissions.revoke')}
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        )}
      </QueryState>

      <GiveDialog open={giving} onClose={() => setGiving(false)} />
      <Dialog
        open={revoking !== null}
        title={t('extraPermissions.revokeTitle')}
        subtitle={
          revoking ? t('extraPermissions.revokeHint', { permission: label(t, revoking.permission), name: revoking.user.name }) : undefined
        }
        submitLabel={t('extraPermissions.revoke')}
        submitting={revoke.isPending}
        danger
        onSubmit={() => {
          if (!revoking) return
          revoke.mutate(revoking.id, {
            // Taken back by someone else meanwhile: the reloaded list says it.
            onError: (err) => setError(err instanceof ApiError && err.status === 404 ? t('extraPermissions.errors.gone') : t('common.saveError')),
            onSettled: () => setRevoking(null),
          })
        }}
        onClose={() => setRevoking(null)}
      />
    </>
  )
}

function GiveDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const options = useGrantOptions({ enabled: open })
  const save = useGrantPermissions()
  const [userId, setUserId] = useState('')
  const [chosen, setChosen] = useState<string[]>([])
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUserId('')
      setChosen([])
      setProblem(null)
    }
  }

  const all = options.data?.permissions ?? []
  const person = options.data?.people.find((p) => p.id === userId)
  const givable = person ? all.filter((p) => !person.holds.includes(p.permission)) : []

  /** A permission comes with the one it doesn't work without, and goes with it. */
  function toggle(permission: string, on: boolean) {
    if (on) {
      const needs = givable.find((p) => p.permission === permission)?.needs
      const added = needs && givable.some((p) => p.permission === needs) ? [permission, needs] : [permission]
      setChosen([...new Set([...chosen, ...added])])
    } else {
      const inside = all.filter((p) => p.needs === permission).map((p) => p.permission as string)
      setChosen(chosen.filter((c) => c !== permission && !inside.includes(c)))
    }
  }

  function submit() {
    setProblem(null)
    save.mutate(
      { userId, permissions: chosen },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            err instanceof ApiError && err.code === 'already_held'
              ? { text: t('extraPermissions.errors.already_held') }
              : refused(err, t, { userId: t('extraPermissions.errors.userId'), permissions: t('extraPermissions.errors.permissions') }),
          ),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('extraPermissions.giveTitle')}
      subtitle={t('extraPermissions.giveHint')}
      submitLabel={t('extraPermissions.giveSubmit')}
      submitting={save.isPending}
      check={() => ({ permissions: chosen.length === 0 && t('extraPermissions.errors.permissions') })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('extraPermissions.employee')}</span>
        <select
          name="userId"
          required
          value={userId}
          onChange={(e) => {
            setUserId(e.target.value)
            setChosen([])
          }}
        >
          <option value="">{t('extraPermissions.choose')}</option>
          {(options.data?.people ?? []).map((p) => (
            <option key={p.id} value={p.id}>
              {p.position ? `${p.name} · ${t(`positions.${p.position}`)}` : p.name}
            </option>
          ))}
        </select>
      </label>
      {options.isError && (
        <p className="notice" role="alert">
          {t('common.loadError')}
        </p>
      )}
      {person && givable.length === 0 && <p className="muted">{t('extraPermissions.nothingLeft', { name: person.name })}</p>}
      {permissionAreas.map((area) => {
        const inArea = givable.filter((p) => permissionArea(p.permission) === area)
        return (
          inArea.length > 0 && (
            <fieldset key={area} className="field">
              <legend>{t(`extraPermissions.areas.${area}`)}</legend>
              <div className="checks stack">
                {inArea.map((p) => (
                  <label key={p.permission}>
                    <input
                      type="checkbox"
                      name="permissions"
                      checked={chosen.includes(p.permission)}
                      onChange={(e) => toggle(p.permission, e.target.checked)}
                    />
                    {label(t, p.permission)}
                  </label>
                ))}
              </div>
            </fieldset>
          )
        )
      })}
    </Dialog>
  )
}
