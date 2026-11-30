import { useState } from 'react'
import { DEFAULT_PREFERENCES, HEX_COLOR, type Preferences, type ThemeMode } from './bridge'
import { useSavePreferences } from './use-panel'

const THEMES: readonly { theme: ThemeMode; label: string }[] = [
  { theme: 'dark', label: 'Escuro' },
  { theme: 'light', label: 'Claro' },
  { theme: 'system', label: 'Igual ao sistema' },
]

const SWATCHES: readonly { color: string; name: string }[] = [
  { color: '#ff7a1a', name: 'Laranja' },
  { color: '#ffc233', name: 'Amarelo' },
  { color: '#3ddc84', name: 'Verde' },
  { color: '#2dd4d4', name: 'Turquesa' },
  { color: '#6cb6ff', name: 'Azul' },
  { color: '#a98bff', name: 'Violeta' },
  { color: '#ff6fae', name: 'Rosa' },
  { color: '#ff5a5a', name: 'Vermelho' },
]

type ColorFieldProps = { label: string; color: string; onPick: (color: string) => void }

const ColorField = ({ label, color, onPick }: ColorFieldProps) => {
  const [draft, setDraft] = useState<string | null>(null)
  const isInvalid = draft !== null && !HEX_COLOR.test(draft)

  const edit = (value: string) => {
    const typed = value.trim().toLowerCase()
    setDraft(typed)
    if (HEX_COLOR.test(typed)) onPick(typed)
  }

  return (
    <fieldset className="field">
      <legend>{label}</legend>
      <div className="swatches">
        {SWATCHES.map((swatch) => (
          <input
            key={swatch.color}
            type="radio"
            className="swatch"
            name={label}
            aria-label={`${label}: ${swatch.name}`}
            title={swatch.name}
            style={{ backgroundColor: swatch.color }}
            checked={color === swatch.color}
            onChange={() => {
              setDraft(null)
              onPick(swatch.color)
            }}
          />
        ))}
        <input
          type="text"
          className="hex"
          aria-label={`${label}: código da cor`}
          aria-invalid={isInvalid}
          maxLength={7}
          spellCheck={false}
          value={draft ?? color}
          onChange={(event) => edit(event.target.value)}
          onBlur={() => setDraft(null)}
        />
      </div>
      {isInvalid && <p className="empty">Use o formato #rrggbb, como #ff7a1a.</p>}
    </fieldset>
  )
}

type RangeFieldProps = {
  label: string
  value: number
  min: number
  max: number
  unit: string
  onChange: (value: number) => void
}

const RangeField = ({ label, value, min, max, unit, onChange }: RangeFieldProps) => (
  <label className="field range">
    <span>{label}</span>
    <span className="value" aria-hidden="true">{value}{unit}</span>
    <input type="range" aria-valuetext={`${value}${unit}`} min={min} max={max} value={value} onChange={(event) => onChange(event.target.valueAsNumber)} />
  </label>
)

type SwitchFieldProps = { label: string; isOn: boolean; onChange: (isOn: boolean) => void }

const SwitchField = ({ label, isOn, onChange }: SwitchFieldProps) => (
  <label className="field switch">
    <span>{label}</span>
    <input type="checkbox" role="switch" checked={isOn} onChange={(event) => onChange(event.target.checked)} />
  </label>
)

export const PreferencesTab = ({ preferences }: { preferences: Preferences }) => {
  const save = useSavePreferences()
  const change = (changes: Partial<Preferences>) => save.mutate({ ...preferences, ...changes })

  return (
    <>
      <fieldset className="field">
        <legend>Tema</legend>
        <div className="segments">
          {THEMES.map(({ theme, label }) => (
            <label key={theme}>
              <input type="radio" name="theme" checked={preferences.theme === theme} onChange={() => change({ theme })} />
              <span>{label}</span>
            </label>
          ))}
        </div>
      </fieldset>

      <ColorField label="Cor principal" color={preferences.accentColor} onPick={(accentColor) => change({ accentColor })} />
      <ColorField label="Cor das chamadas" color={preferences.callsColor} onPick={(callsColor) => change({ callsColor })} />

      <RangeField
        label="Arredondamento dos cantos" unit=" px" min={0} max={28}
        value={preferences.cornerRadius} onChange={(cornerRadius) => change({ cornerRadius })}
      />
      <RangeField
        label="Bateria em vermelho abaixo de" unit="%" min={5} max={50}
        value={preferences.lowBatteryPercent} onChange={(lowBatteryPercent) => change({ lowBatteryPercent })}
      />

      <SwitchField
        label="Mostrar a porcentagem na barra"
        isOn={preferences.showPercent} onChange={(showPercent) => change({ showPercent })}
      />
      <SwitchField
        label="Esconder em tela cheia"
        isOn={preferences.hideInFullScreen} onChange={(hideInFullScreen) => change({ hideInFullScreen })}
      />
      <SwitchField
        label="Iniciar com o Windows"
        isOn={preferences.startWithSystem} onChange={(startWithSystem) => change({ startWithSystem })}
      />

      {save.isError && <p className="alert" role="alert">As preferências não foram salvas. Tente de novo.</p>}

      <button
        type="button"
        className="action reset"
        onClick={() => change({ ...DEFAULT_PREFERENCES, startWithSystem: preferences.startWithSystem })}
      >
        Restaurar aparência padrão
      </button>
    </>
  )
}
