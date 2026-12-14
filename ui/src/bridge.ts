import { z } from 'zod'

export const HEX_COLOR = /^#[0-9a-f]{6}$/

const audioUsage = z.enum(['general', 'communications'])
const audioFlow = z.enum(['output', 'input'])
const deviceKind = z.enum(['headphones', 'speaker', 'mouse', 'keyboard', 'gamepad', 'phone', 'other'])
const themeMode = z.enum(['system', 'dark', 'light'])
export const failureReasonSchema = z.enum([
  'deviceUnavailable', 'notSupported', 'notConfirmed', 'refused', 'unreachable', 'invalid', 'unexpected',
])

/** Same rule as DeviceSettings.IsValidName in the app. */
export const MAX_NAME_LENGTH = 40
export const isValidName = (name: string) =>
  name.length >= 1 && name.length <= MAX_NAME_LENGTH && name === name.trim() && !/\p{Cc}/u.test(name)

const preferencesSchema = z.object({
  theme: themeMode,
  accentColor: z.string().regex(HEX_COLOR),
  callsColor: z.string().regex(HEX_COLOR),
  cornerRadius: z.number().int().min(0).max(28),
  showPercent: z.boolean(),
  lowBatteryPercent: z.number().int().min(5).max(50),
  hideInFullScreen: z.boolean(),
  startWithSystem: z.boolean(),
  notifyLowBattery: z.boolean(),
})

export const panelSchema = z.object({
  audio: z.array(
    z.object({ id: z.string(), name: z.string(), flow: audioFlow, defaultFor: z.array(audioUsage) }),
  ),
  wireless: z.array(
    z.object({
      id: z.string(),
      name: z.string(),
      kind: deviceKind,
      isConnected: z.boolean(),
      canToggle: z.boolean(),
      batteryPercent: z.number().int().min(0).max(100).nullable(),
      lastConnected: z.iso.datetime({ offset: true }).nullable(),
    }),
  ),
  preferences: preferencesSchema,
  deviceSettings: z.object({
    /** Names given in BlueBetter, by device id; the system keeps its own. */
    names: z.record(z.string(), z.string()),
    /** Devices that become the default output when they connect. */
    switchOnConnect: z.array(z.string()),
    /** Audio endpoints left out of the panel; the system still uses them. */
    hiddenAudio: z.array(z.string()),
  }),
  /** What the platform supports, so the panel offers only what works there. */
  platform: z.object({ name: z.string(), audioUsages: z.array(audioUsage), hasTaskbarStrip: z.boolean() }),
  /** New version waiting for a restart. */
  readyVersion: z.string().nullable(),
})

export const discoverySchema = z.object({
  isSearching: z.boolean(),
  devices: z.array(z.object({ id: z.string(), name: z.string(), kind: deviceKind })),
})

export const pairingPromptSchema = z
  .object({ deviceName: z.string(), pin: z.string(), needsAnswer: z.boolean() })
  .nullable()

export type Panel = z.infer<typeof panelSchema>
export type AudioDevice = Panel['audio'][number]
export type WirelessDevice = Panel['wireless'][number]
export type Preferences = z.infer<typeof preferencesSchema>
export type DeviceSettings = Panel['deviceSettings']
export type Discovery = z.infer<typeof discoverySchema>
export type PairingPrompt = z.infer<typeof pairingPromptSchema>
export type AudioUsage = z.infer<typeof audioUsage>
export type AudioFlow = z.infer<typeof audioFlow>
export type DeviceKind = z.infer<typeof deviceKind>
export type ThemeMode = z.infer<typeof themeMode>
export type FailureReason = z.infer<typeof failureReasonSchema>

export const DEFAULT_PREFERENCES: Preferences = {
  theme: 'dark',
  accentColor: '#4f7fb8',
  callsColor: '#d9825f',
  cornerRadius: 22,
  showPercent: true,
  lowBatteryPercent: 20,
  hideInFullScreen: false,
  startWithSystem: false,
  notifyLowBattery: true,
}

/** Notifications the panel did not ask for. */
export type BridgeEvents = {
  changed: () => void
  discovery: (discovery: Discovery) => void
  pairingPrompt: (prompt: PairingPrompt) => void
}

/** Everything the panel asks of the operating system. Each platform provides its own. */
export type Bridge = {
  isDemo: boolean
  subscribe: (events: BridgeEvents) => void
  /** Data from outside TypeScript: validated by panelSchema before use. */
  readPanel: () => Promise<unknown>
  /** Changes resolve only after the system confirms them. */
  switchDefault: (deviceId: string, usage: AudioUsage) => Promise<void>
  setConnected: (deviceId: string, isConnected: boolean) => Promise<void>
  savePreferences: (preferences: Preferences) => Promise<void>
  setDiscovery: (isSearching: boolean) => Promise<void>
  pair: (deviceId: string) => Promise<void>
  answerPairing: (isAccepted: boolean) => Promise<void>
  unpair: (deviceId: string) => Promise<void>
  installUpdate: () => Promise<void>
  /** Disconnects and connects again, for a device whose sound got stuck. */
  reconnect: (deviceId: string) => Promise<void>
  /** Null brings back the name the system gives it. */
  renameDevice: (deviceId: string, name: string | null) => Promise<void>
  setSwitchOnConnect: (deviceId: string, isOn: boolean) => Promise<void>
  /** Takes an audio endpoint out of the panel, or brings it back. */
  setAudioHidden: (deviceId: string, isHidden: boolean) => Promise<void>
}
