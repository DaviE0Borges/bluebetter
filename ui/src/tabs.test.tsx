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
        deviceSettings: { names: {}, switchOnConnect: [], hiddenAudio: [] },
        platform: { name: 'Windows', audioUsages: ['general'], hasTaskbarStrip: true },
        readyVersion: null,
      })
      const { container } = await openTab('Home', { readPanel })
      expect(container.querySelector('.battery-icon')?.getAttribute('data-level')).toBe(level)
    })
})

describe('reconnecting', () => {
  it('reconnects a connected device from the home tab', async () => {
    const reconnect = vi.fn(async (_deviceId: string) => {})
    const { user } = await openTab('Home', { reconnect })
    await user.click(screen.getByRole('button', { name: 'Reconnect Aurora H1' }))

    expect(reconnect).toHaveBeenCalledExactlyOnceWith('headset')
    expect(screen.queryByRole('button', { name: 'Reconnect Pebble Speaker' })).toBeNull()
  })

  it('says so when the device does not come back', async () => {
    const { user } = await openTab('Home', { reconnect: fail('notConfirmed') })
    await user.click(screen.getByRole('button', { name: 'Reconnect Aurora H1' }))
    expect((await screen.findByRole('alert')).textContent).toContain('did not come back')
  })
})

describe('renaming a device', () => {
  it('saves the trimmed name and shows it', async () => {
    const renameDevice = vi.fn(createDemoBridge(0).renameDevice)
    const { user } = await openTab('Bluetooth', { renameDevice })
    await user.click(screen.getByRole('button', { name: 'Rename Pebble Speaker' }))
    const field = screen.getByRole('textbox', { name: 'Name in BlueBetter' })
    await user.clear(field)
    await user.type(field, '  Desk speaker {Enter}')

    expect(renameDevice).toHaveBeenCalledExactlyOnceWith('speaker', 'Desk speaker')
  })

  it('does not save an empty name', async () => {
    const renameDevice = vi.fn(async () => {})
    const { user } = await openTab('Bluetooth', { renameDevice })
    await user.click(screen.getByRole('button', { name: 'Rename Pebble Speaker' }))
    await user.clear(screen.getByRole('textbox', { name: 'Name in BlueBetter' }))

    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Save' }).disabled).toBe(true)
    expect(screen.getByText(/Use 1 to 40 characters/)).toBeTruthy()
    expect(renameDevice).not.toHaveBeenCalled()
  })

  it('brings back the system name', async () => {
    const renameDevice = vi.fn(async (_deviceId: string, _name: string | null) => {})
    const demo = createDemoBridge(0)
    await demo.renameDevice('speaker', 'Desk speaker')
    const { user } = await openTab('Bluetooth', { readPanel: demo.readPanel, renameDevice })
    await user.click(screen.getByRole('button', { name: 'Rename Desk speaker' }))
    await user.click(screen.getByRole('button', { name: 'Use system name' }))

    expect(renameDevice).toHaveBeenCalledExactlyOnceWith('speaker', null)
  })
})

describe('switching sound on connect', () => {
  it('is offered only for audio devices, and saved per device', async () => {
    const setSwitchOnConnect = vi.fn(async (_deviceId: string, _isOn: boolean) => {})
    const { user } = await openTab('Bluetooth', { setSwitchOnConnect })
    expect(screen.queryByRole('switch', { name: 'Use Swift Mouse for sound when it connects' })).toBeNull()

    await user.click(screen.getByRole('switch', { name: 'Use Pebble Speaker for sound when it connects' }))
    expect(setSwitchOnConnect).toHaveBeenCalledExactlyOnceWith('speaker', true)
  })
})

describe('low battery notification', () => {
  it('can be turned off, and survives restoring the look', async () => {
    const { user } = await openTab('Customize')
    const toggle = () => screen.getByRole<HTMLInputElement>('switch', { name: 'Notify when the battery is low' })
    expect(toggle().checked).toBe(true)
    await user.click(toggle())
    await user.click(screen.getByRole('radio', { name: 'Light' }))
    await user.click(screen.getByRole('button', { name: 'Restore default look' }))

    await waitFor(() => expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Dark' }).checked).toBe(true))
    expect(toggle().checked).toBe(false)
  })
})
