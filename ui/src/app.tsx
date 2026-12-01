import { type QueryClient, QueryClientProvider, QueryErrorResetBoundary } from '@tanstack/react-query'
import { Suspense, useState } from 'react'
import { ErrorBoundary } from 'react-error-boundary'
import { BluetoothTab } from './bluetooth-tab'
import type { AudioFlow, Bridge } from './bridge'
import { Devices } from './devices'
import { Logo } from './logo'
import { Patchbay } from './patchbay'
import { PreferencesTab } from './preferences-tab'
import { ThemeStyle } from './theme'
import { UpdateNotice } from './update-notice'
import { BridgeContext, useBridge, usePanel } from './use-panel'

const FLOWS: readonly { flow: AudioFlow; label: string }[] = [
  { flow: 'output', label: 'Output' },
  { flow: 'input', label: 'Microphone' },
]

const HomeTab = () => {
  const { audio, wireless } = usePanel()
  const [flow, setFlow] = useState<AudioFlow>('output')

  return (
    <>
      <Devices devices={wireless} />

      <fieldset className="flows">
        <legend className="visually-hidden">Audio device type</legend>
        {FLOWS.map((option) => (
          <label key={option.flow}>
            <input type="radio" name="flow" checked={flow === option.flow} onChange={() => setFlow(option.flow)} />
            <span>{option.label}</span>
          </label>
        ))}
      </fieldset>

      <Patchbay key={flow} flow={flow} devices={audio.filter((device) => device.flow === flow)} />
    </>
  )
}

const TABS = [
  { id: 'home', label: 'Home' },
  { id: 'bluetooth', label: 'Bluetooth' },
  { id: 'preferences', label: 'Customize' },
] as const

type TabId = (typeof TABS)[number]['id']

const Panel = () => {
  const { isDemo } = useBridge()
  const { wireless, preferences, readyVersion } = usePanel()
  const [tab, setTab] = useState<TabId>('home')

  return (
    <>
      <ThemeStyle preferences={preferences} />
      <main className="panel">
        <h1 className="visually-hidden">BlueBetter</h1>
        <div className="top">
          <Logo />
          <div className="tabs" role="tablist">
            {TABS.map(({ id, label }) => (
              <button
                key={id}
                type="button"
                role="tab"
                id={`tab-${id}`}
                aria-selected={tab === id}
                aria-controls="tab-panel"
                onClick={() => setTab(id)}
              >
                {label}
              </button>
            ))}
          </div>
        </div>
        {readyVersion !== null && <UpdateNotice version={readyVersion} />}
        <div role="tabpanel" id="tab-panel" aria-labelledby={`tab-${tab}`}>
          {tab === 'home' && <HomeTab />}
          {tab === 'bluetooth' && <BluetoothTab devices={wireless} />}
          {tab === 'preferences' && <PreferencesTab preferences={preferences} />}
        </div>
        {isDemo && <p className="demo">Demo data. Nothing changes on your computer.</p>}
      </main>
    </>
  )
}

export const App = ({ bridge, queryClient }: { bridge: Bridge; queryClient: QueryClient }) => (
  <BridgeContext value={bridge}>
    <QueryClientProvider client={queryClient}>
      <QueryErrorResetBoundary>
        {({ reset }) => (
          <ErrorBoundary
            onReset={reset}
            onError={(error) => console.error('panel', error)}
            fallbackRender={({ resetErrorBoundary }) => (
              <main className="panel">
                <p className="alert" role="alert">Could not read your devices.</p>
                <button type="button" className="action" onClick={resetErrorBoundary}>Read again</button>
              </main>
            )}
          >
            <Suspense fallback={<main className="panel"><p className="empty">Reading devices…</p></main>}>
              <Panel />
            </Suspense>
          </ErrorBoundary>
        )}
      </QueryErrorResetBoundary>
    </QueryClientProvider>
  </BridgeContext>
)
