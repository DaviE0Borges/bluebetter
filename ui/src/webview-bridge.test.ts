import messages from '../../contracts/messages.json'
import requests from '../../contracts/requests.json'
import { DEFAULT_PREFERENCES } from './bridge'
import { createWebViewBridge, messageSchema, type WebViewHost } from './webview-bridge'

const createHost = () => {
  const sent: unknown[] = []
  const listeners: ((event: { data: unknown }) => void)[] = []
  const host: WebViewHost = {
    postMessage: (message) => sent.push(JSON.parse(message)),
    addEventListener: (_type, listener) => listeners.push(listener),
  }
  return { host, sent, receive: (data: unknown) => listeners.forEach((listener) => listener({ data })) }
}

afterEach(() => {
  vi.useRealTimers()
  vi.restoreAllMocks()
})

describe('contract with the app', () => {
  it('accepts every message the app sends, losing no fields', () => {
    expect(messages.map((message) => messageSchema.parse(message))).toEqual(messages)
  })

  it('sends requests exactly as the app reads them', () => {
    const { host, sent } = createHost()
    const bridge = createWebViewBridge(host)
    void bridge.readPanel()
    void bridge.switchDefault('a', 'communications')
    void bridge.setConnected('w', false)
    void bridge.savePreferences({ ...DEFAULT_PREFERENCES, theme: 'light', startWithSystem: true })
    void bridge.setDiscovery(true)
    void bridge.pair('n')
    void bridge.answerPairing(true)
    void bridge.unpair('w')
    void bridge.installUpdate()
    void bridge.reconnect('w')
    void bridge.renameDevice('w', 'My X')
    void bridge.renameDevice('w', null)
    void bridge.setSwitchOnConnect('w', true)
    void bridge.setAudioHidden('b', true)
    expect(sent).toEqual(requests)
  })
})

describe('replies', () => {
  it('matches each reply to its request, even out of order', async () => {
    const { host, receive } = createHost()
    const bridge = createWebViewBridge(host)
    const first = bridge.switchDefault('a', 'general')
    const second = bridge.switchDefault('b', 'general')
    receive({ type: 'done', requestId: '2' })
    receive({ type: 'failed', requestId: '1', reason: 'notConfirmed' })
    await expect(second).resolves.toBeUndefined()
    await expect(first).rejects.toThrow('notConfirmed')
  })

  it('fails when the app does not respond', async () => {
    vi.useFakeTimers()
    const { host } = createHost()
    const reading = expect(createWebViewBridge(host).readPanel()).rejects.toThrow('did not respond')
    await vi.advanceTimersByTimeAsync(90_000)
    await reading
  })

  it('logs and ignores a message outside the contract', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})
    const { host, receive } = createHost()
    createWebViewBridge(host)
    receive({ type: 'eraseEverything' })
    expect(log).toHaveBeenCalledOnce()
  })

  it('notifies when the devices change', () => {
    const { host, receive } = createHost()
    const events = { changed: vi.fn(), discovery: vi.fn(), pairingPrompt: vi.fn() }
    createWebViewBridge(host).subscribe(events)
    receive({ type: 'changed' })
    receive({ type: 'discovery', discovery: { isSearching: false, devices: [] } })
    receive({ type: 'pairingPrompt', prompt: null })
    expect(events.changed).toHaveBeenCalledOnce()
    expect(events.discovery).toHaveBeenCalledExactlyOnceWith({ isSearching: false, devices: [] })
    expect(events.pairingPrompt).toHaveBeenCalledExactlyOnceWith(null)
  })
})
