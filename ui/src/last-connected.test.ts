import type { WirelessDevice } from './bridge'
import { byMostRecent, describeLastConnected } from './last-connected'

const NOW = new Date(2026, 10, 30, 0, 10)
const at = (...parts: [number, number, number, number, number]) => new Date(...parts).toISOString()

describe('última conexão', () => {
  it.each([
    [at(2026, 10, 30, 0, 5), 'Última conexão: hoje às 00:05'],
    [at(2026, 10, 29, 23, 59), 'Última conexão: ontem às 23:59'],
    [at(2026, 10, 28, 23, 59), 'Última conexão: 28/11/2026 às 23:59'],
    [at(2025, 5, 22, 13, 21), 'Última conexão: 22/06/2025 às 13:21'],
    [at(2026, 11, 1, 8, 0), 'Última conexão: 01/12/2026 às 08:00'],
  ])('%s vira "%s"', (date, expected) => {
    expect(describeLastConnected(date, NOW)).toBe(expected)
  })

  it('não inventa data quando o sistema não informa', () => {
    expect(describeLastConnected(null, NOW)).toBe('Sem registro de conexão')
  })
})

describe('ordem', () => {
  const device = (id: string, lastConnected: string | null, isConnected = false): WirelessDevice => ({
    id, name: id, kind: 'other', isConnected, canToggle: false, batteryPercent: null, lastConnected,
  })

  it('vai do mais recente ao mais antigo, com conectados no topo e sem data no fim', () => {
    const devices = [
      device('antigo', '2025-06-22T16:21:00-03:00'),
      device('sem data', null),
      device('recente', '2026-11-30T16:01:00-03:00'),
      device('conectado', null, true),
      device('fuso', '2026-11-30T18:30:00Z'),
    ]
    expect(devices.toSorted(byMostRecent).map(({ id }) => id)).toEqual([
      'conectado', 'recente', 'fuso', 'antigo', 'sem data',
    ])
  })
})
