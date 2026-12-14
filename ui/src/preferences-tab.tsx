import { useState } from 'react'
import { DEFAULT_PREFERENCES, HEX_COLOR, type Preferences, type ThemeMode } from './bridge'
import { usePanel, useSavePreferences } from './use-panel'

const THEMES: readonly { theme: ThemeMode; label: string }[] = [
  { theme: 'dark', label: 'Dark' },
  { theme: 'light', label: 'Light' },
  { theme: 'system', label: 'Match system' },
]

const SWATCHES: readonly { color: string; name: string }[] = [
  { color: '#4f7fb8', name: 'Azulejo' },
  { color: '#d9825f', name: 'Terracotta' },
  { color: '#ff7a1a', name: 'Orange' },
  { color: '#ffc233', name: 'Yellow' },
  { color: '#3ddc84', name: 'Green' },
  { color: '#6cb6ff', name: 'Blue' },
  { color: '#a98bff', name: 'Violet' },
  { color: '#ff6fae', name: 'Pink' },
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
          aria-label={`${label}: color code`}
          aria-invalid={isInvalid}
          maxLength={7}
          spellCheck={false}
          value={draft ?? color}
          onChange={(event) => edit(event.target.value)}
          onBlur={() => setDraft(null)}
        />
      </div>
      {isInvalid && <p className="empty">Use the #rrggbb format, like #4f7fb8.</p>}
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
  const { name: platformName, audioUsages, hasTaskbarStrip } = usePanel().platform
  const change = (changes: Partial<Preferences>) => save.mutate({ ...preferences, ...changes })

  return (
    <>
      <fieldset className="field">
        <legend>Theme</legend>
        <div className="segments">
          {THEMES.map(({ theme, label }) => (
            <label key={theme}>
              <input type="radio" name="theme" checked={preferences.theme === theme} onChange={() => change({ theme })} />
              <span>{label}</span>
            </label>
          ))}
        </div>
      </fieldset>

      <ColorField label="Accent color" color={preferences.accentColor} onPick={(accentColor) => change({ accentColor })} />
      {audioUsages.includes('communications') && (
        <ColorField label="Calls color" color={preferences.callsColor} onPick={(callsColor) => change({ callsColor })} />
      )}

      <RangeField
        label="Corner rounding" unit=" px" min={0} max={28}
        value={preferences.cornerRadius} onChange={(cornerRadius) => change({ cornerRadius })}
      />
      <RangeField
        label="Low battery below" unit="%" min={5} max={50}
        value={preferences.lowBatteryPercent} onChange={(lowBatteryPercent) => change({ lowBatteryPercent })}
      />

      <SwitchField
        label="Notify when the battery is low"
        isOn={preferences.notifyLowBattery} onChange={(notifyLowBattery) => change({ notifyLowBattery })}
      />
      <SwitchField
        label={hasTaskbarStrip ? 'Show percentage on the taskbar' : 'Show percentage in the tray'}
        isOn={preferences.showPercent} onChange={(showPercent) => change({ showPercent })}
      />
      {hasTaskbarStrip && (
        <SwitchField
          label="Hide in full screen"
          isOn={preferences.hideInFullScreen} onChange={(hideInFullScreen) => change({ hideInFullScreen })}
        />
      )}
      <SwitchField
        label={platformName === 'Windows' ? 'Start with Windows' : 'Start at login'}
        isOn={preferences.startWithSystem} onChange={(startWithSystem) => change({ startWithSystem })}
      />

      {save.isError && <p className="alert" role="alert">Your preferences were not saved. Try again.</p>}

      <button
        type="button"
        className="action reset"
        onClick={() =>
          change({
            ...DEFAULT_PREFERENCES,
            startWithSystem: preferences.startWithSystem,
            notifyLowBattery: preferences.notifyLowBattery,
          })}
      >
        Restore default look
      </button>
    </>
  )
}
