import { DEFAULT_PREFERENCES, type Bridge, type BridgeEvents, type Discovery, type Panel } from './bridge'

const NEARBY: Discovery['devices'] = [{ id: 'k380', name: 'Teclado K380', kind: 'keyboard' }]

const INITIAL: Panel = {
  preferences: DEFAULT_PREFERENCES,
  wireless: [
    { id: 'w800', name: 'EDIFIER W800BT', kind: 'headphones', isConnected: true, canToggle: true, batteryPercent: 60, lastConnected: null },
    { id: 'g3', name: 'G3PRO Mouse', kind: 'mouse', isConnected: false, canToggle: false, batteryPercent: 100, lastConnected: '2026-09-16T13:05:49-03:00' },
    { id: 'jbl', name: 'JBL Flip 4', kind: 'speaker', isConnected: false, canToggle: true, batteryPercent: null, lastConnected: '2026-11-15T18:13:21-03:00' },
    { id: 's25', name: 'S25 Ultra', kind: 'phone', isConnected: false, canToggle: false, batteryPercent: 80, lastConnected: '2026-11-30T16:01:25-03:00' },
  ],
  audio: [
    { id: 'o1', name: 'Fones de ouvido (EDIFIER W800BT)', flow: 'output', defaultFor: ['general'] },
    { id: 'o2', name: 'Alto-falantes (Realtek Audio)', flow: 'output', defaultFor: [] },
    { id: 'o3', name: 'Q27G4 (Display Audio)', flow: 'output', defaultFor: [] },
    { id: 'o4', name: 'Alto-falantes (Steam Streaming Speakers)', flow: 'output', defaultFor: ['communications'] },
    { id: 'o5', name: 'Alto-falantes (fifine Microphone)', flow: 'output', defaultFor: [] },
    { id: 'i1', name: 'Microfone (fifine Microphone)', flow: 'input', defaultFor: ['general', 'communications'] },
    { id: 'i2', name: 'Microfone (C505e HD Webcam)', flow: 'input', defaultFor: [] },
    { id: 'i3', name: 'Headset (EDIFIER W800BT)', flow: 'input', defaultFor: [] },
  ],
}

const wait = (delayMs: number) => new Promise<void>((resolve) => setTimeout(resolve, delayMs))

export const createDemoBridge = (delayMs = 350): Bridge => {
  let panel = INITIAL
  let nearby = NEARBY
  let events: BridgeEvents | undefined

  return {
    isDemo: true,
    subscribe: (listener) => {
      events = listener
    },
    readPanel: async () => panel,
    switchDefault: async (deviceId, usage) => {
      await wait(delayMs)
      const flow = panel.audio.find((device) => device.id === deviceId)?.flow
      panel = {
        ...panel,
        audio: panel.audio.map((device) => {
          if (device.flow !== flow) return device
          const others = device.defaultFor.filter((current) => current !== usage)
          return { ...device, defaultFor: device.id === deviceId ? [...others, usage] : others }
        }),
      }
    },
    setConnected: async (deviceId, isConnected) => {
      await wait(delayMs * 3)
      panel = {
        ...panel,
        wireless: panel.wireless.map((device) => (device.id === deviceId ? { ...device, isConnected } : device)),
      }
    },
    savePreferences: async (preferences) => {
      panel = { ...panel, preferences }
    },
    setDiscovery: async (isSearching) => {
      events?.discovery({ isSearching, devices: isSearching ? nearby : [] })
    },
    pair: async (deviceId) => {
      await wait(delayMs * 3)
      const found = nearby.filter((device) => device.id === deviceId)
      nearby = nearby.filter((device) => device.id !== deviceId)
      const paired = found.map((device) => ({ ...device, isConnected: true, canToggle: false, batteryPercent: null, lastConnected: null }))
      panel = { ...panel, wireless: [...panel.wireless, ...paired] }
      events?.discovery({ isSearching: true, devices: nearby })
    },
    answerPairing: async () => {},
    unpair: async (deviceId) => {
      await wait(delayMs)
      panel = { ...panel, wireless: panel.wireless.filter((device) => device.id !== deviceId) }
    },
  }
}
