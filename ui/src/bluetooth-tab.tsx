import { useState } from 'react'
import type { Discovery, FailureReason, WirelessDevice } from './bridge'
import { KindIcon } from './icons'
import { byMostRecent, describeLastConnected } from './last-connected'
import { failureReason, usePair, usePairingAnswer, usePairingPrompt, useDiscovery, useSetDiscovery, useUnpair } from './use-panel'

const PAIR_ERRORS: Partial<Record<FailureReason, string>> = {
  refused: 'O pareamento foi recusado. Confira o código e tente de novo.',
  notSupported: 'Este aparelho pede um tipo de pareamento que o painel não faz. Use as Configurações do Windows.',
  unreachable: 'O aparelho não respondeu. Deixe-o em modo de pareamento, por perto, e tente de novo.',
  deviceUnavailable: 'O aparelho saiu da busca. Procure de novo.',
}
const PAIR_FALLBACK = 'O pareamento falhou. Tente de novo.'

const Prompt = () => {
  const prompt = usePairingPrompt()
  const answer = usePairingAnswer()
  if (!prompt) return null

  return (
    <section className="prompt" role="alertdialog" aria-label="Código de pareamento">
      <p>
        {prompt.needsAnswer
          ? `O código abaixo é igual ao que aparece em ${prompt.deviceName}?`
          : `Digite este código em ${prompt.deviceName}.`}
      </p>
      <strong className="pin">{prompt.pin}</strong>
      {prompt.needsAnswer && (
        <div className="buttons">
          <button type="button" className="action" data-primary onClick={() => answer.mutate(true)}>É igual</button>
          <button type="button" className="action" onClick={() => answer.mutate(false)}>É diferente</button>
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
              aria-label={`Parear ${device.name}`}
              disabled={pair.isPending}
              onClick={() => pair.mutate(device.id)}
            >
              {pair.isPending && pair.variables === device.id ? 'Pareando…' : 'Parear'}
            </button>
          </li>
        ))}
      </ul>
      {pair.isSuccess && <p className="success" role="status">Aparelho pareado.</p>}
      {pair.isError && <p className="alert" role="alert">{(reason && PAIR_ERRORS[reason]) ?? PAIR_FALLBACK}</p>}
    </>
  )
}

const PairNew = () => {
  const discovery = useDiscovery()
  const setDiscovery = useSetDiscovery()

  return (
    <section aria-label="Conectar aparelho novo">
      <div className="heading">
        <h2>Conectar novo</h2>
        <button
          type="button"
          className="action"
          data-primary={!discovery.isSearching}
          disabled={setDiscovery.isPending}
          onClick={() => setDiscovery.mutate(!discovery.isSearching)}
        >
          {discovery.isSearching ? 'Parar busca' : 'Procurar aparelhos'}
        </button>
      </div>
      <p className="empty" aria-live="polite">
        {discovery.isSearching
          ? 'Procurando. Deixe o aparelho em modo de pareamento e por perto.'
          : 'A busca dura um minuto e para quando o painel fecha.'}
      </p>
      {setDiscovery.isError && (
        <p className="alert" role="alert">A busca não começou. Veja se o Bluetooth do computador está ligado.</p>
      )}
      <Prompt />
      <Nearby discovery={discovery} />
    </section>
  )
}

const PairedRow = ({ device }: { device: WirelessDevice }) => {
  const [isConfirming, setIsConfirming] = useState(false)
  const unpair = useUnpair()

  return (
    <li className="device" data-connected={device.isConnected}>
      <KindIcon kind={device.kind} />
      <div className="device-text">
        <strong title={device.name}>{device.name}</strong>
        <span className="battery">{device.isConnected ? 'Conectado agora' : describeLastConnected(device.lastConnected)}</span>
      </div>
      {!isConfirming && (
        <button type="button" className="action" aria-label={`Remover ${device.name}`} onClick={() => setIsConfirming(true)}>
          Remover
        </button>
      )}
      {isConfirming && (
        <div className="confirm">
          <p>
            {device.isConnected && 'Ele está em uso agora e vai desconectar. '}
            Para usar de novo, será preciso parear outra vez.
          </p>
          <div className="buttons">
            <button
              type="button"
              className="action"
              data-danger
              aria-label={`Remover ${device.name} de vez`}
              disabled={unpair.isPending}
              onClick={() => unpair.mutate(device.id)}
            >
              {unpair.isPending ? 'Removendo…' : 'Remover'}
            </button>
            <button type="button" className="action" disabled={unpair.isPending} onClick={() => setIsConfirming(false)}>
              Manter
            </button>
          </div>
        </div>
      )}
      {unpair.isError && (
        <p className="alert" role="alert">O Windows não confirmou a remoção. Tente de novo ou use as Configurações.</p>
      )}
    </li>
  )
}

export const BluetoothTab = ({ devices }: { devices: WirelessDevice[] }) => (
  <>
    <PairNew />
    <section className="section" aria-label="Aparelhos pareados">
      <h2>Pareados</h2>
      {devices.length === 0 && <p className="empty">Nenhum aparelho pareado. Procure um acima.</p>}
      <ul>
        {devices.toSorted(byMostRecent).map((device) => (
          <PairedRow key={device.id} device={device} />
        ))}
      </ul>
    </section>
  </>
)
