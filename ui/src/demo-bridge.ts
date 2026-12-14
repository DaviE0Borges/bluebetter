import { DEFAULT_PREFERENCES, type Bridge, type BridgeEvents, type Discovery, type Panel } from './bridge'

const NEARBY: Discovery['devices'] = [{ id: 'keyboard', name: 'Keyboard K1', kind: 'keyboard' }]

const INITIAL: Panel = {
  preferences: DEFAULT_PREFERENCES,
  deviceSettings: { names: {}, switchOnConnect: [], hiddenAudio: ['o5'] },
  readyVersion: null,
  platform: { name: 'Windows', audioUsages: ['general', 'communications'], hasTaskbarStrip: true },
  wireless: [
    { id: 'headset', name: 'Aurora H1', kind: 'headphones', isConnected: true, canToggle: true, batteryPercent: 60, lastConnected: null },
    { id: 'mouse', name: 'Swift Mouse', kind: 'mouse', isConnected: false, canToggle: false, batteryPercent: 100, lastConnected: '2026-09-16T13:05:49-03:00' },
    { id: 'speaker', name: 'Pebble Speaker', kind: 'speaker', isConnected: false, canToggle: true, batteryPercent: null, lastConnected: '2026-11-15T18:13:21-03:00' },
    { id: 'phone', name: 'Phone', kind: 'phone', isConnected: false, canToggle: false, batteryPercent: 80, lastConnected: '2026-11-30T16:01:25-03:00' },
  ],
  audio: [
    { id: 'o1', name: 'Headphones (Aurora H1)', flow: 'output', defaultFor: ['general'] },
    { id: 'o2', name: 'Speakers (Built-in Audio)', flow: 'output', defaultFor: [] },
    { id: 'o3', name: 'Monitor (Display Audio)', flow: 'output', defaultFor: [] },
    { id: 'o4', name: 'Speakers (Virtual Cable)', flow: 'output', defaultFor: ['communications'] },
    { id: 'o5', name: 'Speakers (Desk Mic)', flow: 'output', defaultFor: [] },
    { id: 'i1', name: 'Microphone (Desk Mic)', flow: 'input', defaultFor: ['general', 'communications'] },
    { id: 'i2', name: 'Microphone (HD Webcam)', flow: 'input', defaultFor: [] },
    { id: 'i3', name: 'Headset (Aurora H1)', flow: 'input', defaultFor: [] },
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
    installUpdate: async () => {},
    unpair: async (deviceId) => {
      await wait(delayMs)
      panel = { ...panel, wireless: panel.wireless.filter((device) => device.id !== deviceId) }
    },
    reconnect: async () => {
      await wait(delayMs * 3)
    },
    renameDevice: async (deviceId, name) => {
      const { [deviceId]: _, ...others } = panel.deviceSettings.names
      const names = name === null ? others : { ...others, [deviceId]: name }
      const systemName = (id: string) => INITIAL.wireless.find((device) => device.id === id)?.name
      panel = {
        ...panel,
        deviceSettings: { ...panel.deviceSettings, names },
        wireless: panel.wireless.map((device) =>
          device.id === deviceId ? { ...device, name: name ?? systemName(deviceId) ?? device.name } : device),
      }
    },
    setSwitchOnConnect: async (deviceId, isOn) => {
      const others = panel.deviceSettings.switchOnConnect.filter((id) => id !== deviceId)
      panel = { ...panel, deviceSettings: { ...panel.deviceSettings, switchOnConnect: isOn ? [...others, deviceId] : others } }
    },
    setAudioHidden: async (deviceId, isHidden) => {
      const others = panel.deviceSettings.hiddenAudio.filter((id) => id !== deviceId)
      panel = { ...panel, deviceSettings: { ...panel.deviceSettings, hiddenAudio: isHidden ? [...others, deviceId] : others } }
    },
  }
}
