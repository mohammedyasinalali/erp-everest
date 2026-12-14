import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { useCancelMyLeave, useMyLeave, usePendingLeave, useRequestLeave } from '../../employees/api'
import { useAuth } from '../../auth/context'
import PendingLeaveCard from './PendingLeaveCard'
import { LeaveTable } from '../../employees/LeaveBits'
import LeaveFormDialog from '../../employees/LeaveFormDialog'
import { ApiError } from '../../lib/api'
import { todayIso } from '../../lib/format'

/** A staff member's own leave: balance, ask for days off, withdraw a request. */
export default function MyLeavePage() {
  const { t } = useTranslation()
  const mine = useMyLeave()
  const request = useRequestLeave()
  const cancel = useCancelMyLeave()
  const [asking, setAsking] = useState(false)
  // A manager reviews their team's requests here (R09-01); management does it on the employees page.
  const isStaff = useAuth().state.user?.role === 'Staff'
  const team = usePendingLeave({ enabled: isStaff })
  const today = todayIso()

  const noRecord = mine.error instanceof ApiError && mine.error.code === 'no_employee_record'

  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('myLeave.title')}</h1>
          <p>{t('myLeave.subtitle')}</p>
        </div>
        {!noRecord && (
          <div className="actions">
            <button type="button" className="btn primary" onClick={() => setAsking(true)}>
              + {t('myLeave.ask')}
            </button>
          </div>
        )}
      </div>

      {isStaff && team.data && (
        <PendingLeaveCard requests={team.data} title={t('myLeave.team')} linkEmployees={false} />
      )}

      {noRecord ? (
        <section className="card">
          <p className="empty">{t('myLeave.noRecord')}</p>
        </section>
      ) : (
        <QueryState query={mine}>
          {(data) => (
            <>
              <div className="boxes three">
                <StatBox
                  label={t('employees.balance.remaining', { year: data.balance.year })}
                  value={t('leave.days', { count: data.balance.remaining })}
                  note={<span className="pill muted">{t('employees.balance.of', { count: data.balance.allowance })}</span>}
                />
                <StatBox label={t('employees.balance.taken')} value={t('leave.days', { count: data.balance.taken })} />
                <StatBox
                  label={t('employees.balance.pending')}
                  value={t('leave.days', { count: data.balance.pending })}
                />
              </div>
              <section className="card">
                <div className="pane-head">
                  <h2 style={{ margin: 0 }}>{t('myLeave.requests')}</h2>
                </div>
                {cancel.isError && (
                  <p className="notice" role="alert">
                    {t('common.saveError')}
                  </p>
                )}
                <LeaveTable
                  rows={data.requests}
                  actions={(r) =>
                    (r.status === 'Pending' || (r.status === 'Approved' && r.startsOn > today)) && (
                      <button
                        type="button"
                        className="btn sm"
                        disabled={cancel.isPending}
                        onClick={() => cancel.mutate(r.id)}
                      >
                        {t('leave.cancel')}
                      </button>
                    )
                  }
                />
              </section>
            </>
          )}
        </QueryState>
      )}

      <LeaveFormDialog
        open={asking}
        title={t('myLeave.ask')}
        subtitle={t('myLeave.askHint')}
        submitLabel={t('myLeave.send')}
        submitting={request.isPending}
        onClose={() => setAsking(false)}
        onSubmit={(input, fail) => request.mutate(input, { onSuccess: () => setAsking(false), onError: fail })}
      />
    </>
  )
}
