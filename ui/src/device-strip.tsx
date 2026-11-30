import { useState } from 'react'
import type { WirelessDevice } from './bridge'
import { KindIcon } from './icons'
import { useSetConnected } from './use-panel'

const LOW_BATTERY_PERCENT = 20
const DETAILS_ID = 'device-details'

const describeBattery = ({ batteryPercent, isConnected }: WirelessDevice) => {
  if (batteryPercent === null) return 'Bateria não informada'
  return isConnected ? `Bateria em ${batteryPercent}%` : `Última bateria conhecida: ${batteryPercent}%`
}

const describeState = (device: WirelessDevice) => (device.isConnected ? 'Conectado' : 'Desconectado')

const Details = ({ device }: { device: WirelessDevice }) => {
  const setConnected = useSetConnected()
  const idleLabel = device.isConnected ? 'Desconectar' : 'Conectar'
  const busyLabel = device.isConnected ? 'Desconectando…' : 'Conectando…'

  return (
    <section className="details" id={DETAILS_ID} aria-label={device.name}>
      <div>
        <strong>{device.name}</strong>
        <p>{describeState(device)}. {describeBattery(device)}.</p>
        {!device.canToggle && !device.isConnected && <p>Para conectar, ligue ou acorde o próprio aparelho.</p>}
      </div>
      {device.canToggle && (
        <button
          type="button"
          className="action"
          disabled={setConnected.isPending}
          onClick={() => setConnected.mutate({ deviceId: device.id, isConnected: !device.isConnected })}
        >
          {setConnected.isPending ? busyLabel : idleLabel}
        </button>
      )}
      {setConnected.isError && (
        <p className="alert" role="alert">
          {device.isConnected
            ? 'O aparelho continua conectado. Tente de novo.'
            : 'O aparelho não respondeu. Ligue-o, aproxime do computador e tente de novo.'}
        </p>
      )}
    </section>
  )
}

export const DeviceStrip = ({ devices }: { devices: WirelessDevice[] }) => {
  const [openId, setOpenId] = useState<string | null>(null)
  const open = devices.find((device) => device.id === openId)

  if (devices.length === 0) {
    return <p className="empty">Nenhum aparelho pareado. Pareie pelo sistema e ele aparece aqui.</p>
  }

  return (
    <>
      <ul className="strip">
        {devices.map((device) => (
          <li key={device.id}>
            <button
              type="button"
              className="device"
              data-connected={device.isConnected}
              data-low={device.batteryPercent !== null && device.batteryPercent <= LOW_BATTERY_PERCENT}
              aria-expanded={device.id === openId}
              aria-controls={device.id === openId ? DETAILS_ID : undefined}
              aria-label={`${device.name}. ${describeState(device)}. ${describeBattery(device)}`}
              title={device.name}
              onClick={() => setOpenId(device.id === openId ? null : device.id)}
            >
              <KindIcon kind={device.kind} />
              <span className="percent">{device.batteryPercent === null ? '–' : `${device.batteryPercent}%`}</span>
              <span className="level">
                <span style={{ width: `${device.batteryPercent ?? 0}%` }} />
              </span>
            </button>
          </li>
        ))}
      </ul>
      {open && <Details key={open.id} device={open} />}
    </>
  )
}
