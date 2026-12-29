import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { marketName } from '../../agents/markets'
import { useAuth } from '../../auth/context'
import { can, managerPositions } from '../../auth/types'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'
import { generatePassword, passwordProblems } from '../../lib/password'
import { refused } from '../../lib/refusal'
import { useResetPassword, useUserAction, useUsers, type UserRow } from '../../users/api'
import TempPasswordDialog from './TempPasswordDialog'
import UserFormDialog from './UserFormDialog'

type Filter = 'All' | 'Admin' | 'Staff' | 'Agent' | 'Inactive'
const filters: Filter[] = ['All', 'Admin', 'Staff', 'Agent', 'Inactive']

function matches(user: UserRow, filter: Filter, search: string): boolean {
  if (filter === 'Inactive' && user.isActive) return false
  if (filter !== 'All' && filter !== 'Inactive' && user.role !== filter) return false
  const q = search.trim().toLocaleLowerCase()
  if (!q) return true
  return [user.fullName, user.email, user.agentName ?? ''].some((v) => v.toLocaleLowerCase().includes(q))
}

/** Admin-only page for the logins of company staff and agents. */
export default function UsersPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const { state } = useAuth()
  const meId = state.user?.id
  const mayManageManagers = can(state.user, 'users.manage_managers')
  const users = useUsers()
  const action = useUserAction()
  const reset = useResetPassword()
  const [params, setParams] = useSearchParams()
  const presetAgentId = params.get('newAgent')

  const [filter, setFilter] = useState<Filter>('All')
  const [search, setSearch] = useState('')
  const [adding, setAdding] = useState(presetAgentId !== null)
  const [editing, setEditing] = useState<UserRow | null>(null)
  const [resetting, setResetting] = useState<UserRow | null>(null)
  const [resetPassword, setResetPassword] = useState('')
  const [resetProblem, setResetProblem] = useState<FormProblem | null>(null)
  const [deactivating, setDeactivating] = useState<UserRow | null>(null)
  const [resettingTwoFactor, setResettingTwoFactor] = useState<UserRow | null>(null)
  const [shown, setShown] = useState<{ email: string; password: string } | null>(null)
  const [error, setError] = useState<string | null>(null)

  function closeAdd() {
    setAdding(false)
    if (presetAgentId) setParams({}, { replace: true })
  }

  function run(id: string, kind: 'activate' | 'deactivate' | 'unlock' | 'reset-two-factor', after?: () => void) {
    setError(null)
    action.mutate(
      { id, action: kind },
      {
        onSuccess: after,
        onError: (err) => {
          after?.()
          setError(
            err instanceof ApiError && err.code === 'ceo_only'
              ? t('users.errors.ceoOnly')
              : err instanceof ApiError && err.status === 400
                ? t('users.errors.lastAdmin')
                : t('common.saveError'),
          )
        },
      },
    )
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('users.title')}</h1>
          <p>{t('users.subtitle')}</p>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => setAdding(true)}>
            + {t('users.add')}
          </button>
        </div>
      </div>

      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('users.search')}
            aria-label={t('users.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <div className="filters" role="group" aria-label={t('users.filterLabel')}>
            {filters.map((f) => (
              <button key={f} type="button" aria-pressed={filter === f} onClick={() => setFilter(f)}>
                {t(`users.filters.${f}`)}
              </button>
            ))}
          </div>
        </div>

        <QueryState query={users}>
          {(list) => {
            const rows = list.filter((u) => matches(u, filter, search))
            if (rows.length === 0) return <p className="empty">{t('users.none')}</p>
            return (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('users.cols.user')}</th>
                      <th>{t('users.cols.role')}</th>
                      <th>{t('users.cols.status')}</th>
                      <th className="hide-sm">{t('users.cols.lastSignIn')}</th>
                      <th>
                        <span className="sr-only">{t('common.actions')}</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((u) => {
                      const self = u.id === meId
                      // Manager and management accounts: only the CEO acts on them.
                      const locked = !mayManageManagers && u.position !== null && managerPositions.includes(u.position)
                      return (
                        <tr key={u.id}>
                          <td>
                            <div className="who">
                              <span className="avatar" aria-hidden="true">
                                {u.fullName.trim().charAt(0)}
                              </span>
                              <div>
                                <b>
                                  {u.fullName}
                                  {self && <span className="muted"> ({t('users.you')})</span>}
                                </b>
                                <small dir="ltr">{u.email}</small>
                              </div>
                            </div>
                          </td>
                          <td>
                            <span className={u.role === 'Admin' ? 'pill ok' : u.role === 'Staff' ? 'pill info' : 'pill muted'}>
                              {u.position ? t(`positions.${u.position}`) : t(`roles.${u.role}`)}
                            </span>
                            {u.markets && (
                              <small className="muted" style={{ display: 'block', marginTop: 4 }}>
                                {u.markets.length > 0 ? u.markets.map((m) => marketName(m, lang)).join(' · ') : t('markets.none')}
                              </small>
                            )}
                            {u.agentName && (
                              <small className="muted" style={{ display: 'block', marginTop: 4 }}>
                                {u.agentName}
                              </small>
                            )}
                          </td>
                          <td>
                            <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                              {u.isActive ? (
                                <span className="pill info">{t('users.status.active')}</span>
                              ) : (
                                <span className="pill muted">{t('users.status.inactive')}</span>
                              )}
                              {u.lockedUntil && <span className="pill warn">{t('users.status.locked')}</span>}
                              {u.mustChangePassword && (
                                <span className="pill rejected">{t('users.status.mustChange')}</span>
                              )}
                              {u.twoFactorEnabled && <span className="pill ok">{t('users.status.twoFactor')}</span>}
                            </div>
                          </td>
                          <td className="hide-sm">
                            {u.lastSignInAt ? (
                              formatDate(u.lastSignInAt, lang)
                            ) : (
                              <span className="muted">{t('users.neverSignedIn')}</span>
                            )}
                          </td>
                          <td className="act">
                            {locked ? null : (
                            <>
                            <button type="button" className="btn sm" onClick={() => setEditing(u)}>
                              {t('common.edit')}
                            </button>
                            {u.lockedUntil && (
                              <button type="button" className="btn sm" onClick={() => run(u.id, 'unlock')}>
                                {t('users.unlock')}
                              </button>
                            )}
                            {!self && (
                              <>
                                <button
                                  type="button"
                                  className="btn sm"
                                  onClick={() => {
                                    setResetPassword(generatePassword())
                                    setResetProblem(null)
                                    setResetting(u)
                                  }}
                                >
                                  {t('users.resetPassword')}
                                </button>
                                {u.twoFactorEnabled && (
                                  <button type="button" className="btn sm" onClick={() => setResettingTwoFactor(u)}>
                                    {t('users.resetTwoFactor')}
                                  </button>
                                )}
                                {u.isActive ? (
                                  <button type="button" className="btn sm danger" onClick={() => setDeactivating(u)}>
                                    {t('users.deactivate')}
                                  </button>
                                ) : (
                                  <button type="button" className="btn sm" onClick={() => run(u.id, 'activate')}>
                                    {t('users.activate')}
                                  </button>
                                )}
                              </>
                            )}
                            </>
                            )}
                          </td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
              </div>
            )
          }}
        </QueryState>
      </section>

      <UserFormDialog
        open={adding}
        presetAgentId={presetAgentId}
        onClose={closeAdd}
        onCreated={(email, password) => {
          closeAdd()
          setShown({ email, password })
        }}
      />

      <UserFormDialog
        open={editing !== null}
        user={editing ?? undefined}
        isSelf={editing?.id === meId}
        onClose={() => setEditing(null)}
      />

      <Dialog
        open={resetting !== null}
        title={t('users.resetTitle', { name: resetting?.fullName ?? '' })}
        subtitle={t('users.resetBody')}
        submitLabel={t('users.resetPassword')}
        submitting={reset.isPending}
        check={() => ({ newPassword: passwordProblems(resetPassword).length > 0 && t('password.rules') })}
        problem={resetProblem}
        onClose={() => setResetting(null)}
        onSubmit={() => {
          if (!resetting) return
          const target = resetting
          setResetProblem(null)
          reset.mutate(
            { id: target.id, newPassword: resetPassword },
            {
              onSuccess: () => {
                setResetting(null)
                setShown({ email: target.email, password: resetPassword })
              },
              onError: (err) =>
                setResetProblem(
                  err instanceof ApiError && err.code === 'ceo_only'
                    ? { text: t('users.errors.ceoOnly') }
                    : refused(err, t, { newPassword: t('password.rules') }),
                ),
            },
          )
        }}
      >
        <div className="field">
          <span id="reset-label">{t('users.form.tempPassword')}</span>
          <div style={{ display: 'flex', gap: 10 }}>
            <input
              name="newPassword"
              aria-labelledby="reset-label"
              dir="ltr"
              required
              autoComplete="off"
              value={resetPassword}
              onChange={(e) => setResetPassword(e.target.value)}
              style={{ flex: 1, minWidth: 0, fontFamily: 'ui-monospace, monospace' }}
            />
            <button type="button" className="btn" onClick={() => setResetPassword(generatePassword())}>
              {t('users.form.generate')}
            </button>
          </div>
        </div>
      </Dialog>

      <Dialog
        open={deactivating !== null}
        title={t('users.deactivateTitle', { name: deactivating?.fullName ?? '' })}
        subtitle={t('users.deactivateBody')}
        submitLabel={t('users.deactivate')}
        submitting={action.isPending}
        danger
        onClose={() => setDeactivating(null)}
        onSubmit={() => deactivating && run(deactivating.id, 'deactivate', () => setDeactivating(null))}
      />

      <Dialog
        open={resettingTwoFactor !== null}
        title={t('users.resetTwoFactorTitle', { name: resettingTwoFactor?.fullName ?? '' })}
        subtitle={t('users.resetTwoFactorBody')}
        submitLabel={t('users.resetTwoFactor')}
        submitting={action.isPending}
        danger
        onClose={() => setResettingTwoFactor(null)}
        onSubmit={() =>
          resettingTwoFactor && run(resettingTwoFactor.id, 'reset-two-factor', () => setResettingTwoFactor(null))
        }
      />

      <TempPasswordDialog shown={shown} onClose={() => setShown(null)} />
    </>
  )
}
