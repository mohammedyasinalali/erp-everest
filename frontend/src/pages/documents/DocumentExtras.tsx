import { useState } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import type { FormProblem } from '../../components/Form'
import QueryState from '../../components/QueryState'
import { useGrant, useGrants, useLinkStudents, useRevokeGrant, useSetSecret, useUnlink } from '../../documents/api'
import type { DocumentDetails } from '../../documents/types'
import { ApiError } from '../../lib/api'
import { endOfCompanyDay, todayIso } from '../../lib/format'
import { refused } from '../../lib/refusal'
import { useAssignees } from '../../tasks/api'

/** The students a document belongs to: one receipt for forty students is one document with forty links (R10-01). */
export function LinksCard({ details }: { details: DocumentDetails }) {
  const { t } = useTranslation()
  const unlink = useUnlink(details.item.id)
  const [adding, setAdding] = useState(false)
  const editable = details.canEdit && !details.archived

  return (
    <section className="card" aria-labelledby="document-links">
      <div className="pane-head">
        <h2 id="document-links">{t('library.links.title', { count: details.links.length })}</h2>
        {editable && (
          <button type="button" className="btn" onClick={() => setAdding(true)}>
            + {t('library.links.add')}
          </button>
        )}
      </div>
      {unlink.isError && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}
      {details.links.length === 0 ? (
        <p className="empty">{t('library.links.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="data">
            <thead>
              <tr>
                <th>{t('library.links.code')}</th>
                <th>{t('library.links.student')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {details.links.map((l) => (
                <tr key={l.id}>
                  <td>
                    <bdi>{l.code}</bdi>
                  </td>
                  <td>
                    <Link to={`/students/${l.targetId}`}>{l.name}</Link>
                  </td>
                  <td>
                    {editable && (
                      <button
                        type="button"
                        className="btn sm"
                        disabled={unlink.isPending}
                        aria-label={t('library.links.removeNamed', { name: l.name })}
                        onClick={() => unlink.mutate(l.id)}
                      >
                        {t('library.links.remove')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <LinkDialog id={details.item.id} open={adding} onClose={() => setAdding(false)} />
    </section>
  )
}

/** As many as the API takes at once. */
const MAX_LINKS = 500

function LinkDialog({ id, open, onClose }: { id: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const link = useLinkStudents(id)
  const [text, setText] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setText('')
      setProblem(null)
    }
  }

  // Pasted from a sheet or typed: one code per line, or separated by commas or spaces.
  const codes = [...new Set(text.split(/[\s,،;]+/).filter(Boolean))]

  function submit() {
    setProblem(null)
    link.mutate(codes, {
      onSuccess: onClose,
      onError: (err) => {
        if (err instanceof ApiError && err.code === 'unknown_codes') {
          const unknown = Array.isArray(err.details.codes) ? (err.details.codes as string[]).join('، ') : ''
          return setProblem({ fields: { codes: t('library.links.unknown', { codes: unknown }) } })
        }
        setProblem(refused(err, t, { codes: t('library.links.count', { max: MAX_LINKS }) }))
      },
    })
  }

  return (
    <Dialog
      open={open}
      title={t('library.links.add')}
      subtitle={t('library.links.hint')}
      submitLabel={t('library.links.submit', { count: codes.length })}
      submitting={link.isPending}
      check={() => ({
        codes: (codes.length === 0 && t('library.links.required')) || (codes.length > MAX_LINKS && t('library.links.count', { max: MAX_LINKS })),
      })}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('library.links.codes')}</span>
        <textarea name="codes" dir="ltr" rows={6} value={text} onChange={(e) => setText(e.target.value)} />
      </label>
    </Dialog>
  )
}

/** The secret archive (R10-02): the CEO alone, and whoever the CEO lets read this one document until a time. */
export function SecretCard({ details }: { details: DocumentDetails }) {
  const { t, i18n } = useTranslation()
  const id = details.item.id
  const setSecret = useSetSecret(id)
  const grants = useGrants(id, details.secret)
  const revoke = useRevokeGrant()
  const [granting, setGranting] = useState(false)
  const when = (iso: string) => new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso))

  return (
    <section className="card" aria-labelledby="document-secret">
      <div className="pane-head">
        <h2 id="document-secret">{t('library.secret.title')}</h2>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginInlineStart: 'auto' }}>
          {details.secret && (
            <button type="button" className="btn" onClick={() => setGranting(true)}>
              + {t('library.secret.grant')}
            </button>
          )}
          <button type="button" className="btn" disabled={setSecret.isPending} onClick={() => setSecret.mutate(!details.secret)}>
            {t(details.secret ? 'library.secret.takeOut' : 'library.secret.putIn')}
          </button>
        </div>
      </div>
      {(setSecret.isError || revoke.isError) && (
        <p className="notice" role="alert">
          {t('common.saveError')}
        </p>
      )}
      <p className="muted">{t(details.secret ? 'library.secret.onText' : 'library.secret.offText')}</p>
      {details.secret && (
        <QueryState query={grants}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('library.secret.noGrants')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('library.secret.person')}</th>
                      <th>{t('library.secret.until')}</th>
                      <th>{t('library.secret.reason')}</th>
                      <th>{t('library.state')}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((g) => (
                      <tr key={g.id}>
                        <td>{g.user.name}</td>
                        <td>{when(g.endsAt)}</td>
                        <td dir="auto">{g.reason ?? '—'}</td>
                        <td>
                          <span className={`pill ${g.inForce ? 'ok' : 'muted'}`}>
                            {t(g.inForce ? 'library.secret.inForce' : g.revokedAt ? 'library.secret.revoked' : 'library.secret.over')}
                          </span>
                        </td>
                        <td>
                          {g.inForce && (
                            <button
                              type="button"
                              className="btn sm"
                              disabled={revoke.isPending}
                              aria-label={t('library.secret.revokeNamed', { name: g.user.name })}
                              onClick={() => revoke.mutate(g.id)}
                            >
                              {t('library.secret.revoke')}
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      )}
      <GrantDialog id={id} open={granting} onClose={() => setGranting(false)} />
    </section>
  )
}

function GrantDialog({ id, open, onClose }: { id: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const grant = useGrant(id)
  const people = useAssignees({ enabled: open })
  const [userId, setUserId] = useState('')
  const [until, setUntil] = useState('')
  const [reason, setReason] = useState('')
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [wasOpen, setWasOpen] = useState(open)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setUserId('')
      setUntil('')
      setReason('')
      setProblem(null)
    }
  }

  function submit() {
    setProblem(null)
    grant.mutate(
      // Until the end of the chosen day.
      { userId, endsAt: endOfCompanyDay(until), reason: reason.trim() || null },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(refused(err, t, { userId: t('library.secret.badPerson'), endsAt: t('library.secret.invalid') })),
      },
    )
  }

  return (
    <Dialog
      open={open}
      title={t('library.secret.grant')}
      subtitle={t('library.secret.grantHint')}
      submitLabel={t('library.secret.grantSubmit')}
      submitting={grant.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      <label className="field">
        <span>{t('library.secret.person')}</span>
        <select name="userId" required value={userId} onChange={(e) => setUserId(e.target.value)}>
          <option value="">{t('library.form.choose')}</option>
          {(people.data ?? []).map((p) => (
            <option key={p.id} value={p.id}>
              {p.name}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('library.secret.untilDay')}</span>
        <input name="endsAt" type="date" required min={todayIso()} value={until} onChange={(e) => setUntil(e.target.value)} />
      </label>
      <label className="field">
        <span>{t('library.secret.reason')}</span>
        <input name="reason" dir="auto" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
    </Dialog>
  )
}
