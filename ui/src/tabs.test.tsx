import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import { DEFAULT_PREFERENCES, type Bridge, type BridgeEvents, type Preferences } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { contrast, readable } from './theme'
import { createQueryClient } from './use-panel'

const openTab = async (name: string, overrides: Partial<Bridge> = {}) => {
  let events: BridgeEvents | undefined
  const demo = createDemoBridge(0)
  const bridge: Bridge = {
    ...demo,
    subscribe: (listener) => {
      events = listener
      demo.subscribe(listener)
    },
    ...overrides,
  }
  const { container } = render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  const user = userEvent.setup()
  await user.click(await screen.findByRole('tab', { name }))
  return { user, container, events: () => events }
}

const fail = (reason: string) => async () => {
  throw new Error(reason)
}

beforeEach(() => void vi.spyOn(console, 'error').mockImplementation(() => {}))
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

describe('customize', () => {
  it('applies and saves light mode right away', async () => {
    const savePreferences = vi.fn(async (_preferences: Preferences) => {})
    const { user, container } = await openTab('Customize', { savePreferences })
    await user.click(screen.getByRole('radio', { name: 'Light' }))

    expect(savePreferences).toHaveBeenCalledWith({ ...DEFAULT_PREFERENCES, theme: 'light' })
    expect(container.querySelector('style')?.textContent).toContain('color-scheme: ')
  })

  it('changes the accent color without touching the calls color', async () => {
    const { user, container } = await openTab('Customize')
    await user.click(screen.getByRole('radio', { name: 'Accent color: Violet' }))

    await waitFor(() => expect(container.querySelector('style')?.textContent).toContain('--outline: light-dark(#a98bff, #a98bff)'))
    expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Calls color: Terracotta' }).checked).toBe(true)
  })

  it('changes the logo waves along with the accent color', async () => {
    const { user, container } = await openTab('Customize')
    const wave = () => /--logo-wave: ([^;]+)/.exec(container.querySelector('style')?.textContent ?? '')?.[1]
    expect(wave()).toBe('light-dark(#4f7fb8, #8fc1d9)')
    await user.click(screen.getByRole('radio', { name: 'Accent color: Violet' }))
    await waitFor(() => expect(wave()).toContain('#a98bff)'))
  })

  it('only saves a complete color code', async () => {
    const savePreferences = vi.fn(async (_preferences: Preferences) => {})
    const { user } = await openTab('Customize', { savePreferences })
    const field = screen.getByRole('textbox', { name: 'Accent color: color code' })
    await user.clear(field)
    await user.type(field, '#12ab')
    expect(savePreferences).not.toHaveBeenCalled()
    expect(screen.getByText(/Use the #rrggbb format/)).toBeTruthy()

    await user.type(field, 'EF')
    expect(savePreferences).toHaveBeenCalledExactlyOnceWith({ ...DEFAULT_PREFERENCES, accentColor: '#12abef' })
  })

  it('ends on the last value when dragging a slider', async () => {
    const saved: number[] = []
    await openTab('Customize', { savePreferences: async ({ cornerRadius }) => void saved.push(cornerRadius) })
    const slider = screen.getByRole('slider', { name: /Corner rounding/ })
    for (const value of [20, 15, 8]) fireEvent.change(slider, { target: { value } })
    await waitFor(() => expect(saved).toEqual([20, 15, 8]))
  })

  it('reports and undoes a failed save', async () => {
    const { user } = await openTab('Customize', { savePreferences: fail('unexpected') })
    await user.click(screen.getByRole('radio', { name: 'Light' }))

    expect((await screen.findByRole('alert')).textContent).toContain('were not saved')
    await waitFor(() => expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Dark' }).checked).toBe(true))
  })

  it('restores the look without touching start with Windows', async () => {
    const { user } = await openTab('Customize')
    await user.click(screen.getByRole('switch', { name: 'Start with Windows' }))
    await user.click(screen.getByRole('radio', { name: 'Light' }))
    await user.click(screen.getByRole('button', { name: 'Restore default look' }))

    await waitFor(() => expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Dark' }).checked).toBe(true))
    expect(screen.getByRole<HTMLInputElement>('switch', { name: 'Start with Windows' }).checked).toBe(true)
  })

  it.each(['#ffffff', '#000000', '#ff7a1a', '#ffc233', '#0000ff'])('keeps text readable with %s', (color) => {
    expect(contrast(readable(color, 'dark'), '#1c314e')).toBeGreaterThanOrEqual(4.5)
    expect(contrast(readable(color, 'light'), '#ebe3d2')).toBeGreaterThanOrEqual(4.5)
  })
})

describe('removing a device', () => {
  it('removes nothing on the first click', async () => {
    const unpair = vi.fn(async () => {})
    const { user } = await openTab('Bluetooth', { unpair })
    await user.click(screen.getByRole('button', { name: 'Remove Pebble Speaker' }))
    expect(unpair).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'Keep' }))
    expect(unpair).not.toHaveBeenCalled()
    expect(screen.getByRole('button', { name: 'Remove Pebble Speaker' })).toBeTruthy()
  })

  it('removes only the chosen one, after confirming', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Remove Pebble Speaker' }))
    await user.click(screen.getByRole('button', { name: 'Remove Pebble Speaker for good' }))

    await waitFor(() => expect(screen.queryByText('Pebble Speaker')).toBeNull())
    expect(screen.getByText('Aurora H1')).toBeTruthy()
  })

  it('shows the last connection only for disconnected devices', async () => {
    await openTab('Bluetooth')
    expect(screen.getByText('Last connected: Sep 16, 2026 at', { exact: false })).toBeTruthy()
    expect(screen.getByText('Connected now')).toBeTruthy()
    expect(screen.queryByText('No record of a connection')).toBeNull()
  })

  it('warns that the device is in use', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Remove Aurora H1' }))
    expect(screen.getByText(/is in use/)).toBeTruthy()
  })

  it('keeps it listed and reports an unconfirmed removal', async () => {
    const { user } = await openTab('Bluetooth', { unpair: fail('notConfirmed') })
    await user.click(screen.getByRole('button', { name: 'Remove Pebble Speaker' }))
    await user.click(screen.getByRole('button', { name: 'Remove Pebble Speaker for good' }))
    expect((await screen.findByRole('alert')).textContent).toContain('did not confirm the removal')
    expect(screen.getByText('Pebble Speaker')).toBeTruthy()
  })
})

