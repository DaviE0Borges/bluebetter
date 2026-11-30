import { Battery } from './battery'
import type { WirelessDevice } from './bridge'
import { KindIcon } from './icons'
import { usePanel, useSetConnected } from './use-panel'

const describeBattery = ({ batteryPercent, isConnected }: WirelessDevice) => {
  if (batteryPercent === null) return 'Battery not reported'
  return isConnected ? `Battery at ${batteryPercent}%` : `Last known battery: ${batteryPercent}%`
}

const DeviceRow = ({ device }: { device: WirelessDevice }) => {
  const setConnected = useSetConnected()
  const { lowBatteryPercent } = usePanel().preferences
  const { isConnected, batteryPercent } = device
  const action = isConnected ? 'Disconnect' : 'Connect'
  const busyAction = isConnected ? 'Disconnecting…' : 'Connecting…'

  return (
    <li className="device" data-connected={isConnected}>
      <KindIcon kind={device.kind} />
      <div className="device-text">
        <strong title={device.name}>{device.name}</strong>
        <span className="battery">
          {batteryPercent !== null && <Battery percent={batteryPercent} lowPercent={lowBatteryPercent} />}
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
            ? 'The device is still connected. Try again.'
            : 'The device did not respond. Turn it on, bring it closer, and try again.'}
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
    return <p className="empty">No paired devices. Add one in the Bluetooth tab.</p>
  }

  return (
    <section className="devices" aria-label="Devices">
      <Rows devices={actionable} />
      {selfConnecting.length > 0 && (
        <details>
          <summary>Other paired devices ({selfConnecting.length})</summary>
          <p className="empty">These connect on their own when you turn them on.</p>
          <Rows devices={selfConnecting} />
        </details>
      )}
    </section>
  )
}
