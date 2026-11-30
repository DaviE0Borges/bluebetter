import type { WirelessDevice } from './bridge'
import { KindIcon } from './icons'
import { useSetConnected } from './use-panel'

const LOW_BATTERY_PERCENT = 20

const describeBattery = ({ batteryPercent, isConnected }: WirelessDevice) => {
  if (batteryPercent === null) return 'Bateria não informada'
  return isConnected ? `Bateria em ${batteryPercent}%` : `Última bateria conhecida: ${batteryPercent}%`
}

const DeviceRow = ({ device }: { device: WirelessDevice }) => {
  const setConnected = useSetConnected()
  const { isConnected, batteryPercent } = device
  const action = isConnected ? 'Desconectar' : 'Conectar'
  const busyAction = isConnected ? 'Desconectando…' : 'Conectando…'

  return (
    <li
      className="device"
      data-connected={isConnected}
      data-low={batteryPercent !== null && batteryPercent <= LOW_BATTERY_PERCENT}
    >
      <KindIcon kind={device.kind} />
      <div className="device-text">
        <strong title={device.name}>{device.name}</strong>
        <span className="battery">
          {batteryPercent !== null && (
            <span className="level" aria-hidden="true">
              <span style={{ width: `${batteryPercent}%` }} />
            </span>
          )}
          {describeBattery(device)}
        </span>
      </div>
      {device.canToggle && (
        <button
          type="button"
          className="action"
          data-primary={!isConnected}
          aria-label={`${action} ${device.name}`}
          disabled={setConnected.isPending}
          onClick={() => setConnected.mutate({ deviceId: device.id, isConnected: !isConnected })}
        >
          {setConnected.isPending ? busyAction : action}
        </button>
      )}
      {setConnected.isError && (
        <p className="alert" role="alert">
          {isConnected
            ? 'O aparelho continua conectado. Tente de novo.'
            : 'O aparelho não respondeu. Ligue-o, aproxime do computador e tente de novo.'}
        </p>
      )}
    </li>
  )
}

const Rows = ({ devices }: { devices: WirelessDevice[] }) => (
  <ul>
    {devices.map((device) => (
      <DeviceRow key={device.id} device={device} />
    ))}
  </ul>
)

export const Devices = ({ devices }: { devices: WirelessDevice[] }) => {
  const isActionable = (device: WirelessDevice) => device.isConnected || device.canToggle
  const actionable = devices.filter(isActionable)
  const selfConnecting = devices.filter((device) => !isActionable(device))

  if (devices.length === 0) {
    return <p className="empty">Nenhum aparelho pareado. Pareie pelo sistema e ele aparece aqui.</p>
  }

  return (
    <section className="devices" aria-label="Aparelhos">
      <Rows devices={actionable} />
      {selfConnecting.length > 0 && (
        <details>
          <summary>Outros pareados ({selfConnecting.length})</summary>
          <p className="empty">Estes conectam sozinhos quando você liga o aparelho.</p>
          <Rows devices={selfConnecting} />
        </details>
      )}
    </section>
  )
}
