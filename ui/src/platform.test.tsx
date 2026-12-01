import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import { panelSchema, type Bridge, type Panel } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { createQueryClient } from './use-panel'
import { createWebKitHost } from './webkit-host'

const LINUX: Panel['platform'] = { name: 'Linux', audioUsages: ['general'], hasTaskbarStrip: false }

const renderOn = async (platform: Panel['platform']) => {
  const demo = createDemoBridge(0)
  const bridge: Bridge = { ...demo, readPanel: async () => ({ ...panelSchema.parse(await demo.readPanel()), platform }) }
  const { container } = render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  await screen.findByRole('tab', { name: 'Home' })
  return { user: userEvent.setup(), container }
}

afterEach(cleanup)

describe('a platform with a single audio default', () => {
  it('draws only the cable it supports', async () => {
    const { container } = await renderOn(LINUX)
    expect(container.querySelectorAll('.plug')).toHaveLength(1)
    expect(container.querySelectorAll('.cable')).toHaveLength(1)
    expect(screen.queryByRole('radio', { name: /^Calls/ })).toBeNull()
  })

  it('offers no settings that do nothing there', async () => {
    const { user } = await renderOn(LINUX)
    await user.click(screen.getByRole('tab', { name: 'Customize' }))
    expect(screen.queryByText('Calls color')).toBeNull()
    expect(screen.queryByRole('switch', { name: 'Hide in full screen' })).toBeNull()
    expect(screen.getByRole('switch', { name: 'Show percentage in the tray' })).toBeTruthy()
    expect(screen.getByRole('switch', { name: 'Start at login' })).toBeTruthy()
  })
})

describe('WebKit host', () => {
  it('is absent outside the Linux app', () => {
    expect(createWebKitHost(window)).toBeNull()
  })

  it('carries messages both ways', () => {
    const postMessage = vi.fn()
    const listener = vi.fn()
    window.webkit = { messageHandlers: { bluebetter: { postMessage } } }
    const host = createWebKitHost(window)
    host?.addEventListener('message', listener)
    host?.postMessage('hello')
    window.receiveFromApp?.({ type: 'changed' })

    expect(postMessage).toHaveBeenCalledExactlyOnceWith('hello')
    expect(listener).toHaveBeenCalledExactlyOnceWith({ data: { type: 'changed' } })
    delete window.webkit
  })
})
