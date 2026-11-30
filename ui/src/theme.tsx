import type { Preferences, ThemeMode } from './bridge'

type Theme = 'dark' | 'light'

// --face de panel.css: o fundo mais difícil em que estas cores aparecem como texto.
const BACKGROUND: Record<Theme, string> = { dark: '#1c314e', light: '#ebe3d2' }
const LOGO_TILE: Record<Theme, string> = { dark: '#1a2f4b', light: '#f3ede0' }
const AZULEJO: Record<Theme, string> = { light: '#4f7fb8', dark: '#8fc1d9' }
const MIX_TOWARD = { dark: '#ffffff', light: '#000000' } as const
const MIN_TEXT_CONTRAST = 4.5
const MIN_GRAPHIC_CONTRAST = 3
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

const adjust = (color: string, theme: Theme, background: string, minimum: number) => {
  let result = color
  for (let amount = MIX_STEP; contrast(result, background) < minimum && amount <= 1; amount += MIX_STEP) {
    result = mix(color, MIX_TOWARD[theme], amount)
  }
  return result
}

/** O azul do azulejo é um par, um tom para cada tema. As outras cores valem para os dois. */
export const tone = (color: string, theme: Theme) =>
  color === AZULEJO.light ? AZULEJO[theme] : color

/** Aproxima a cor escolhida do branco ou do preto só até o texto ficar legível no tema. */
export const readable = (color: string, theme: Theme) =>
  adjust(tone(color, theme), theme, BACKGROUND[theme], MIN_TEXT_CONTRAST)

export const logoWave = (accent: string, theme: Theme) =>
  adjust(tone(accent, theme), theme, LOGO_TILE[theme], MIN_GRAPHIC_CONTRAST)

const forBoth = (color: string, pick: (color: string, theme: Theme) => string) =>
  `light-dark(${pick(color, 'light')}, ${pick(color, 'dark')})`

/** As cores chegam validadas como #rrggbb por panelSchema, então não há como injetar CSS por elas. */
export const ThemeStyle = ({ preferences }: { preferences: Preferences }) => (
  <style>{`:root {
    color-scheme: ${COLOR_SCHEMES[preferences.theme]};
    --outline: ${forBoth(preferences.accentColor, tone)};
    --logo-wave: ${forBoth(preferences.accentColor, logoWave)};
    --general: ${forBoth(preferences.accentColor, readable)};
    --communications: ${forBoth(preferences.callsColor, readable)};
    --corner: ${preferences.cornerRadius}px;
  }`}</style>
)
