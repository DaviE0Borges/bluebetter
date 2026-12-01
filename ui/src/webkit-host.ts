import type { WebViewHost } from './webview-bridge'

type MessageListener = (event: { data: unknown }) => void

declare global {
  interface Window {
    webkit?: { messageHandlers?: { bluebetter?: { postMessage: (message: string) => void } } }
    /** Called by the app to deliver a message. */
    receiveFromApp?: (message: unknown) => void
  }
}

/** WebKitGTK has no message event for what the app sends, so the app calls a function instead. */
export const createWebKitHost = (target: Window): WebViewHost | null => {
  const handler = target.webkit?.messageHandlers?.bluebetter
  if (!handler) return null

  const listeners = new Set<MessageListener>()
  target.receiveFromApp = (data) => listeners.forEach((listener) => listener({ data }))

  return {
    postMessage: (message) => handler.postMessage(message),
    addEventListener: (_type, listener) => listeners.add(listener),
  }
}
