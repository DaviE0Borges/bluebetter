import type { CSSProperties } from 'react'
import { splitByVisibility } from './audio-visibility'
import type { AudioDevice, AudioFlow, AudioUsage } from './bridge'
import { Fold } from './fold'
import { HideIcon, UsageIcon } from './icons'
import { usePanel, useSetAudioHidden, useSwitchDefault } from './use-panel'

const USAGE_LABELS: Record<AudioFlow, Record<AudioUsage, string>> = {
  output: { general: 'Sound', communications: 'Calls' },
  input: { general: 'Recording', communications: 'Calls' },
}

// The geometry lives here and reaches CSS through variables, so cables and jacks never drift apart.
const ROW_HEIGHT = 54
const JACK_SPREAD = 13
const PLUG_X = 62
const JACK_X = 132
const PLUG_SPREAD = 38
const MIN_ROWS = 3

const cablePath = (fromY: number, toY: number) => {
  const bend = (JACK_X - PLUG_X) * 0.7
  return `M ${PLUG_X} ${fromY} C ${PLUG_X + bend} ${fromY} ${JACK_X - bend} ${toY} ${JACK_X} ${toY}`
}

// -1, 0 or 1: a pair sits around the center line, and a single usage sits on it.
const placeOf = (index: number, count: number) => (count === 1 ? 0 : index * 2 - 1)

const splitName = (name: string) => {
  const match = /^(.+?) \((.+)\)$/.exec(name)
  return { model: match?.[2] ?? name, role: match?.[1] ?? null }
}

type SetAudioHidden = ReturnType<typeof useSetAudioHidden>

const isChanging = (setAudioHidden: SetAudioHidden, deviceId: string) =>
  setAudioHidden.isPending && setAudioHidden.variables.deviceId === deviceId

const HiddenDevices = ({ devices, setAudioHidden }: { devices: AudioDevice[]; setAudioHidden: SetAudioHidden }) => (
  <Fold label={`Hidden (${devices.length})`}>
    <p className="empty">Still on in the system, only left out of this list.</p>
    <ul className="hidden-audio">
      {devices.map((device) => (
        <li key={device.id}>
          <span className="device-name" title={device.name}>{device.name}</span>
          <button
            type="button"
            className="action"
            aria-label={`Show ${device.name}`}
            disabled={isChanging(setAudioHidden, device.id)}
            onClick={() => setAudioHidden.mutate({ deviceId: device.id, isHidden: false })}
          >
            Show
          </button>
        </li>
      ))}
    </ul>
  </Fold>
)

export const Patchbay = ({ flow, devices: all }: { flow: AudioFlow; devices: AudioDevice[] }) => {
  const switchDefault = useSwitchDefault()
  const setAudioHidden = useSetAudioHidden()
  const { platform, deviceSettings } = usePanel()
  const usages = platform.audioUsages
  const { shown: devices, hidden } = splitByVisibility(all, deviceSettings.hiddenAudio)
  const labels = USAGE_LABELS[flow]
  const height = Math.max(devices.length, MIN_ROWS) * ROW_HEIGHT
  const pending = switchDefault.isPending ? switchDefault.variables : null

  if (all.length === 0) {
    return <p className="empty">No active device. Connect one and it shows up here.</p>
  }

  return (
    <>
      <div className="patchbay" style={{ height, '--row': `${ROW_HEIGHT}px`, '--jack-x': `${JACK_X}px` } as CSSProperties}>
        {usages.map((usage, index) => (
          <div key={usage} className="plug" data-usage={usage} style={{ top: height / 2 + placeOf(index, usages.length) * PLUG_SPREAD, width: PLUG_X }}>
            <UsageIcon usage={usage} flow={flow} />
            <span>{labels[usage]}</span>
          </div>
        ))}

        <svg className="cables" width={JACK_X + 1} height={height} aria-hidden="true">
          {usages.map((usage, index) => {
            const place = placeOf(index, usages.length)
            const row = devices.findIndex((device) => device.defaultFor.includes(usage))
            if (row < 0) return null
            const path = cablePath(height / 2 + place * PLUG_SPREAD, (row + 0.5) * ROW_HEIGHT + place * JACK_SPREAD)
            return <path key={usage} className="cable" data-usage={usage} d={path} style={{ d: `path("${path}")` } as CSSProperties} />
          })}
        </svg>

        <ul className="rows">
          {devices.map((device) => {
            const { model, role } = splitName(device.name)
            return (
              <li key={device.id} className="row">
                <span className="jacks">
                  {usages.map((usage) => (
                    <input
                      key={usage}
                      type="radio"
                      className="jack"
                      name={`${flow}-${usage}`}
                      data-usage={usage}
                      data-pending={pending?.deviceId === device.id && pending.usage === usage}
                      aria-label={`${labels[usage]}: ${device.name}`}
                      title={labels[usage]}
                      checked={device.defaultFor.includes(usage)}
                      disabled={pending !== null}
                      onChange={() => switchDefault.mutate({ deviceId: device.id, usage })}
                    />
                  ))}
                </span>
                <span className="device-name" title={device.name}>
                  <strong>{model}</strong>
                  {role && <small>{role}</small>}
                </span>
                {device.defaultFor.length === 0 && (
                  <button
                    type="button"
                    className="action icon hide"
                    aria-label={`Hide ${device.name}`}
                    title="Hide from this list"
                    disabled={isChanging(setAudioHidden, device.id)}
                    onClick={() => setAudioHidden.mutate({ deviceId: device.id, isHidden: true })}
                  >
                    <HideIcon />
                  </button>
                )}
              </li>
            )
          })}
        </ul>
      </div>
      {switchDefault.isError && (
        <p className="alert" role="alert">
          The system did not confirm the switch. Check that the device is still on and try again.
        </p>
      )}
      {setAudioHidden.isError && <p className="alert" role="alert">The change was not saved. Try again.</p>}
      {hidden.length > 0 && <HiddenDevices devices={hidden} setAudioHidden={setAudioHidden} />}
    </>
  )
}
