import { useId, useState, type FormEvent } from 'react'
import { isValidName, MAX_NAME_LENGTH, type Discovery, type FailureReason, type WirelessDevice } from './bridge'
import { KindIcon } from './icons'
import { byMostRecent, describeLastConnected } from './last-connected'
import {
  failureReason,
  usePair,
  usePairingAnswer,
  usePairingPrompt,
  useDiscovery,
  usePanel,
  useRenameDevice,
  useSetDiscovery,
  useSetSwitchOnConnect,
  useUnpair,
} from './use-panel'

const PAIR_ERRORS: Partial<Record<FailureReason, string>> = {
  refused: 'Pairing was refused. Check the code and try again.',
  notSupported: 'This device needs a kind of pairing BlueBetter does not support. Use your system’s Bluetooth settings.',
  unreachable: 'The device did not respond. Put it in pairing mode, keep it close, and try again.',
  deviceUnavailable: 'The device is no longer in range. Search again.',
}
const PAIR_FALLBACK = 'Pairing failed. Try again.'

const Prompt = () => {
  const prompt = usePairingPrompt()
  const answer = usePairingAnswer()
  if (!prompt) return null

  return (
    <section className="prompt" role="alertdialog" aria-label="Pairing code">
      <p>
        {prompt.needsAnswer
          ? `Does this code match the one on ${prompt.deviceName}?`
          : `Type this code on ${prompt.deviceName}.`}
      </p>
      <strong className="pin">{prompt.pin}</strong>
      {prompt.needsAnswer && (
        <div className="buttons">
          <button type="button" className="action" data-primary onClick={() => answer.mutate(true)}>It matches</button>
          <button type="button" className="action" onClick={() => answer.mutate(false)}>It does not match</button>
        </div>
      )}
    </section>
  )
}

const Nearby = ({ discovery }: { discovery: Discovery }) => {
  const pair = usePair()
  const reason = pair.isError ? failureReason(pair.error) : null

  return (
    <>
      <ul>
        {discovery.devices.map((device) => (
          <li key={device.id} className="device" data-connected="true">
            <KindIcon kind={device.kind} />
            <div className="device-text">
              <strong title={device.name}>{device.name}</strong>
            </div>
            <button
              type="button"
              className="action"
              data-primary
              aria-label={`Pair ${device.name}`}
              disabled={pair.isPending}
              onClick={() => pair.mutate(device.id)}
            >
              {pair.isPending && pair.variables === device.id ? 'Pairing…' : 'Pair'}
            </button>
          </li>
        ))}
      </ul>
      {pair.isSuccess && <p className="success" role="status">Device paired.</p>}
      {pair.isError && <p className="alert" role="alert">{(reason && PAIR_ERRORS[reason]) ?? PAIR_FALLBACK}</p>}
    </>
  )
}

const PairNew = () => {
  const discovery = useDiscovery()
  const setDiscovery = useSetDiscovery()

  return (
    <section aria-label="Add a device">
      <div className="heading">
        <h2>Add a device</h2>
        <button
          type="button"
          className="action"
          data-primary={!discovery.isSearching}
          disabled={setDiscovery.isPending}
          onClick={() => setDiscovery.mutate(!discovery.isSearching)}
        >
          {discovery.isSearching ? 'Stop searching' : 'Search'}
        </button>
      </div>
      <p className="empty" aria-live="polite">
        {discovery.isSearching
          ? 'Searching. Put the device in pairing mode and keep it close.'
          : 'The search lasts one minute and stops when the panel closes.'}
      </p>
      {setDiscovery.isError && (
        <p className="alert" role="alert">The search did not start. Check that Bluetooth is on.</p>
      )}
      <Prompt />
      <Nearby discovery={discovery} />
    </section>
  )
}

