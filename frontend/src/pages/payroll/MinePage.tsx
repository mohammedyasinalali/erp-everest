import { Link } from 'react-router'
import { useTranslation } from 'react-i18next'
import QueryState from '../../components/QueryState'
import { formatDate, formatMoney, formatMonth } from '../../lib/format'
import { useMyPayslips } from '../../payroll/api'

/** The signed-in employee's own payslips, and nobody else's (R09-03, R09-05). */
export default function MinePage() {
  const { t, i18n } = useTranslation()
  const lang = i18n.language
  const query = useMyPayslips()
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t('payroll.mine.title')}</h1>
          <p>{t('payroll.mine.subtitle')}</p>
        </div>
      </div>
      <QueryState query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="empty card">{t('payroll.mine.none')}</p>
          ) : (
            <section className="card">
              <div className="table-wrap">
                <table className="data">
                  <thead>
                    <tr>
                      <th>{t('payroll.month')}</th>
                      <th>{t('payroll.net')}</th>
                      <th>{t('payroll.paid')}</th>
                      <th>{t('payroll.dueOn')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((p) => {
                      const [y, m] = p.month.split('-').map(Number)
                      return (
                        <tr key={p.id}>
                          <td>
                            <Link to={`/payroll/payslips/${p.id}`}>{formatMonth(y, m, lang)}</Link>
                          </td>
                          <td dir="ltr">{formatMoney({ amount: p.net, currency: p.currency }, lang)}</td>
                          <td dir="ltr">{formatMoney({ amount: p.paid, currency: p.currency }, lang)}</td>
                          <td>{formatDate(p.dueOn, lang, { withYear: true })}</td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
              </div>
            </section>
          )
        }
      </QueryState>
    </>
  )
}
