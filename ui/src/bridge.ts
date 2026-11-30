import { z } from 'zod'

export const HEX_COLOR = /^#[0-9a-f]{6}$/

const audioUsage = z.enum(['general', 'communications'])
const audioFlow = z.enum(['output', 'input'])
const deviceKind = z.enum(['headphones', 'speaker', 'mouse', 'keyboard', 'gamepad', 'phone', 'other'])
const themeMode = z.enum(['system', 'dark', 'light'])
export const failureReasonSchema = z.enum([
  'deviceUnavailable', 'notSupported', 'notConfirmed', 'refused', 'unreachable', 'unexpected',
])

const preferencesSchema = z.object({
  theme: themeMode,
  accentColor: z.string().regex(HEX_COLOR),
  callsColor: z.string().regex(HEX_COLOR),
  cornerRadius: z.number().int().min(0).max(28),
  showPercent: z.boolean(),
  lowBatteryPercent: z.number().int().min(5).max(50),
  hideInFullScreen: z.boolean(),
  startWithSystem: z.boolean(),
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
export type Discovery = z.infer<typeof discoverySchema>
export type PairingPrompt = z.infer<typeof pairingPromptSchema>
export type AudioUsage = z.infer<typeof audioUsage>
export type AudioFlow = z.infer<typeof audioFlow>
export type DeviceKind = z.infer<typeof deviceKind>
export type ThemeMode = z.infer<typeof themeMode>
export type FailureReason = z.infer<typeof failureReasonSchema>

export const DEFAULT_PREFERENCES: Preferences = {
  theme: 'dark',
  accentColor: '#ff7a1a',
  callsColor: '#6cb6ff',
  cornerRadius: 22,
  showPercent: true,
  lowBatteryPercent: 20,
  hideInFullScreen: false,
  startWithSystem: false,
}

/** Avisos que chegam sem o painel pedir. */
export type BridgeEvents = {
  changed: () => void
  discovery: (discovery: Discovery) => void
  pairingPrompt: (prompt: PairingPrompt) => void
}

/** Tudo que o painel pede ao sistema operacional. Cada plataforma fornece a sua. */
export type Bridge = {
  isDemo: boolean
  subscribe: (events: BridgeEvents) => void
  /** Dados vindos de fora do TypeScript: validados por panelSchema antes do uso. */
  readPanel: () => Promise<unknown>
  /** As mudanças resolvem só depois de o sistema confirmar. */
  switchDefault: (deviceId: string, usage: AudioUsage) => Promise<void>
  setConnected: (deviceId: string, isConnected: boolean) => Promise<void>
  savePreferences: (preferences: Preferences) => Promise<void>
  setDiscovery: (isSearching: boolean) => Promise<void>
  pair: (deviceId: string) => Promise<void>
  answerPairing: (isAccepted: boolean) => Promise<void>
  unpair: (deviceId: string) => Promise<void>
}
