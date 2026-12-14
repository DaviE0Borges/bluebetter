import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import type { Bridge, Panel } from './bridge'
import { DEFAULT_PREFERENCES } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { createQueryClient } from './use-panel'

const renderWith = async (overrides: Partial<Bridge> = {}) => {
  const bridge = { ...createDemoBridge(0), ...overrides }
  render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  await waitFor(() => expect(screen.queryByText('Reading devices…')).toBeNull())
  return userEvent.setup()
}

const isPlugged = (label: RegExp) => screen.getByRole<HTMLInputElement>('radio', { name: label }).checked
const fail = async () => {
  throw new Error('refused')
}

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

describe('audio switching', () => {
  it('moves only the chosen cable', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('radio', { name: /^Calls: .*Built-in/ }))

    await waitFor(() => expect(isPlugged(/^Calls: .*Built-in/)).toBe(true))
    expect(isPlugged(/^Calls: .*Virtual/)).toBe(false)
    expect(isPlugged(/^Sound: .*Aurora/)).toBe(true)
  })

  it('keeps the cable in place until the system confirms', async () => {
    const user = await renderWith({ switchDefault: () => new Promise(() => {}) })
    await user.click(screen.getByRole('radio', { name: /^Sound: .*Built-in/ }))

    expect(isPlugged(/^Sound: .*Aurora/)).toBe(true)
    expect(isPlugged(/^Sound: .*Built-in/)).toBe(false)
  })

  it('shows the failure and does not move the cable', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const user = await renderWith({ switchDefault: fail })
    await user.click(screen.getByRole('radio', { name: /^Sound: .*Built-in/ }))

    expect((await screen.findByRole('alert')).textContent).toContain('did not confirm the switch')
    expect(isPlugged(/^Sound: .*Aurora/)).toBe(true)
  })

  it('hides an output and brings it back', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('button', { name: 'Hide Monitor (Display Audio)' }))

    await waitFor(() => expect(screen.queryByRole('radio', { name: /^Sound: .*Display Audio/ })).toBeNull())
    await user.click(screen.getByRole('button', { name: 'Hidden (2)' }))
    await user.click(screen.getByRole('button', { name: 'Show Monitor (Display Audio)' }))
    expect(await screen.findByRole('radio', { name: /^Sound: .*Display Audio/ })).toBeTruthy()
  })

  it('keeps a hidden output on screen while it is a default', async () => {
    const readPanel = async () => {
      const panel = await createDemoBridge(0).readPanel() as Panel
      return { ...panel, deviceSettings: { ...panel.deviceSettings, hiddenAudio: ['o1'] } }
    }
    await renderWith({ readPanel })

    expect(isPlugged(/^Sound: .*Aurora/)).toBe(true)
    expect(screen.queryByRole('button', { name: 'Hide Headphones (Aurora H1)' })).toBeNull()
  })

  it('keeps microphones apart from outputs', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('radio', { name: 'Microphone' }))

    expect(isPlugged(/^Recording: .*Desk Mic/)).toBe(true)
    expect(screen.queryByRole('radio', { name: /Built-in/ })).toBeNull()
  })
})

describe('devices', () => {
  it('disconnects and updates the state', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('button', { name: 'Disconnect Aurora H1' }))

    expect(await screen.findByRole('button', { name: 'Connect Aurora H1' })).toBeTruthy()
  })

  it('says when the battery reading is old', async () => {
    await renderWith()
    expect(screen.getByText('Last known battery: 100%')).toBeTruthy()
    expect(screen.getByText('Battery at 60%')).toBeTruthy()
  })

  it('tucks away devices that only connect on their own, with no connect button', async () => {
    const user = await renderWith()
    const toggle = screen.getByRole('button', { name: 'Other paired devices (2)' })
    const content = document.getElementById(toggle.getAttribute('aria-controls') ?? '')
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    expect(content?.hasAttribute('inert')).toBe(true)
    expect(screen.queryByRole('button', { name: /Swift/, hidden: true })).toBeNull()

    await user.click(toggle)
    expect(toggle.getAttribute('aria-expanded')).toBe('true')
    expect(content?.hasAttribute('inert')).toBe(false)

    await user.click(toggle)
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    expect(content?.hasAttribute('inert')).toBe(true)
  })

  it('explains a failed connection', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const user = await renderWith({ setConnected: fail })
    await user.click(screen.getByRole('button', { name: 'Connect Pebble Speaker' }))

    expect((await screen.findByRole('alert')).textContent).toContain('did not respond')
  })
})

describe('reading', () => {
  it('rejects data outside the contract and recovers on retry', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const demo = createDemoBridge(0)
    const readPanel = vi.fn(demo.readPanel).mockResolvedValueOnce({ audio: 'x' })
    const user = await renderWith({ readPanel })

    await user.click(await screen.findByRole('button', { name: 'Read again' }))
    expect(await screen.findByRole('radio', { name: /^Sound: .*Aurora/ })).toBeTruthy()
  })

  it('gives directions when there are no devices', async () => {
    await renderWith({ readPanel: async () => ({ audio: [], wireless: [], preferences: DEFAULT_PREFERENCES, deviceSettings: { names: {}, switchOnConnect: [], hiddenAudio: [] }, platform: { name: 'Windows', audioUsages: ['general'], hasTaskbarStrip: true }, readyVersion: null }) })
    expect(screen.getByText(/No paired devices/)).toBeTruthy()
    expect(screen.getByText(/No active device/)).toBeTruthy()
  })
})
