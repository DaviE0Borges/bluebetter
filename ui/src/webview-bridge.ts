import { z } from 'zod'
import { panelSchema, type AudioUsage, type Bridge } from './bridge'

export const messageSchema = z.discriminatedUnion('type', [
  z.object({ type: z.literal('panel'), requestId: z.string(), panel: panelSchema }),
  z.object({ type: z.literal('done'), requestId: z.string() }),
  z.object({
    type: z.literal('failed'),
    requestId: z.string(),
    reason: z.enum(['deviceUnavailable', 'notSupported', 'notConfirmed', 'unexpected']),
  }),
  z.object({ type: z.literal('changed') }),
])

type Message = z.infer<typeof messageSchema>
type Reply = Exclude<Message, { type: 'changed' }>

export type BridgeRequest =
  | { type: 'readPanel'; requestId: string }
  | { type: 'switchDefault'; requestId: string; deviceId: string; usage: AudioUsage }
  | { type: 'setConnected'; requestId: string; deviceId: string; isConnected: boolean }

export type WebViewHost = {
  postMessage: (message: string) => void
  addEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void
}

declare global {
  interface Window {
    chrome?: { webview?: WebViewHost }
  }
}

// Maior que o prazo de conexão do aplicativo (45 s), que responde antes com o motivo.
const REPLY_TIMEOUT_MS = 60_000

export const createWebViewBridge = (host: WebViewHost): Bridge => {
  const waiting = new Map<string, (reply: Reply) => void>()
  const listeners = new Set<() => void>()
  let lastRequest = 0

  host.addEventListener('message', ({ data }) => {
    const parsed = messageSchema.safeParse(data)
    if (!parsed.success) {
      console.error('mensagem fora do contrato', parsed.error)
      return
    }
    const message = parsed.data
    if (message.type === 'changed') {
      listeners.forEach((listener) => listener())
      return
    }
    waiting.get(message.requestId)?.(message)
    waiting.delete(message.requestId)
  })

  const ask = (build: (requestId: string) => BridgeRequest) =>
    new Promise<Reply>((resolve, reject) => {
      const requestId = String(++lastRequest)
      const timer = setTimeout(() => {
        waiting.delete(requestId)
        reject(new Error('o aplicativo não respondeu'))
      }, REPLY_TIMEOUT_MS)
      waiting.set(requestId, (reply) => {
        clearTimeout(timer)
        if (reply.type === 'failed') reject(new Error(reply.reason))
        else resolve(reply)
      })
      host.postMessage(JSON.stringify(build(requestId)))
    })

  return {
    isDemo: false,
    subscribe: (listener) => listeners.add(listener),
    readPanel: async () => {
      const reply = await ask((requestId) => ({ type: 'readPanel', requestId }))
      if (reply.type !== 'panel') throw new Error(`resposta inesperada: ${reply.type}`)
      return reply.panel
    },
    switchDefault: async (deviceId, usage) => {
      await ask((requestId) => ({ type: 'switchDefault', requestId, deviceId, usage }))
    },
    setConnected: async (deviceId, isConnected) => {
      await ask((requestId) => ({ type: 'setConnected', requestId, deviceId, isConnected }))
    },
  }
}
