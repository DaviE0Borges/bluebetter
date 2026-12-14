import { Battery } from './battery'
import type { WirelessDevice } from './bridge'
import { Fold } from './fold'
import { KindIcon, ReconnectIcon } from './icons'
import { usePanel, useReconnect, useSetConnected } from './use-panel'

const describeBattery = ({ batteryPercent, isConnected }: WirelessDevice) => {
  if (batteryPercent === null) return 'Battery not reported'
  return isConnected ? `Battery at ${batteryPercent}%` : `Last known battery: ${batteryPercent}%`
}

const DeviceRow = ({ device }: { device: WirelessDevice }) => {
  const setConnected = useSetConnected()
  const reconnect = useReconnect()
  const isBusy = setConnected.isPending || reconnect.isPending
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
        <div className="buttons">
          {isConnected && (
            <button
              type="button"
              className="action icon"
              aria-label={`Reconnect ${device.name}`}
              title={reconnect.isPending ? 'Reconnecting…' : 'Reconnect, if the sound is stuck or silent'}
              data-pending={reconnect.isPending}
              disabled={isBusy}
              onClick={() => reconnect.mutate(device.id)}
            >
              <ReconnectIcon />
            </button>
          )}
          <button
            type="button"
            className="action"
            data-primary={!isConnected}
            aria-label={`${action} ${device.name}`}
            disabled={isBusy}
            onClick={() => setConnected.mutate({ deviceId: device.id, isConnected: !isConnected })}
          >
            {setConnected.isPending ? busyAction : reconnect.isPending ? 'Reconnecting…' : action}
          </button>
        </div>
      )}
      {reconnect.isError && (
        <p className="alert" role="alert">The device did not come back. Turn it on, bring it closer, and connect it again.</p>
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

const OtherDevices = ({ devices }: { devices: WirelessDevice[] }) => (
  <Fold label={`Other paired devices (${devices.length})`}>
    <p className="empty">These connect on their own when you turn them on.</p>
    <Rows devices={devices} />
  </Fold>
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
        <OtherDevices devices={selfConnecting} />
      )}
    </section>
  )
}
