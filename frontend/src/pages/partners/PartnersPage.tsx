import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import Dialog from '../../components/Dialog'
import QueryState from '../../components/QueryState'
import { ApiError } from '../../lib/api'
import { formatDate } from '../../lib/format'
import { useCreatePartner, usePartners } from '../../partners/api'
import type { PartnerKind } from '../../partners/types'
import { useUniversities } from '../../students/api'

/** Universities and intermediary companies that pay Everest, with the version of their agreement in force (R04). */
export default function PartnersPage() {
  const { t, i18n } = useTranslation()
  const partners = usePartners()
  const [adding, setAdding] = useState(false)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('partners.title')}</h1>
          <p>{t('partners.subtitle')}</p>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => setAdding(true)}>
            {t('partners.add')}
          </button>
        </div>
      </div>

      <section className="card">
        <QueryState query={partners}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('partners.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('partners.cols.name')}</th>
                      <th>{t('partners.cols.kind')}</th>
                      <th>{t('partners.cols.inForce')}</th>
                      <th className="hide-sm">{t('partners.cols.country')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((p) => (
                      <tr key={p.id}>
                        <td dir="auto">
                          <Link to={`/partners/${p.id}`}>{p.name}</Link>
                        </td>
                        <td>
                          {t(`partners.kinds.${p.kind}`)}
                          {p.kind === 'Company' && p.activeVersion !== null && (
                            <small className="muted"> · {t('partners.coversCount', { count: p.universities })}</small>
                          )}
                        </td>
                        <td>
                          {p.activeVersion !== null ? (
                            <span className="pill ok">
                              {t('partners.versionSince', {
                                version: p.activeVersion,
                                date: formatDate(p.activeSince!, i18n.language, { withYear: true }),
                              })}
                            </span>
                          ) : (
                            <span className="pill muted">{t('partners.noneInForce')}</span>
                          )}
                          {p.hasDraft && <span className="pill warn"> {t('partners.status.Draft')}</span>}
                        </td>
                        <td className="hide-sm">{p.country}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>

      <AddPartnerDialog open={adding} onClose={() => setAdding(false)} />
    </>
  )
}

function AddPartnerDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const create = useCreatePartner()
  const universities = useUniversities()
  const [kind, setKind] = useState<PartnerKind>('University')
  const [universityId, setUniversityId] = useState('')
  const [name, setName] = useState('')
  const [country, setCountry] = useState('')
  const [contact, setContact] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wasOpen, setWasOpen] = useState(false)

  if (open !== wasOpen) {
    setWasOpen(open)
    if (open) {
      setKind('University')
      setUniversityId('')
      setName('')
      setCountry('')
      setContact('')
      setError(null)
    }
  }

  function submit() {
    if (kind === 'University' && !universityId) return setError(t('partners.errors.chooseUniversity'))
    if (kind === 'Company' && !name.trim()) return setError(t('partners.errors.name'))
    create.mutate(
      kind === 'University'
        ? { kind, universityId, contact: contact || null }
        : { kind, name: name.trim(), country: country.trim() || null, contact: contact || null },
      {
        onSuccess: (p) => {
          onClose()
          void navigate(`/partners/${p.id}`)
        },
        onError: (err) =>
          setError(err instanceof ApiError && err.code === 'university_taken' ? t('partners.errors.universityTaken') : t('common.saveError')),
      },
    )
  }

  return (
    <Dialog open={open} title={t('partners.add')} submitLabel={t('common.save')} submitting={create.isPending} onSubmit={submit} onClose={onClose}>
      <fieldset className="field">
        <legend>{t('partners.cols.kind')}</legend>
        <div className="checks">
          {(['University', 'Company'] as const).map((k) => (
            <label key={k}>
              <input type="radio" name="partner-kind" checked={kind === k} onChange={() => setKind(k)} /> {t(`partners.kinds.${k}`)}
            </label>
          ))}
        </div>
      </fieldset>
      {kind === 'University' ? (
        <label className="field">
          <span>{t('partners.university')}</span>
          <select value={universityId} onChange={(e) => setUniversityId(e.target.value)}>
            <option value="">—</option>
            {(universities.data ?? []).map((u) => (
              <option key={u.id} value={u.id}>
                {u.name}
              </option>
            ))}
          </select>
        </label>
      ) : (
        <>
          <label className="field">
            <span>{t('partners.cols.name')}</span>
            <input maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('partners.cols.country')}</span>
            <input maxLength={100} value={country} onChange={(e) => setCountry(e.target.value)} />
          </label>
        </>
      )}
      <label className="field">
        <span>{t('partners.contact')}</span>
        <input maxLength={300} value={contact} onChange={(e) => setContact(e.target.value)} />
      </label>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </Dialog>
  )
}
