import type { AudioFlow, AudioUsage, DeviceKind } from './bridge'

const KIND_PATHS: Record<DeviceKind, string> = {
  headphones: 'M4 15v-2a8 8 0 0 1 16 0v2M4 15h3v5H5a1 1 0 0 1-1-1zM20 15h-3v5h2a1 1 0 0 0 1-1z',
  speaker: 'M7 3h10v18H7zM12 7v.01M9.5 14.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0',
  mouse: 'M12 3a5 5 0 0 1 5 5v8a5 5 0 0 1-10 0V8a5 5 0 0 1 5-5zM12 7v3',
  keyboard: 'M3 7h18v10H3zM7 11v.01M11 11v.01M15 11v.01M8 14h8',
  gamepad: 'M8 8h8a5 5 0 0 1 5 5c0 5-3 5-5 2H8c-2 3-5 3-5-2a5 5 0 0 1 5-5zM8 11v3M6.500 12.500h3M16 12v.01',
  phone: 'M8 3h8v18H8zM11 18h2',
  other: 'M12 17v.01M8.500 13.500a5 5 0 0 1 7 0M5.500 10a9.200 9.200 0 0 1 13 0',
}

const USAGE_PATHS: Record<AudioUsage, string> = {
  general: 'M4 10v4h3l5 4V6l-5 4zM15.500 9a4 4 0 0 1 0 6M18 6.500a8 8 0 0 1 0 11',
  communications: 'M6 4h3l1.500 4.500-2 1.500a11 11 0 0 0 5.500 5.500l1.500-2L20 15v3a2 2 0 0 1-2 2A14 14 0 0 1 4 6a2 2 0 0 1 2-2z',
}

const MICROPHONE_PATH = 'M12 3a3 3 0 0 1 3 3v5a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3zM6 11a6 6 0 0 0 12 0M12 17v4'

const Glyph = ({ path }: { path: string }) => (
  <svg className="glyph" viewBox="0 0 24 24" aria-hidden="true">
    <path d={path} />
  </svg>
)

const RECONNECT_PATH = 'M20 11a8 8 0 0 0-14.500-4.500M4 4v3h3M4 13a8 8 0 0 0 14.500 4.500M20 20v-3h-3'

const HIDE_PATH =
  'M3 3l18 18M10.600 6.100A9.800 9.800 0 0 1 12 6c5 0 8.500 4 9.500 6a14 14 0 0 1-2.700 3.400M6.600 6.600C4.500 8 3.100 10.100 2.500 12c1 2 4.500 6 9.500 6a9.600 9.600 0 0 0 5.400-1.600M9.900 9.900a3 3 0 0 0 4.200 4.200'

export const ReconnectIcon = () => <Glyph path={RECONNECT_PATH} />
export const HideIcon = () => <Glyph path={HIDE_PATH} />
export const KindIcon = ({ kind }: { kind: DeviceKind }) => <Glyph path={KIND_PATHS[kind]} />
export const UsageIcon = ({ usage, flow }: { usage: AudioUsage; flow: AudioFlow }) => (
  <Glyph path={flow === 'input' && usage === 'general' ? MICROPHONE_PATH : USAGE_PATHS[usage]} />
)
