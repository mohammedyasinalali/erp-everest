import type { AgentPortfolio } from './types'

/** A market manager's own market: agents they add go there (R03-02). */
export function marketOf(position: string | null | undefined): AgentPortfolio | null {
  return position === 'ArabMarketManager' ? 'Arab' : position === 'IranianMarketManager' ? 'Iranian' : null
}
