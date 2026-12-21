import type { ComponentType } from 'react'
import { createBrowserRouter, type RouteObject } from 'react-router'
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
          { path: 'partners', lazy: page(() => import('./pages/partners/PartnersPage')) },
          { path: 'partners/:id', lazy: page(() => import('./pages/partners/PartnerPage')) },
          { path: 'commissions', lazy: page(() => import('./pages/commissions/CommissionsPage')) },
          { path: 'commissions/:id', lazy: page(() => import('./pages/commissions/CommissionPage')) },
          { path: 'grants', lazy: page(() => import('./pages/grants/GrantsPage')) },
          { path: 'grants/results', lazy: page(() => import('./pages/grants/GrantResultsPage')) },
          { path: 'grants/:id', lazy: page(() => import('./pages/grants/GrantPage')) },
          { path: 'services', lazy: page(() => import('./pages/services/ServicesPage')) },
          { path: 'disputes', lazy: page(() => import('./pages/disputes/DisputesPage')) },
          { path: 'delegations', lazy: page(() => import('./pages/delegations/DelegationsPage')) },
          { path: 'sales', lazy: page(() => import('./pages/sales/LeadsPage')) },
          { path: 'sales/:id', lazy: page(() => import('./pages/sales/LeadPage')) },
          { path: 'management', lazy: page(() => import('./pages/reports/ManagementPage')) },
          { path: 'management/:metric', lazy: page(() => import('./pages/reports/MetricPage')) },
          { path: 'reports', lazy: page(() => import('./pages/reports/DailyReportsPage')) },
          { path: 'reports/alerts', lazy: page(() => import('./pages/reports/AlertsPage')) },
          { path: 'reports/:date', lazy: page(() => import('./pages/reports/DailyReportPage')) },
          { path: 'treasury', lazy: page(() => import('./pages/treasury/TreasuryPage')) },
          { path: 'treasury/mine', lazy: page(() => import('./pages/treasury/MinePage')) },
          { path: 'treasury/locations/:id', lazy: page(() => import('./pages/treasury/LocationPage')) },
          { path: 'treasury/obligations', lazy: page(() => import('./pages/treasury/ObligationsPage')) },
          { path: 'treasury/obligations/:id', lazy: page(() => import('./pages/treasury/ObligationPage')) },
          { path: 'treasury/budgets', lazy: page(() => import('./pages/treasury/BudgetsPage')) },
          { path: 'treasury/budgets/allocation', lazy: page(() => import('./pages/treasury/AllocationPage')) },
          { path: 'payroll', lazy: page(() => import('./pages/payroll/PayrollPage')) },
          { path: 'payroll/approvals', lazy: page(() => import('./pages/payroll/ApprovalsPage')) },
          { path: 'payroll/mine', lazy: page(() => import('./pages/payroll/MinePage')) },
          { path: 'payroll/employees/:id', lazy: page(() => import('./pages/payroll/ContractsPage')) },
          { path: 'payroll/payslips/:id', lazy: page(() => import('./pages/payroll/PayslipPage')) },
          { path: 'my-leave', lazy: page(() => import('./pages/employees/MyLeavePage')) },
          { path: 'documents', lazy: page(() => import('./pages/documents/DocumentsPage')) },
          { path: 'documents/agent/:id', lazy: page(() => import('./pages/documents/AgentPaperPage')) },
          { path: 'documents/:id', lazy: page(() => import('./pages/documents/DocumentPage')) },
          { path: 'settings', lazy: page(() => import('./pages/SettingsPage')) },
          {
            element: <RequireRole roles={['Admin']} />,
            children: [
              { path: 'users', lazy: page(() => import('./pages/users/UsersPage')) },
              { path: 'employees', lazy: page(() => import('./pages/employees/EmployeesPage')) },
              { path: 'employees/:id', lazy: page(() => import('./pages/employees/EmployeeProfilePage')) },
              { path: 'audit', lazy: page(() => import('./pages/audit/AuditPage')) },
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
