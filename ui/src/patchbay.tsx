import type { CSSProperties } from 'react'
import type { AudioDevice, AudioFlow, AudioUsage } from './bridge'
import { UsageIcon } from './icons'
import { useSwitchDefault } from './use-panel'

const USAGES: readonly AudioUsage[] = ['general', 'communications']
const USAGE_LABELS: Record<AudioFlow, Record<AudioUsage, string>> = {
  output: { general: 'Sound', communications: 'Calls' },
  input: { general: 'Recording', communications: 'Calls' },
}

// The geometry lives here and reaches CSS through variables, so cables and jacks never drift apart.
const ROW_HEIGHT = 54
const JACK_OFFSET = { general: -13, communications: 13 } as const
const PLUG_X = 62
const JACK_X = 132
const PLUG_GAP = { general: -38, communications: 38 } as const
const MIN_ROWS = 3

const cablePath = (fromY: number, toY: number) => {
  const bend = (JACK_X - PLUG_X) * 0.7
  return `M ${PLUG_X} ${fromY} C ${PLUG_X + bend} ${fromY} ${JACK_X - bend} ${toY} ${JACK_X} ${toY}`
}

const splitName = (name: string) => {
  const match = /^(.+?) \((.+)\)$/.exec(name)
  return { model: match?.[2] ?? name, role: match?.[1] ?? null }
}

export const Patchbay = ({ flow, devices }: { flow: AudioFlow; devices: AudioDevice[] }) => {
  const switchDefault = useSwitchDefault()
  const labels = USAGE_LABELS[flow]
  const height = Math.max(devices.length, MIN_ROWS) * ROW_HEIGHT
  const pending = switchDefault.isPending ? switchDefault.variables : null

  if (devices.length === 0) {
    return <p className="empty">No active device. Connect one and it shows up here.</p>
  }

  return (
    <>
      <div className="patchbay" style={{ height, '--row': `${ROW_HEIGHT}px`, '--jack-x': `${JACK_X}px` } as CSSProperties}>
        {USAGES.map((usage) => (
          <div key={usage} className="plug" data-usage={usage} style={{ top: height / 2 + PLUG_GAP[usage], width: PLUG_X }}>
            <UsageIcon usage={usage} flow={flow} />
            <span>{labels[usage]}</span>
          </div>
        ))}

        <svg className="cables" width={JACK_X + 1} height={height} aria-hidden="true">
          {USAGES.map((usage) => {
            const row = devices.findIndex((device) => device.defaultFor.includes(usage))
            if (row < 0) return null
            const path = cablePath(height / 2 + PLUG_GAP[usage], (row + 0.5) * ROW_HEIGHT + JACK_OFFSET[usage])
            return <path key={usage} className="cable" data-usage={usage} d={path} style={{ d: `path("${path}")` } as CSSProperties} />
          })}
        </svg>

        <ul className="rows">
          {devices.map((device) => {
            const { model, role } = splitName(device.name)
            return (
              <li key={device.id} className="row">
                <span className="jacks">
                  {USAGES.map((usage) => (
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
    </>
  )
}
