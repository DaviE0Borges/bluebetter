import { QueryClient, QueryClientProvider, QueryErrorResetBoundary } from '@tanstack/react-query'
import { Suspense, useState } from 'react'
import { ErrorBoundary } from 'react-error-boundary'
import type { AudioFlow, Bridge } from './bridge'
import { DeviceStrip } from './device-strip'
import { Patchbay } from './patchbay'
import { BridgeContext, useBridge, usePanel } from './use-panel'

const FLOWS: readonly { flow: AudioFlow; label: string }[] = [
  { flow: 'output', label: 'Saída' },
  { flow: 'input', label: 'Microfone' },
]

const Panel = () => {
  const { isDemo } = useBridge()
  const { audio, wireless } = usePanel()
  const [flow, setFlow] = useState<AudioFlow>('output')

  return (
    <main className="panel">
      <h1 className="visually-hidden">Dispositivos</h1>
      <DeviceStrip devices={wireless} />

      <fieldset className="flows">
        <legend className="visually-hidden">Tipo de dispositivo de áudio</legend>
        {FLOWS.map((option) => (
          <label key={option.flow}>
            <input
              type="radio"
              name="flow"
              checked={flow === option.flow}
              onChange={() => setFlow(option.flow)}
            />
            <span>{option.label}</span>
          </label>
        ))}
      </fieldset>

      <Patchbay key={flow} flow={flow} devices={audio.filter((device) => device.flow === flow)} />
      {isDemo && <p className="demo">Dados de demonstração. Nada muda no computador.</p>}
    </main>
  )
}

export const App = ({ bridge }: { bridge: Bridge }) => {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { retry: false } } }))

  return (
    <BridgeContext value={bridge}>
      <QueryClientProvider client={queryClient}>
        <QueryErrorResetBoundary>
          {({ reset }) => (
            <ErrorBoundary
              onReset={reset}
              onError={(error) => console.error('painel', error)}
              fallbackRender={({ resetErrorBoundary }) => (
                <main className="panel">
                  <p className="alert" role="alert">Não foi possível ler os dispositivos.</p>
                  <button type="button" className="action" onClick={resetErrorBoundary}>Ler de novo</button>
                </main>
              )}
            >
              <Suspense fallback={<main className="panel"><p className="empty">Lendo dispositivos…</p></main>}>
                <Panel />
              </Suspense>
            </ErrorBoundary>
          )}
        </QueryErrorResetBoundary>
      </QueryClientProvider>
    </BridgeContext>
  )
}
