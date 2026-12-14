import { z } from 'zod'
import {
  discoverySchema,
  failureReasonSchema,
  pairingPromptSchema,
  panelSchema,
  type AudioUsage,
  type Bridge,
  type BridgeEvents,
  type Preferences,
} from './bridge'

export const messageSchema = z.discriminatedUnion('type', [
  z.object({ type: z.literal('panel'), requestId: z.string(), panel: panelSchema }),
  z.object({ type: z.literal('done'), requestId: z.string() }),
  z.object({ type: z.literal('failed'), requestId: z.string(), reason: failureReasonSchema }),
  z.object({ type: z.literal('changed') }),
  z.object({ type: z.literal('discovery'), discovery: discoverySchema }),
  z.object({ type: z.literal('pairingPrompt'), prompt: pairingPromptSchema }),
])

type Message = z.infer<typeof messageSchema>
type Reply = Extract<Message, { requestId: string }>

export type BridgeRequest =
  | { type: 'readPanel'; requestId: string }
  | { type: 'switchDefault'; requestId: string; deviceId: string; usage: AudioUsage }
  | { type: 'setConnected'; requestId: string; deviceId: string; isConnected: boolean }
  | { type: 'savePreferences'; requestId: string; preferences: Preferences }
  | { type: 'setDiscovery'; requestId: string; isSearching: boolean }
  | { type: 'pair'; requestId: string; deviceId: string }
  | { type: 'answerPairing'; requestId: string; isAccepted: boolean }
  | { type: 'unpair'; requestId: string; deviceId: string }
  | { type: 'installUpdate'; requestId: string }
  | { type: 'reconnect'; requestId: string; deviceId: string }
  | { type: 'renameDevice'; requestId: string; deviceId: string; name: string | null }
  | { type: 'setSwitchOnConnect'; requestId: string; deviceId: string; isOn: boolean }
  | { type: 'setAudioHidden'; requestId: string; deviceId: string; isHidden: boolean }

export type WebViewHost = {
  postMessage: (message: string) => void
  addEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void
}

declare global {
  interface Window {
    chrome?: { webview?: WebViewHost }
  }
}

// Longer than the app's own deadlines (connect 45 s, code check 40 s), which answer first with the reason.
const REPLY_TIMEOUT_MS = 90_000

export const createWebViewBridge = (host: WebViewHost): Bridge => {
  const waiting = new Map<string, (reply: Reply) => void>()
  const listeners = new Set<BridgeEvents>()
  let lastRequest = 0

  host.addEventListener('message', ({ data }) => {
    const parsed = messageSchema.safeParse(data)
    if (!parsed.success) {
      console.error('message outside the contract', parsed.error)
      return
    }
    const message = parsed.data
    if (message.type === 'changed') {
      listeners.forEach((events) => events.changed())
      return
    }
    if (message.type === 'discovery') {
      listeners.forEach((events) => events.discovery(message.discovery))
      return
    }
    if (message.type === 'pairingPrompt') {
      listeners.forEach((events) => events.pairingPrompt(message.prompt))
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
        reject(new Error('the app did not respond'))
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
    subscribe: (events) => listeners.add(events),
    readPanel: async () => {
      const reply = await ask((requestId) => ({ type: 'readPanel', requestId }))
      if (reply.type !== 'panel') throw new Error(`unexpected reply: ${reply.type}`)
      return reply.panel
    },
    switchDefault: async (deviceId, usage) => {
      await ask((requestId) => ({ type: 'switchDefault', requestId, deviceId, usage }))
    },
    setConnected: async (deviceId, isConnected) => {
      await ask((requestId) => ({ type: 'setConnected', requestId, deviceId, isConnected }))
    },
    savePreferences: async (preferences) => {
      await ask((requestId) => ({ type: 'savePreferences', requestId, preferences }))
    },
    setDiscovery: async (isSearching) => {
      await ask((requestId) => ({ type: 'setDiscovery', requestId, isSearching }))
    },
    pair: async (deviceId) => {
      await ask((requestId) => ({ type: 'pair', requestId, deviceId }))
    },
    answerPairing: async (isAccepted) => {
      await ask((requestId) => ({ type: 'answerPairing', requestId, isAccepted }))
    },
    unpair: async (deviceId) => {
      await ask((requestId) => ({ type: 'unpair', requestId, deviceId }))
    },
    installUpdate: async () => {
      await ask((requestId) => ({ type: 'installUpdate', requestId }))
    },
    reconnect: async (deviceId) => {
      await ask((requestId) => ({ type: 'reconnect', requestId, deviceId }))
    },
    renameDevice: async (deviceId, name) => {
      await ask((requestId) => ({ type: 'renameDevice', requestId, deviceId, name }))
    },
    setSwitchOnConnect: async (deviceId, isOn) => {
      await ask((requestId) => ({ type: 'setSwitchOnConnect', requestId, deviceId, isOn }))
    },
    setAudioHidden: async (deviceId, isHidden) => {
      await ask((requestId) => ({ type: 'setAudioHidden', requestId, deviceId, isHidden }))
    },
  }
}
