import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import { panelSchema, type Bridge } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { createQueryClient } from './use-panel'

const renderWith = async (readyVersion: string | null, installUpdate: Bridge['installUpdate'] = async () => {}) => {
  const demo = createDemoBridge(0)
  const bridge: Bridge = {
    ...demo,
    installUpdate,
    readPanel: async () => ({ ...panelSchema.parse(await demo.readPanel()), readyVersion }),
  }
  render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  await waitFor(() => expect(screen.queryByText('Reading devices…')).toBeNull())
  return userEvent.setup()
}

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

describe('update notice', () => {
  it('stays out of the way when there is nothing new', async () => {
    await renderWith(null)
    expect(screen.queryByRole('region', { name: 'Update' })).toBeNull()
  })

  it('names the version and waits for the click', async () => {
    const install = vi.fn(async () => {})
    const user = await renderWith('0.5.0', install)
    expect(screen.getByText('Version 0.5.0 is ready.')).toBeTruthy()
    expect(install).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'Restart to update' }))
    expect(install).toHaveBeenCalledOnce()
    const busy = await screen.findByRole<HTMLButtonElement>('button', { name: 'Restarting…' })
    expect(busy.disabled).toBe(true)
  })

  it('shows the failure and lets the user try again', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const user = await renderWith('0.5.0', async () => {
      throw new Error('unexpected')
    })
    await user.click(screen.getByRole('button', { name: 'Restart to update' }))

    expect((await screen.findByRole('alert')).textContent).toContain('did not start')
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Restart to update' }).disabled).toBe(false)
  })
})
