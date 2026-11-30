import '@fontsource-variable/archivo/wdth.css'
import './panel.css'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './app'
import { createDemoBridge } from './demo-bridge'

const root = document.getElementById('root')
if (!root) throw new Error('#root ausente')

createRoot(root).render(
  <StrictMode>
    <App bridge={createDemoBridge()} />
  </StrictMode>,
)
