import messages from '../../contracts/messages.json'
import requests from '../../contracts/requests.json'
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

describe('contrato com o aplicativo', () => {
  it('aceita toda mensagem que o aplicativo envia, sem perder campos', () => {
    expect(messages.map((message) => messageSchema.parse(message))).toEqual(messages)
  })

  it('envia os pedidos exatamente como o aplicativo lê', () => {
    const { host, sent } = createHost()
    const bridge = createWebViewBridge(host)
    void bridge.readPanel()
    void bridge.switchDefault('a', 'communications')
    void bridge.setConnected('w', false)
    expect(sent).toEqual(requests)
  })
})

describe('respostas', () => {
  it('entrega cada resposta ao seu pedido, mesmo fora de ordem', async () => {
    const { host, receive } = createHost()
    const bridge = createWebViewBridge(host)
    const first = bridge.switchDefault('a', 'general')
    const second = bridge.switchDefault('b', 'general')
    receive({ type: 'done', requestId: '2' })
    receive({ type: 'failed', requestId: '1', reason: 'notConfirmed' })
    await expect(second).resolves.toBeUndefined()
    await expect(first).rejects.toThrow('notConfirmed')
  })

  it('falha quando o aplicativo não responde', async () => {
    vi.useFakeTimers()
    const { host } = createHost()
    const reading = expect(createWebViewBridge(host).readPanel()).rejects.toThrow('não respondeu')
    await vi.advanceTimersByTimeAsync(60_000)
    await reading
  })

  it('registra e ignora mensagem fora do contrato', () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {})
    const { host, receive } = createHost()
    createWebViewBridge(host)
    receive({ type: 'apagarTudo' })
    expect(log).toHaveBeenCalledOnce()
  })

  it('avisa quando os dispositivos mudam', () => {
    const { host, receive } = createHost()
    const listener = vi.fn()
    createWebViewBridge(host).subscribe(listener)
    receive({ type: 'changed' })
    expect(listener).toHaveBeenCalledOnce()
  })
})
