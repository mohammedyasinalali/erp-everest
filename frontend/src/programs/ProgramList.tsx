import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { universityLogoUrl } from './api'
import { fee, programTitle } from './text'
import type { ProgramRow } from './types'

/** Programs laid out like the PDF: logo, university, title with fees, information, status. */
export default function ProgramList({ rows, actions }: { rows: ProgramRow[]; actions?: (row: ProgramRow) => ReactNode }) {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const yesNo = (v: boolean) => (v ? t('programs.yes') : t('programs.no'))

  return (
    <ul className="program-list">
      {rows.map((p) => (
        <li key={p.id} className="program">
          <div className="program-uni">
            {p.universityHasLogo ? (
              <img src={universityLogoUrl(p.universityId)} alt="" loading="lazy" />
            ) : (
              <span className="avatar" aria-hidden="true">
                {p.university.trim().charAt(0)}
              </span>
            )}
            <div>
              <b>{p.university}</b>
              <small>{[p.country, p.city].filter(Boolean).join('، ')}</small>
            </div>
          </div>
          <div className="program-main">
            <h3>{programTitle(t, lang, p)}</h3>
            <dl className="fees">
              <dt>{t('programs.fees.annual')}</dt>
              <dd>
                <span dir="ltr">{fee(p.annualFee, p.currency)}</span> <small>{t('programs.fees.perYear')}</small>
              </dd>
              <dt>{t('programs.fees.advance')}</dt>
              <dd>
                <span dir="ltr">{fee(p.advancePayment, p.currency)}</span>
              </dd>
              <dt>{t('programs.fees.prep')}</dt>
              <dd>
                <span dir="ltr">{fee(p.prepSchool, p.currency)}</span>
              </dd>
              <dt>{t('programs.fees.deposit')}</dt>
              <dd>
                <span dir="ltr">{fee(p.deposit, p.currency)}</span>
              </dd>
              {p.feesNote && (
                <>
                  <dt>{t('programs.fees.note')}</dt>
                  <dd>{p.feesNote}</dd>
                </>
              )}
            </dl>
          </div>
          <dl className="program-info">
            <dt>{t('programs.filter.language')}</dt>
            <dd>{p.languageNote ?? t(`programs.languages.${p.language}`)}</dd>
            <dt>{t('programs.filter.degree')}</dt>
            <dd>{t(`programs.degrees.${p.degree}`)}</dd>
            {p.faculty && (
              <>
                <dt>{t('programs.faculty')}</dt>
                <dd>{p.faculty}</dd>
              </>
            )}
            {p.durationYears !== null && (
              <>
                <dt>{t('programs.duration')}</dt>
                <dd>{t('programs.years', { count: p.durationYears })}</dd>
              </>
            )}
          </dl>
          <div className="program-state">
            <span className={`pill ${p.status === 'QuotaFull' ? 'rejected' : 'ok'}`}>{t(`programs.status.${p.status}`)}</span>
            <small>
              {t('programs.distance')}: {yesNo(p.distance)}
            </small>
            <small>
              {t('programs.evening')}: {yesNo(p.evening)}
            </small>
            {p.thesis !== null && (
              <small>{p.thesis ? t('programs.filter.withThesis') : t('programs.filter.withoutThesis')}</small>
            )}
            {p.notes && <small className="program-notes">{p.notes}</small>}
            {actions?.(p)}
          </div>
        </li>
      ))}
    </ul>
  )
}
