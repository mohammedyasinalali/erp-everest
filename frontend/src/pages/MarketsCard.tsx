import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { marketName, useMarkets, useSaveMarket, type Market } from '../agents/markets'
import Dialog from '../components/Dialog'
import type { FormProblem } from '../components/Form'
import QueryState from '../components/QueryState'
import { ApiError } from '../lib/api'
import { refused } from '../lib/refusal'

/** The company's markets (R03-02): management adds one, renames it, or closes it to new agents. */
export default function MarketsCard() {
  const { t, i18n } = useTranslation()
  const markets = useMarkets()
  const [editing, setEditing] = useState<Market | 'new' | null>(null)

  return (
    <section className="card" aria-labelledby="settings-markets">
      <div className="pane-head">
        <div>
          <h2 id="settings-markets">{t('markets.title')}</h2>
          <p className="muted" style={{ marginTop: 0 }}>
            {t('markets.subtitle')}
          </p>
        </div>
        <button type="button" className="btn primary" onClick={() => setEditing('new')}>
          + {t('markets.add')}
        </button>
      </div>
      <QueryState query={markets}>
        {(rows) => (
          <div className="table-wrap">
            <table className="data">
              <thead>
                <tr>
                  <th>{t('markets.name')}</th>
                  <th>{t('markets.agents')}</th>
                  <th>{t('markets.employees')}</th>
                  <th>
                    <span className="sr-only">{t('common.actions')}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((m) => (
                  <tr key={m.id}>
                    <td>
                      {marketName(m, i18n.language)} {!m.isActive && <span className="pill muted">{t('markets.closed')}</span>}
                    </td>
                    <td>{m.agents}</td>
                    <td>{m.employees}</td>
                    <td className="act">
                      <button
                        type="button"
                        className="btn sm"
                        aria-label={t('markets.editNamed', { name: marketName(m, i18n.language) })}
                        onClick={() => setEditing(m)}
                      >
                        {t('common.edit')}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </QueryState>
      <MarketDialog market={editing} onClose={() => setEditing(null)} />
    </section>
  )
}

function MarketDialog({ market, onClose }: { market: Market | 'new' | null; onClose: () => void }) {
  const { t } = useTranslation()
  const existing = market && market !== 'new' ? market : undefined
  const save = useSaveMarket(existing?.id)
  const [names, setNames] = useState({ nameAr: '', nameEn: '', nameTr: '' })
  const [isActive, setIsActive] = useState(true)
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const [shown, setShown] = useState<Market | 'new' | null>(null)

  if (market !== shown) {
    setShown(market)
    if (market) {
      setNames({ nameAr: existing?.nameAr ?? '', nameEn: existing?.nameEn ?? '', nameTr: existing?.nameTr ?? '' })
      setIsActive(existing?.isActive ?? true)
      setProblem(null)
    }
  }

  function submit() {
    setProblem(null)
    save.mutate(
      { nameAr: names.nameAr.trim(), nameEn: names.nameEn.trim(), nameTr: names.nameTr.trim(), isActive },
      {
        onSuccess: onClose,
        onError: (err) =>
          setProblem(
            err instanceof ApiError && err.code === 'duplicate_name' && typeof err.details.field === 'string'
              ? { fields: { [err.details.field]: t('markets.duplicate') } }
              : refused(err, t),
          ),
      },
    )
  }

  return (
    <Dialog
      open={market !== null}
      title={existing ? t('markets.editTitle') : t('markets.add')}
      submitLabel={t('common.save')}
      submitting={save.isPending}
      problem={problem}
      onSubmit={submit}
      onClose={onClose}
    >
      {(['nameAr', 'nameEn', 'nameTr'] as const).map((field) => (
        <label className="field" key={field}>
          <span>{t(`markets.${field}`)}</span>
          <input
            name={field}
            required
            dir={field === 'nameAr' ? 'rtl' : 'ltr'}
            maxLength={100}
            value={names[field]}
            onChange={(e) => setNames({ ...names, [field]: e.target.value })}
          />
        </label>
      ))}
      {/* The founder's stays open. */}
      {existing && !existing.isFounder && (
        <div className="field checks">
          <label>
            <input type="checkbox" name="isActive" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
            {t('markets.open')}
          </label>
          <small className="muted">{t('markets.closeHint')}</small>
        </div>
      )}
    </Dialog>
  )
}
