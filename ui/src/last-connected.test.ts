import type { WirelessDevice } from './bridge'
import { byMostRecent, describeLastConnected } from './last-connected'

const NOW = new Date(2026, 10, 30, 0, 10)
const at = (...parts: [number, number, number, number, number]) => new Date(...parts).toISOString()

describe('last connection', () => {
  it.each([
    [at(2026, 10, 30, 0, 5), 'Last connected: today at 00:05'],
    [at(2026, 10, 29, 23, 59), 'Last connected: yesterday at 23:59'],
    [at(2026, 10, 28, 23, 59), 'Last connected: Nov 28, 2026 at 23:59'],
    [at(2025, 5, 22, 13, 21), 'Last connected: Jun 22, 2025 at 13:21'],
    [at(2026, 11, 1, 8, 0), 'Last connected: Dec 1, 2026 at 08:00'],
  ])('%s reads "%s"', (date, expected) => {
    expect(describeLastConnected(date, NOW)).toBe(expected)
  })

  it('does not make up a date the system does not report', () => {
    expect(describeLastConnected(null, NOW)).toBe('No record of a connection')
  })
})

describe('order', () => {
  const device = (id: string, lastConnected: string | null, isConnected = false): WirelessDevice => ({
    id, name: id, kind: 'other', isConnected, canToggle: false, batteryPercent: null, lastConnected,
  })

  it('goes from newest to oldest, connected on top and undated at the end', () => {
    const devices = [
      device('old', '2025-06-22T16:21:00-03:00'),
      device('undated', null),
      device('recent', '2026-11-30T16:01:00-03:00'),
      device('connected', null, true),
      device('time zone', '2026-11-30T18:30:00Z'),
    ]
    expect(devices.toSorted(byMostRecent).map(({ id }) => id)).toEqual([
      'connected', 'recent', 'time zone', 'old', 'undated',
    ])
  })
})
