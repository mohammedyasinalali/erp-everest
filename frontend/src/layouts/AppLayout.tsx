import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useAuth } from '../auth/context'
import { can, isManager } from '../auth/types'
import QuickSearch from '../components/QuickSearch'
import { api } from '../lib/api'
import Shell, { NavGroup } from './Shell'

/** Shell for company users (Admin and Staff). */
export default function AppLayout() {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const isAdmin = state.user?.role === 'Admin'
  const handoverUntil = state.user?.handoverUntil
  // What needs attention, next to the menu items; refreshed every minute.
  const counts = useQuery({
    queryKey: ['nav-counts'],
    queryFn: ({ signal }) =>
      api.get<{
        receiptsToReview: number
        studentsMissingReceipts: number
        leaveRequests: number | null
        myTasks: number
        /** null: manages no employee. */
        attendanceRequests: number | null
      }>('/nav/counts', { signal }),
    refetchInterval: 60_000,
  })
  const c = counts.data

  const workLinks = [
    { to: '/', key: 'nav.home', end: true },
    { to: '/tasks', key: 'nav.tasks', badge: c?.myTasks, badgeLabel: t('nav.badges.tasks', { count: c?.myTasks ?? 0 }) },
    { to: '/attendance', key: 'nav.myAttendance', end: true },
    { to: '/my-leave', key: 'nav.myLeave' },
    { to: '/payroll/mine', key: 'nav.myPayslips' },
  ]

  // HR records are admin-only; staff manage their own leave from "my leave".
  const managementLinks = [
    {
      to: '/students',
      key: 'nav.students',
      badge: c?.studentsMissingReceipts,
      badgeLabel: t('nav.badges.missing', { count: c?.studentsMissingReceipts ?? 0 }),
    },
    { to: '/applications', key: 'nav.applications' },
    { to: '/programs', key: 'nav.programs' },
    ...(can(state.user, 'reports.view') ? [{ to: '/management', key: 'nav.dashboard' }] : []),
    ...(can(state.user, 'treasury.view')
      ? [{ to: '/treasury', key: 'nav.treasury' }]
      : state.user?.holdsCash
        ? [{ to: '/treasury/mine', key: 'nav.myCustody' }]
        : []),
    ...(can(state.user, 'payroll.manage') ? [{ to: '/payroll', key: 'nav.payroll', end: true }] : []),
    ...(can(state.user, 'agreements.manage') ? [{ to: '/partners', key: 'nav.partners' }] : []),
    ...(can(state.user, 'commissions.manage') ? [{ to: '/commissions', key: 'nav.commissions' }] : []),
    ...(can(state.user, 'grants.view') ? [{ to: '/grants', key: 'nav.grants' }] : []),
    ...(can(state.user, 'services.manage') ? [{ to: '/services', key: 'nav.services' }] : []),
    ...(can(state.user, 'leads.manage') ? [{ to: '/sales', key: 'nav.sales' }] : []),
    ...(can(state.user, 'agents.approve_transfer') || (state.user?.position === 'SalesManager' && !handoverUntil)
      ? [{ to: '/disputes', key: 'nav.disputes' }]
      : []),
    {
      to: '/agents',
      key: 'nav.agents',
      badge: c?.receiptsToReview,
      badgeLabel: t('nav.badges.review', { count: c?.receiptsToReview ?? 0 }),
    },
    ...(isAdmin
      ? [
          {
            to: '/employees',
            key: 'nav.employees',
            badge: c?.leaveRequests ?? undefined,
            badgeLabel: t('nav.badges.leave', { count: c?.leaveRequests ?? 0 }),
          },
        ]
      : []),
    // The management starts one from the employee's page.
    ...(!isAdmin && can(state.user, 'departures.open') ? [{ to: '/departures/start', key: 'nav.startDeparture' }] : []),
    // Whoever manages an employee, whatever their position.
    ...(typeof c?.attendanceRequests === 'number'
      ? [
          {
            to: '/attendance/team',
            key: 'nav.attendance',
            badge: c.attendanceRequests,
            badgeLabel: t('nav.badges.attendance', { count: c.attendanceRequests }),
          },
        ]
      : []),
    { to: '/documents', key: 'nav.documents' },
  ]

  const systemLinks = [
    ...(can(state.user, 'users.manage') ? [{ to: '/users', key: 'nav.users' }] : []),
    ...(can(state.user, 'audit.view') ? [{ to: '/audit', key: 'nav.audit' }] : []),
    ...(isManager(state.user) ? [{ to: '/permissions', key: 'nav.extraPermissions' }] : []),
    ...(can(state.user, 'data.import') ? [{ to: '/imports', key: 'nav.imports' }] : []),
    { to: '/settings', key: 'nav.settings' },
  ]

  return (
    <Shell
      search={<QuickSearch />}
      notice={
        // R09-04: a leaving employee's account, kept narrow until the handover is over.
        handoverUntil && (
          <div className="banner" role="status">
            <span>
              {t('handover.banner', {
                date: new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(handoverUntil)),
              })}
            </span>
          </div>
        )
      }
      nav={
        <>
          <NavGroup title={t('nav.work')} items={workLinks} />
          <NavGroup title={t('nav.management')} items={managementLinks} />
          <NavGroup title={t('nav.system')} items={systemLinks} />
        </>
      }
    />
  )
}
