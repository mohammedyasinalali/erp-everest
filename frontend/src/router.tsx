import type { ComponentType } from 'react'
import { createBrowserRouter, type RouteObject } from 'react-router'
import RequirePermission, { RequireManager } from './auth/RequirePermission'
import RequireRole from './auth/RequireRole'
import AppLayout from './layouts/AppLayout'
import PortalLayout from './layouts/PortalLayout'
import HomePage from './pages/HomePage'
import ChangePasswordPage from './pages/ChangePasswordPage'
import TwoFactorPage from './pages/TwoFactorPage'
import LoginPage from './pages/LoginPage'
import NotFoundPage from './pages/NotFoundPage'
import PortalHomePage from './pages/portal/PortalHomePage'

/** Load a page's code only when it's first opened (keeps the first download small). */
function page(load: () => Promise<{ default: ComponentType }>) {
  return async () => ({ Component: (await load()).default })
}

export const routes: RouteObject[] = [
  { path: '/login', element: <LoginPage /> },
  { path: '/change-password', element: <ChangePasswordPage /> },
  { path: '/two-factor', element: <TwoFactorPage /> },
  {
    element: <RequireRole roles={['Admin', 'Staff']} />,
    children: [
      {
        element: <AppLayout />,
        children: [
          { index: true, element: <HomePage /> },
          { path: 'tasks', lazy: page(() => import('./pages/tasks/TasksPage')) },
          { path: 'programs', lazy: page(() => import('./pages/programs/ProgramsPage')) },
          { path: 'students', lazy: page(() => import('./pages/students/StudentsPage')) },
          { path: 'students/new', lazy: page(() => import('./pages/students/RegisterStudentPage')) },
          { path: 'students/:id', lazy: page(() => import('./pages/students/StudentProfilePage')) },
          { path: 'students/:id/register', lazy: page(() => import('./pages/students/RegisterStudentPage')) },
          { path: 'applications', lazy: page(() => import('./pages/applications/ApplicationsPage')) },
          { path: 'applications/:id', lazy: page(() => import('./pages/applications/ApplicationPage')) },
          { path: 'agents', lazy: page(() => import('./pages/agents/AgentsPage')) },
          { path: 'agents/:id', lazy: page(() => import('./pages/agents/AgentProfilePage')) },
          {
            element: <RequirePermission permission="agreements.manage" />,
            children: [
            { path: 'partners', lazy: page(() => import('./pages/partners/PartnersPage')) },
            { path: 'partners/:id', lazy: page(() => import('./pages/partners/PartnerPage')) },
            ],
          },
          {
            element: <RequirePermission permission="commissions.manage" />,
            children: [
            { path: 'commissions', lazy: page(() => import('./pages/commissions/CommissionsPage')) },
            { path: 'commissions/:id', lazy: page(() => import('./pages/commissions/CommissionPage')) },
            ],
          },
          {
            element: <RequirePermission permission="commissions.review" />,
            children: [{ path: 'commissions/claims', lazy: page(() => import('./pages/commissions/ClaimsPage')) }],
          },
          {
            element: <RequirePermission permission="grants.view" />,
            children: [
            { path: 'grants', lazy: page(() => import('./pages/grants/GrantsPage')) },
            { path: 'grants/results', lazy: page(() => import('./pages/grants/GrantResultsPage')) },
            { path: 'grants/:id', lazy: page(() => import('./pages/grants/GrantPage')) },
            ],
          },
          {
            element: <RequirePermission permission="services.manage" />,
            children: [
            { path: 'services', lazy: page(() => import('./pages/services/ServicesPage')) },
            ],
          },
          { path: 'attendance', lazy: page(() => import('./pages/attendance/MyAttendancePage')) },
          // Any account can be an employee's manager; the API answers with that person's employees only.
          { path: 'attendance/team', lazy: page(() => import('./pages/attendance/TeamAttendancePage')) },
          { path: 'attendance/employees/:id', lazy: page(() => import('./pages/attendance/EmployeeAttendancePage')) },
          { path: 'disputes', lazy: page(() => import('./pages/disputes/DisputesPage')) },
          {
            element: <RequireManager />,
            children: [
              { path: 'permissions', lazy: page(() => import('./pages/permissions/ExtraPermissionsPage')) },
            ],
          },
          {
            element: <RequirePermission permission="leads.manage" />,
            children: [
            { path: 'sales', lazy: page(() => import('./pages/sales/LeadsPage')) },
            { path: 'sales/:id', lazy: page(() => import('./pages/sales/LeadPage')) },
            ],
          },
          {
            element: <RequirePermission permission="reports.view" />,
            children: [
            { path: 'management', lazy: page(() => import('./pages/reports/ManagementPage')) },
            { path: 'management/:metric', lazy: page(() => import('./pages/reports/MetricPage')) },
            { path: 'reports', lazy: page(() => import('./pages/reports/DailyReportsPage')) },
            { path: 'reports/alerts', lazy: page(() => import('./pages/reports/AlertsPage')) },
            { path: 'reports/:date', lazy: page(() => import('./pages/reports/DailyReportPage')) },
            ],
          },
          // A custody's holder opens their own without the treasury permission; anyone else gets "not found".
          { path: 'treasury/mine', lazy: page(() => import('./pages/treasury/MinePage')) },
          { path: 'treasury/locations/:id', lazy: page(() => import('./pages/treasury/LocationPage')) },
          {
            element: <RequirePermission permission="treasury.view" />,
            children: [
            { path: 'treasury', lazy: page(() => import('./pages/treasury/TreasuryPage')) },
            { path: 'treasury/obligations', lazy: page(() => import('./pages/treasury/ObligationsPage')) },
            { path: 'treasury/obligations/:id', lazy: page(() => import('./pages/treasury/ObligationPage')) },
            { path: 'treasury/assets', lazy: page(() => import('./pages/treasury/AssetsPage')) },
            { path: 'treasury/budgets', lazy: page(() => import('./pages/treasury/BudgetsPage')) },
            { path: 'treasury/budgets/allocation', lazy: page(() => import('./pages/treasury/AllocationPage')) },
            ],
          },
          {
            element: <RequirePermission permission="founder.account" />,
            children: [{ path: 'treasury/founder', lazy: page(() => import('./pages/treasury/FounderPage')) }],
          },
          {
            element: <RequirePermission permission="payroll.manage" />,
            children: [
            { path: 'payroll', lazy: page(() => import('./pages/payroll/PayrollPage')) },
            { path: 'payroll/employees/:id', lazy: page(() => import('./pages/payroll/ContractsPage')) },
            ],
          },
          {
            element: <RequirePermission permission="payroll.approve" />,
            children: [
            { path: 'payroll/approvals', lazy: page(() => import('./pages/payroll/ApprovalsPage')) },
            ],
          },
          { path: 'payroll/mine', lazy: page(() => import('./pages/payroll/MinePage')) },
          { path: 'payroll/payslips/:id', lazy: page(() => import('./pages/payroll/PayslipPage')) },
          { path: 'my-leave', lazy: page(() => import('./pages/employees/MyLeavePage')) },
          { path: 'documents', lazy: page(() => import('./pages/documents/DocumentsPage')) },
          { path: 'documents/agent/:id', lazy: page(() => import('./pages/documents/AgentPaperPage')) },
          { path: 'documents/:id', lazy: page(() => import('./pages/documents/DocumentPage')) },
          { path: 'settings', lazy: page(() => import('./pages/SettingsPage')) },
          {
            element: <RequireRole roles={['Admin']} />,
            children: [
              { path: 'employees', lazy: page(() => import('./pages/employees/EmployeesPage')) },
              { path: 'employees/:id', lazy: page(() => import('./pages/employees/EmployeeProfilePage')) },
            ],
          },
          // The management starts a departure from the employee's page; whoever was given the permission, from here.
          {
            element: <RequirePermission permission="departures.open" />,
            children: [{ path: 'departures/start', lazy: page(() => import('./pages/employees/StartDeparturePage')) }],
          },
          // Given to an employee too, so the permission decides, not the role.
          {
            element: <RequirePermission permission="users.manage" />,
            children: [
              { path: 'users', lazy: page(() => import('./pages/users/UsersPage')) },
            ],
          },
          {
            element: <RequirePermission permission="audit.view" />,
            children: [
            { path: 'audit', lazy: page(() => import('./pages/audit/AuditPage')) },
            ],
          },
          {
            element: <RequirePermission permission="data.import" />,
            children: [
            { path: 'imports', lazy: page(() => import('./pages/imports/ImportsPage')) },
            ],
          },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
  {
    path: '/portal',
    element: <RequireRole roles={['Agent']} />,
    children: [
      {
        element: <PortalLayout />,
        children: [
          { index: true, element: <PortalHomePage /> },
          { path: 'students', lazy: page(() => import('./pages/portal/PortalStudentsPage')) },
          { path: 'students/new', lazy: page(() => import('./pages/portal/PortalRegisterStudentPage')) },
          { path: 'students/:id', lazy: page(() => import('./pages/portal/PortalStudentPage')) },
          { path: 'students/:id/register', lazy: page(() => import('./pages/portal/PortalRegisterStudentPage')) },
          { path: 'applications/:id', lazy: page(() => import('./pages/portal/PortalApplicationPage')) },
          { path: 'installments', lazy: page(() => import('./pages/portal/PortalInstallmentsPage')) },
          { path: 'programs', lazy: page(() => import('./pages/portal/PortalProgramsPage')) },
          { path: 'documents', lazy: page(() => import('./pages/portal/PortalDocumentsPage')) },
          { path: 'commissions', lazy: page(() => import('./pages/portal/PortalCommissionsPage')) },
          { path: 'report', lazy: page(() => import('./pages/portal/PortalReportPage')) },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]

export const router = createBrowserRouter(routes)
