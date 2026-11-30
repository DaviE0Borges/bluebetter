import { z } from 'zod'

const audioUsage = z.enum(['general', 'communications'])
const audioFlow = z.enum(['output', 'input'])
const deviceKind = z.enum(['headphones', 'speaker', 'mouse', 'keyboard', 'gamepad', 'phone', 'other'])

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
    }),
  ),
})

export type Panel = z.infer<typeof panelSchema>
export type AudioDevice = Panel['audio'][number]
export type WirelessDevice = Panel['wireless'][number]
export type AudioUsage = z.infer<typeof audioUsage>
export type AudioFlow = z.infer<typeof audioFlow>
export type DeviceKind = z.infer<typeof deviceKind>

/** Tudo que o painel pede ao sistema operacional. Cada plataforma fornece a sua. */
export type Bridge = {
  isDemo: boolean
  /** Avisa quando algo mudou fora do painel. */
  subscribe: (listener: () => void) => void
  /** Dados vindos de fora do TypeScript: validados por panelSchema antes do uso. */
  readPanel: () => Promise<unknown>
  /** Resolve só depois de o sistema confirmar a mudança. */
  switchDefault: (deviceId: string, usage: AudioUsage) => Promise<void>
  setConnected: (deviceId: string, isConnected: boolean) => Promise<void>
}