const RenameForm = ({ device, onClose }: { device: WirelessDevice; onClose: () => void }) => {
  const rename = useRenameDevice()
  const isRenamed = device.id in usePanel().deviceSettings.names
  const [draft, setDraft] = useState(device.name)
  const name = draft.trim()
  const isInvalid = !isValidName(name)
  const hintId = useId()

  const save = (newName: string | null) => rename.mutate({ deviceId: device.id, name: newName }, { onSuccess: onClose })
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!isInvalid) save(name)
  }

  return (
    <form className="confirm" aria-label={`Rename ${device.name}`} onSubmit={submit}>
      <label className="name-field">
        <span>Name in BlueBetter</span>
        <input
          type="text"
          className="text"
          value={draft}
          maxLength={MAX_NAME_LENGTH}
          spellCheck={false}
          autoFocus
          aria-invalid={isInvalid}
          aria-describedby={hintId}
          onChange={(event) => setDraft(event.target.value)}
        />
      </label>
      <p className="empty" id={hintId}>
        {isInvalid ? `Use 1 to ${MAX_NAME_LENGTH} characters.` : 'Your system keeps its own name.'}
      </p>
      <div className="buttons">
        <button type="submit" className="action" data-primary disabled={isInvalid || rename.isPending}>Save</button>
        {isRenamed && (
          <button type="button" className="action" disabled={rename.isPending} onClick={() => save(null)}>
            Use system name
          </button>
        )}
        <button type="button" className="action" disabled={rename.isPending} onClick={onClose}>Cancel</button>
      </div>
      {rename.isError && <p className="alert" role="alert">The name was not saved. Try again.</p>}
    </form>
  )
}

const hasAudio = (device: WirelessDevice) => device.kind === 'headphones' || device.kind === 'speaker'

const SwitchOnConnectField = ({ device }: { device: WirelessDevice }) => {
  const setSwitchOnConnect = useSetSwitchOnConnect()
  const isOn = usePanel().deviceSettings.switchOnConnect.includes(device.id)

  return (
    <>
      <label className="field switch row-switch">
        <span>Use for sound when it connects</span>
        <input
          type="checkbox"
          role="switch"
          aria-label={`Use ${device.name} for sound when it connects`}
          checked={setSwitchOnConnect.isPending ? setSwitchOnConnect.variables.isOn : isOn}
          disabled={setSwitchOnConnect.isPending}
          onChange={(event) => setSwitchOnConnect.mutate({ deviceId: device.id, isOn: event.target.checked })}
        />
      </label>
      {setSwitchOnConnect.isError && <p className="alert" role="alert">The change was not saved. Try again.</p>}
    </>
  )
}

const PairedRow = ({ device }: { device: WirelessDevice }) => {
  const [isConfirming, setIsConfirming] = useState(false)
  const [isRenaming, setIsRenaming] = useState(false)
  const unpair = useUnpair()

  return (
    <li className="device" data-connected={device.isConnected}>
      <KindIcon kind={device.kind} />
      <div className="device-text">
        <strong title={device.name}>{device.name}</strong>
        <span className="battery">{device.isConnected ? 'Connected now' : describeLastConnected(device.lastConnected)}</span>
      </div>
      {!isConfirming && !isRenaming && (
        <div className="buttons">
          <button type="button" className="action" aria-label={`Rename ${device.name}`} onClick={() => setIsRenaming(true)}>
            Rename
          </button>
          <button type="button" className="action" aria-label={`Remove ${device.name}`} onClick={() => setIsConfirming(true)}>
            Remove
          </button>
        </div>
      )}
      {isRenaming && <RenameForm device={device} onClose={() => setIsRenaming(false)} />}
      {hasAudio(device) && !isConfirming && !isRenaming && <SwitchOnConnectField device={device} />}
      {isConfirming && (
        <div className="confirm">
          <p>
            {device.isConnected && 'It is in use and will disconnect. '}
            You will need to pair it again to use it.
          </p>
          <div className="buttons">
            <button
              type="button"
              className="action"
              data-danger
              aria-label={`Remove ${device.name} for good`}
              disabled={unpair.isPending}
              onClick={() => unpair.mutate(device.id)}
            >
              {unpair.isPending ? 'Removing…' : 'Remove'}
            </button>
            <button type="button" className="action" disabled={unpair.isPending} onClick={() => setIsConfirming(false)}>
              Keep
            </button>
          </div>
        </div>
      )}
      {unpair.isError && (
        <p className="alert" role="alert">Your system did not confirm the removal. Try again or use its Bluetooth settings.</p>
      )}
    </li>
  )
}

export const BluetoothTab = ({ devices }: { devices: WirelessDevice[] }) => (
  <>
    <PairNew />
    <section className="section" aria-label="Paired devices">
      <h2>Paired</h2>
      {devices.length === 0 && <p className="empty">No paired devices. Search for one above.</p>}
      <ul>
        {devices.toSorted(byMostRecent).map((device) => (
          <PairedRow key={device.id} device={device} />
        ))}
      </ul>
    </section>
  </>
)
