import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import StatBox from '../../components/StatBox'
import { formatMoneyList } from '../../lib/format'
import { usePortalSummary } from '../../portal/api'
import styles from './PortalHomePage.module.css'

export default function PortalHomePage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const summary = usePortalSummary()

  return (
    <QueryState query={summary}>
      {(s) => (
        <>
          <div className="page-head">
            <div>
              <h1>{t('portal.home.greeting', { name: s.fullName.split(' ')[0] })}</h1>
              <p>{t('portal.home.subtitle')}</p>
            </div>
          </div>

          <div className="boxes three">
            <StatBox
              label={t('agents.stats.missing')}
              value={s.missingReceipts}
              alert={s.missingReceipts > 0}
              note={s.missingReceipts > 0 && <span className="pill warn">{t('portal.home.missingNote')}</span>}
            />
            <StatBox
              label={t('portal.home.commissions')}
              value={formatMoneyList(s.commissionsDue, lang)}
              note={<span className="pill info">{t('agents.profile.dueCount', { count: s.dueCommissionCount })}</span>}
            />
            <StatBox
              label={t('portal.home.students')}
              value={s.studentCount}
              note={<span className="pill muted">{t('agents.profile.newThisMonth', { count: s.newStudentsThisMonth })}</span>}
            />
          </div>

          <div className={styles.sections}>
            <Section
              to="/portal/installments"
              icon="▤"
              title={t('portal.nav.installments')}
              text={t('portal.home.installmentsText')}
              pill={
                s.missingReceipts > 0 ? (
                  <span className="pill warn">{t('portal.home.withoutReceipt', { count: s.missingReceipts })}</span>
                ) : (
                  <span className="pill info">{t('agents.complete')}</span>
                )
              }
            />
            <Section
              to="/portal/documents"
              icon="▢"
              title={t('portal.nav.documents')}
              text={t('portal.home.documentsText')}
              pill={
                s.missingDocuments > 0 && (
                  <span className="pill warn">{t('portal.home.missingDocs', { count: s.missingDocuments })}</span>
                )
              }
            />
            <Section
              to="/portal/commissions"
              icon="↗"
              title={t('portal.nav.commissions')}
              text={t('portal.home.commissionsText')}
              pill={
                s.dueCommissionCount > 0 && (
                  <span className="pill info">
                    {t('portal.home.dueAmount', { amount: formatMoneyList(s.commissionsDue, lang) })}
                  </span>
                )
              }
            />
            <Section to="/portal/report" icon="☰" title={t('portal.nav.report')} text={t('portal.home.reportText')} />
          </div>
        </>
      )}
    </QueryState>
  )
}

function Section({ to, icon, title, text, pill }: { to: string; icon: string; title: string; text: string; pill?: ReactNode }) {
  return (
    <Link to={to} className={styles.section}>
      <span className={styles.icon} aria-hidden="true">
        {icon}
      </span>
      <div>
        <h2>{title}</h2>
        <p>{text}</p>
      </div>
      <span className={styles.end}>
        {pill}
        <span className={styles.chev} aria-hidden="true">
          ›
        </span>
      </span>
    </Link>
  )
}
