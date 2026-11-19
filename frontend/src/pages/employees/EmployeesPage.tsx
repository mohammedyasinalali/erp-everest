import { useState } from 'react'
import { useNavigate } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { useEmployees, useEmployeesSummary, usePendingLeave } from '../../employees/api'
import { departments, type Department, type EmployeeListItem, type EmployeeStatus } from '../../employees/types'
import { formatDate } from '../../lib/format'
import EmployeeFormDialog from './EmployeeFormDialog'
import PendingLeaveCard from './PendingLeaveCard'

export default function EmployeesPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [department, setDepartment] = useState<Department | ''>('')
  const [status, setStatus] = useState<EmployeeStatus>('Active')
  const [search, setSearch] = useState('')
  const [adding, setAdding] = useState(false)
  const summary = useEmployeesSummary()
  const pending = usePendingLeave()
  const employees = useEmployees({ department, status, search })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('employees.title')}</h1>
          <p>{t('employees.subtitle')}</p>
        </div>
        <div className="actions">
          <button type="button" className="btn primary" onClick={() => setAdding(true)}>
            + {t('employees.add')}
          </button>
        </div>
      </div>

      {summary.data && (
        <div className="boxes three">
          <StatBox
            label={t('employees.stats.active')}
            value={summary.data.activeEmployees}
            note={
              summary.data.leftEmployees > 0 && (
                <span className="pill muted">{t('employees.stats.left', { count: summary.data.leftEmployees })}</span>
              )
            }
          />
          <StatBox
            label={t('employees.stats.away')}
            value={summary.data.awayToday}
            note={<span className="pill info">{t('employees.stats.awayNote')}</span>}
          />
          <StatBox
            label={t('employees.stats.pending')}
            value={summary.data.pendingRequests}
            alert={summary.data.pendingRequests > 0}
            note={summary.data.pendingRequests > 0 && <span className="pill warn">{t('employees.stats.pendingNote')}</span>}
          />
        </div>
      )}

      {pending.data && <PendingLeaveCard requests={pending.data} />}

      <section className="card">
        <div className="toolbar">
          <input
            type="search"
            className="search"
            placeholder={t('employees.search')}
            aria-label={t('employees.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <select
            className="search"
            style={{ flex: '0 1 200px', minWidth: 160 }}
            aria-label={t('employees.form.department')}
            value={department}
            onChange={(e) => setDepartment(e.target.value as Department | '')}
          >
            <option value="">{t('employees.allDepartments')}</option>
            {departments.map((d) => (
              <option key={d} value={d}>
                {t(`departments.${d}`)}
              </option>
            ))}
          </select>
          <div className="filters" role="group" aria-label={t('employees.statusFilter')}>
            {(['Active', 'Left'] as EmployeeStatus[]).map((s) => (
              <button key={s} type="button" aria-pressed={status === s} onClick={() => setStatus(s)}>
                {t(`employees.filters.${s}`)}
              </button>
            ))}
          </div>
        </div>

        <QueryState query={employees}>
          {(rows) =>
            rows.length === 0 ? (
              <p className="empty">{t('employees.none')}</p>
            ) : (
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('employees.cols.employee')}</th>
                      <th>{t('employees.form.department')}</th>
                      <th>{t('employees.cols.today')}</th>
                      <th className="hide-sm">{t('employees.cols.balance')}</th>
                      <th aria-hidden="true" />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((e) => (
                      <Row key={e.id} employee={e} onOpen={() => void navigate(`/employees/${e.id}`)} />
                    ))}
                  </tbody>
                </table>
              </div>
            )
          }
        </QueryState>
      </section>

      <EmployeeFormDialog
        open={adding}
        onClose={() => setAdding(false)}
        onSaved={(employee) => {
          setAdding(false)
          void navigate(`/employees/${employee.id}`)
        }}
      />
    </>
  )
}

function Row({ employee: e, onOpen }: { employee: EmployeeListItem; onOpen: () => void }) {
  const { t, i18n } = useTranslation()
  return (
    <tr className="clickable" onClick={onOpen}>
      <td>
        <div className="who">
          <span className="avatar" aria-hidden="true">
            {e.fullName.trim().charAt(0)}
          </span>
          <div>
            <a href={`/employees/${e.id}`} onClick={(ev) => ev.preventDefault()}>
              <b>{e.fullName}</b>
            </a>
            <small>{e.jobTitle}</small>
          </div>
        </div>
      </td>
      <td>{t(`departments.${e.department}`)}</td>
      <td>
        {e.status === 'Left' ? (
          <span className="pill muted">{t('employees.status.Left')}</span>
        ) : e.awayToday ? (
          <span className="pill warn">
            {t('employees.awayUntil', {
              type: t(`leave.types.${e.awayToday.type}`),
              date: formatDate(e.awayToday.until, i18n.language),
            })}
          </span>
        ) : (
          <span className="pill info">{t('employees.atWork')}</span>
        )}
        {e.pendingRequests > 0 && (
          <span className="pill rejected" style={{ marginInlineStart: 6 }}>
            {t('employees.pendingCount', { count: e.pendingRequests })}
          </span>
        )}
      </td>
      <td className="hide-sm">{t('leave.days', { count: e.annualLeaveRemaining })}</td>
      <td className="chev" aria-hidden="true">
        ›
      </td>
    </tr>
  )
}
