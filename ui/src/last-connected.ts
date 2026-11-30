import type { WirelessDevice } from './bridge'

const DAY_MS = 86_400_000
const DAY_LABELS: Record<number, string> = { 0: 'today', 1: 'yesterday' }

const time = new Intl.DateTimeFormat('en-US', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const day = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium' })

const startOfDay = (date: Date) => new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime()

export const describeLastConnected = (lastConnected: string | null, now = new Date()) => {
  if (lastConnected === null) return 'No record of a connection'

  const date = new Date(lastConnected)
  // Rounded: days with a daylight saving change are not 24 hours long.
  const daysAgo = Math.round((startOfDay(now) - startOfDay(date)) / DAY_MS)
  const label = DAY_LABELS[daysAgo] ?? day.format(date)
  return `Last connected: ${label} at ${time.format(date)}`
}

const recency = ({ isConnected, lastConnected }: WirelessDevice) => {
  if (isConnected) return Number.MAX_VALUE
  return lastConnected === null ? 0 : Date.parse(lastConnected)
}

/** Connected first, then newest to oldest; undated last. */
export const byMostRecent = (first: WirelessDevice, second: WirelessDevice) => recency(second) - recency(first)
