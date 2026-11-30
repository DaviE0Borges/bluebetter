import type { Preferences, ThemeMode } from './bridge'

const BACKGROUND = { dark: '#22242b', light: '#e9e5df' } as const
const MIX_TOWARD = { dark: '#ffffff', light: '#000000' } as const
const MIN_TEXT_CONTRAST = 4.5
const MIX_STEP = 0.05

const COLOR_SCHEMES: Record<ThemeMode, string> = { dark: 'dark', light: 'light', system: 'light dark' }

const channels = (hex: string) => [1, 3, 5].map((start) => parseInt(hex.slice(start, start + 2), 16))

const luminance = (hex: string) => {
  const [red = 0, green = 0, blue = 0] = channels(hex).map((channel) => {
    const value = channel / 255
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue
}

export const contrast = (first: string, second: string) => {
  const [dark = 0, light = 0] = [luminance(first), luminance(second)].toSorted((a, b) => a - b)
  return (light + 0.05) / (dark + 0.05)
}

const mix = (from: string, to: string, amount: number) => {
  const target = channels(to)
  const mixed = channels(from).map((channel, index) => Math.round(channel + ((target[index] ?? 0) - channel) * amount))
  return `#${mixed.map((channel) => channel.toString(16).padStart(2, '0')).join('')}`
}

/** Aproxima a cor escolhida do branco ou do preto só até o texto ficar legível no tema. */
export const readable = (color: string, theme: 'dark' | 'light') => {
  let result = color
  for (let amount = MIX_STEP; contrast(result, BACKGROUND[theme]) < MIN_TEXT_CONTRAST && amount <= 1; amount += MIX_STEP) {
    result = mix(color, MIX_TOWARD[theme], amount)
  }
  return result
}

const textColor = (color: string) => `light-dark(${readable(color, 'light')}, ${readable(color, 'dark')})`

/** As cores chegam validadas como #rrggbb por panelSchema, então não há como injetar CSS por elas. */
export const ThemeStyle = ({ preferences }: { preferences: Preferences }) => (
  <style>{`:root {
    color-scheme: ${COLOR_SCHEMES[preferences.theme]};
    --outline: ${preferences.accentColor};
    --general: ${textColor(preferences.accentColor)};
    --communications: ${textColor(preferences.callsColor)};
    --corner: ${preferences.cornerRadius}px;
  }`}</style>
)
