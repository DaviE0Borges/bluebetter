import { readFileSync } from 'node:fs'
import { DEFAULT_PREFERENCES } from './bridge'
import { contrast, logoWave, readable, tone } from './theme'

const css = readFileSync('src/panel.css', 'utf8')
const themeCs = readFileSync('../src/BlueBetter.Tray/Theme.cs', 'utf8')

const cssColor = (name: string) => {
  const [, light, dark] = new RegExp(`--${name}: light-dark\\((#\\w{6}), (#\\w{6})\\)`).exec(css) ?? []
  if (!light || !dark) throw new Error(`--${name} não encontrada`)
  return { light, dark }
}

const THEMES = ['light', 'dark'] as const
const TEXT = 4.5
const GRAPHIC = 3

describe.each(THEMES)('tema azulejo %s', (theme) => {
  it.each(['ink', 'ink-quiet', 'alert', 'battery-good'])('--%s é legível em todos os fundos', (name) => {
    for (const background of ['chassis', 'face']) {
      expect(contrast(cssColor(name)[theme], cssColor(background)[theme])).toBeGreaterThanOrEqual(TEXT)
    }
  })

  it.each(['edge', 'battery-medium', 'battery-low'])('--%s se distingue do fundo', (name) => {
    expect(contrast(cssColor(name)[theme], cssColor('chassis')[theme])).toBeGreaterThanOrEqual(GRAPHIC)
  })

  it.each([DEFAULT_PREFERENCES.accentColor, DEFAULT_PREFERENCES.callsColor])('cor padrão %s é legível', (color) => {
    expect(contrast(readable(color, theme), cssColor('face')[theme])).toBeGreaterThanOrEqual(TEXT)
  })

  it.each(['#000000', '#ffffff', '#1a2f4b', '#f3ede0', '#ff7a1a'])('as ondas da logo nunca somem com %s', (accent) => {
    expect(contrast(logoWave(accent, theme), cssColor('logo-tile')[theme])).toBeGreaterThanOrEqual(GRAPHIC)
  })

  it('a caixa da barra usa as mesmas cores do painel', () => {
    const names = ['chassis', 'raised', 'ink', 'ink-quiet', 'battery-good', 'battery-medium', 'battery-low']
    expect(themeCs).toContain(names.map((name) => `Hex("${cssColor(name)[theme]}")`).join(', '))
  })
})

describe('logo', () => {
  it('é a P1 com a cor padrão', () => {
    expect(logoWave(DEFAULT_PREFERENCES.accentColor, 'light')).toBe('#4f7fb8')
    expect(logoWave(DEFAULT_PREFERENCES.accentColor, 'dark')).toBe('#8fc1d9')
    expect(cssColor('logo-tile')).toEqual({ light: '#f3ede0', dark: '#1a2f4b' })
    expect(cssColor('logo-letter')).toEqual({ light: '#1f3f77', dark: '#eef4f7' })
  })

  it('segue a cor principal escolhida', () => {
    expect(logoWave('#ff7a1a', 'dark')).toBe('#ff7a1a')
  })

  it('só a cor do azulejo muda de tom entre os temas, igual na caixa da barra', () => {
    expect(tone('#4f7fb8', 'dark')).toBe('#8fc1d9')
    expect(tone('#ff7a1a', 'dark')).toBe('#ff7a1a')
    expect(themeCs).toContain('"#4f7fb8"')
    expect(themeCs).toContain('"#8fc1d9"')
  })
})
