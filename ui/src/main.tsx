import '@fontsource-variable/archivo/wdth.css'
import './panel.css'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './app'
import { createDemoBridge } from './demo-bridge'
import { createQueryClient } from './use-panel'
import { createWebKitHost } from './webkit-host'
import { createWebViewBridge } from './webview-bridge'

const root = document.getElementById('root')
if (!root) throw new Error('#root is missing')

const host = window.chrome?.webview ?? createWebKitHost(window)
const bridge = host ? createWebViewBridge(host) : createDemoBridge()

createRoot(root).render(
  <StrictMode>
    <App bridge={bridge} queryClient={createQueryClient(bridge)} />
  </StrictMode>,
)