describe('adding a device', () => {
  it('searches, lists and pairs', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Search' }))
    await user.click(await screen.findByRole('button', { name: 'Pair Keyboard K1' }))

    expect((await screen.findByRole('status')).textContent).toContain('paired')
    expect(await screen.findByRole('button', { name: 'Remove Keyboard K1' })).toBeTruthy()
  })

  it.each([['It matches', true], ['It does not match', false]] as const)('answers the code: %s', async (button, expected) => {
    const answerPairing = vi.fn(async (_isAccepted: boolean) => {})
    const { user, events } = await openTab('Bluetooth', { answerPairing })
    events()?.pairingPrompt({ deviceName: 'Headset', pin: '012345', needsAnswer: true })

    expect(await screen.findByText('012345')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: button }))
    expect(answerPairing).toHaveBeenCalledWith(expected)
    await waitFor(() => expect(screen.queryByText('012345')).toBeNull())
  })

  it.each([
    ['refused', /refused/],
    ['unreachable', /did not respond/],
    ['notSupported', /Bluetooth settings/],
    ['anything else', /failed/],
  ])('explains the %s failure', async (reason, text) => {
    const { user } = await openTab('Bluetooth', { pair: fail(reason) })
    await user.click(screen.getByRole('button', { name: 'Search' }))
    await user.click(await screen.findByRole('button', { name: /^Pair/ }))
    expect((await screen.findByRole('alert')).textContent).toMatch(text)
  })
})

describe('battery', () => {
  it.each([[19, 'low'], [20, 'medium'], [49, 'medium'], [50, 'good'], [0, 'low'], [100, 'good']])(
    'at %i%% is %s', async (batteryPercent, level) => {
      const readPanel = async () => ({
        audio: [],
        wireless: [{ id: 'x', name: 'X', kind: 'mouse', isConnected: true, canToggle: false, batteryPercent, lastConnected: null }],
        preferences: DEFAULT_PREFERENCES,
        platform: { name: 'Windows', audioUsages: ['general'], hasTaskbarStrip: true },
        readyVersion: null,
      })
      const { container } = await openTab('Home', { readPanel })
      expect(container.querySelector('.battery-icon')?.getAttribute('data-level')).toBe(level)
    })
})
