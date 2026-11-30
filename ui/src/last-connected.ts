import type { WirelessDevice } from './bridge'

const DAY_MS = 86_400_000
const DAY_LABELS: Record<number, string> = { 0: 'hoje', 1: 'ontem' }

const time = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit' })
const day = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric' })

const startOfDay = (date: Date) => new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime()

export const describeLastConnected = (lastConnected: string | null, now = new Date()) => {
  if (lastConnected === null) return 'Sem registro de conexão'

  const date = new Date(lastConnected)
  // Arredonda: dias com mudança de horário de verão não têm 24 horas.
  const daysAgo = Math.round((startOfDay(now) - startOfDay(date)) / DAY_MS)
  const label = DAY_LABELS[daysAgo] ?? day.format(date)
  return `Última conexão: ${label} às ${time.format(date)}`
}

const recency = ({ isConnected, lastConnected }: WirelessDevice) => {
  if (isConnected) return Number.MAX_VALUE
  return lastConnected === null ? 0 : Date.parse(lastConnected)
}

/** Conectados primeiro, depois do mais recente ao mais antigo; sem data por último. */
export const byMostRecent = (first: WirelessDevice, second: WirelessDevice) => recency(second) - recency(first)
