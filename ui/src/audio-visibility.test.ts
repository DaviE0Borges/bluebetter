import { splitByVisibility } from './audio-visibility'
import type { AudioDevice } from './bridge'

const output = (id: string, defaultFor: AudioDevice['defaultFor'] = []): AudioDevice =>
  ({ id, name: id, flow: 'output', defaultFor })

describe('audio visibility', () => {
  it('leaves hidden endpoints out, keeping the order', () => {
    const { shown, hidden } = splitByVisibility([output('a'), output('b'), output('c')], ['b'])
    expect(shown.map((device) => device.id)).toEqual(['a', 'c'])
    expect(hidden.map((device) => device.id)).toEqual(['b'])
  })

  it('keeps a hidden endpoint on screen while it is a default', () => {
    const { shown, hidden } = splitByVisibility([output('a', ['communications']), output('b')], ['a'])
    expect(shown.map((device) => device.id)).toEqual(['a', 'b'])
    expect(hidden).toEqual([])
  })

  it('ignores hidden ids of endpoints that are not there', () => {
    expect(splitByVisibility([output('a')], ['gone']).hidden).toEqual([])
  })
})
