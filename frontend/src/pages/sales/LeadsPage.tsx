import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../../auth/context'
import { can } from '../../auth/types'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatDate, todayIso } from '../../lib/format'
import { useCreateLead, useLeads } from '../../sales/api'
import { leadPill, offerPill, type LeadView } from '../../sales/types'
import LeadFormDialog from './LeadFormDialog'

/** Sales inquiries (R02-01): the consultant's own, or everyone's for the sales manager. */
export default function LeadsPage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const navigate = useNavigate()
  const { state } = useAuth()
  const seesAll = can(state.user, 'leads.all')
  const views: LeadView[] = seesAll ? ['open', 'mine', 'followups', 'offers', 'all'] : ['open', 'followups', 'offers', 'all']
  const [params] = useSearchParams()
  const linked = params.get('view') as LeadView | null
  const [view, setView] = useState<LeadView>(linked && views.includes(linked) ? linked : 'open')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [adding, setAdding] = useState(false)
  const query = useLeads(view, search, page)
  const create = useCreateLead()
  const today = todayIso()

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('sales.title')}</h1>
          <p>{seesAll ? t('sales.subtitleAll') : t('sales.subtitleMine')}</p>
        </div>
        <button type="button" className="btn primary" onClick={() => setAdding(true)}>
          {t('sales.add')}
        </button>
      </div>

      {query.data && (
        <div className="boxes">
          <StatBox label={t('sales.stats.followUps')} value={query.data.followUpsDue} alert={query.data.followUpsDue > 0} />
          <StatBox label={t('sales.stats.offers')} value={query.data.offersPending} alert={seesAll && query.data.offersPending > 0} />
        </div>
      )}

      <section className="card">
        <div className="tabs" role="tablist">
          {views.map((v) => (
            <button
              key={v}
              type="button"
              role="tab"
              aria-selected={view === v}
              onClick={() => {
                setView(v)
                setPage(1)
              }}
            >
              {t(`sales.views.${v}`)}
            </button>
          ))}
        </div>
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('sales.searchHint')}
            aria-label={t('sales.searchHint')}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value)
              setPage(1)
            }}
          />
        </div>
        <QueryState query={query}>
          {(data) =>
            data.items.length === 0 ? (
              <p className="empty">{t('sales.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('sales.fields.name')}</th>
                      <th className="hide-sm">{t('sales.fields.source')}</th>
                      <th>{t('sales.fields.status')}</th>
                      <th>{t('sales.fields.followUpOn')}</th>
                      {seesAll && <th className="hide-sm">{t('sales.fields.consultant')}</th>}
                    </tr>
                  </thead>
                  <tbody>
                    {data.items.map((l) => (
                      <tr key={l.id}>
                        <td>
                          <Link to={`/sales/${l.id}`}>{l.fullName}</Link>
                          <div>
                            <small className="muted" dir="ltr">
                              {l.phone}
                            </small>
                          </div>
                        </td>
                        <td className="hide-sm">
                          {t(`sales.source.${l.source}`)}
                          {!l.isAttributed && (
                            <div>
                              <small className="muted">{t('sales.unattributed')}</small>
                            </div>
                          )}
                        </td>
                        <td>
                          <span className={`pill ${leadPill[l.status]}`}>{t(`sales.status.${l.status}`)}</span>
                          {l.offerStatus && l.offerStatus !== 'Approved' && (
                            <div>
                              <span className={`pill ${offerPill[l.offerStatus]}`}>{t(`sales.offer.status.${l.offerStatus}`)}</span>
                            </div>
                          )}
                          {l.offerExpired && (
                            <div>
                              <span className="pill danger">{t('sales.offer.expiredPill')}</span>
                            </div>
                          )}
                        </td>
                        <td className={l.followUpOn && l.followUpOn <= today ? 'danger-text' : undefined}>
                          {l.followUpOn ? formatDate(l.followUpOn, lang) : '—'}
                        </td>
                        {seesAll && <td className="hide-sm">{l.consultant.name}</td>}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
        {query.data && query.data.total > query.data.pageSize && (
          <div className="pager">
            <button type="button" className="btn sm" disabled={page === 1} onClick={() => setPage(page - 1)}>
              {t('programs.previous')}
            </button>
            <button
              type="button"
              className="btn sm"
              disabled={page * query.data.pageSize >= query.data.total}
              onClick={() => setPage(page + 1)}
            >
              {t('programs.next')}
            </button>
          </div>
        )}
      </section>

      <LeadFormDialog
        open={adding}
        canReassign={seesAll}
        saving={create.isPending}
        onClose={() => setAdding(false)}
        onSave={(body, onError) => create.mutate(body, { onSuccess: (lead) => navigate(`/sales/${lead.id}`), onError })}
      />
    </>
  )
}
