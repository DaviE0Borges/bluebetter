import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import type { Bridge } from './bridge'
import { DEFAULT_PREFERENCES } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { createQueryClient } from './use-panel'

const renderWith = async (overrides: Partial<Bridge> = {}) => {
  const bridge = { ...createDemoBridge(0), ...overrides }
  render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  await waitFor(() => expect(screen.queryByText('Lendo dispositivos…')).toBeNull())
  return userEvent.setup()
}

const isPlugged = (label: RegExp) => screen.getByRole<HTMLInputElement>('radio', { name: label }).checked
const fail = async () => {
  throw new Error('recusado')
}

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

describe('troca de áudio', () => {
  it('move só o cabo escolhido', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('radio', { name: /^Chamadas: .*Realtek/ }))

    await waitFor(() => expect(isPlugged(/^Chamadas: .*Realtek/)).toBe(true))
    expect(isPlugged(/^Chamadas: .*Steam/)).toBe(false)
    expect(isPlugged(/^Som: .*EDIFIER/)).toBe(true)
  })

  it('mantém o cabo no lugar até o sistema confirmar', async () => {
    const user = await renderWith({ switchDefault: () => new Promise(() => {}) })
    await user.click(screen.getByRole('radio', { name: /^Som: .*Realtek/ }))

    expect(isPlugged(/^Som: .*EDIFIER/)).toBe(true)
    expect(isPlugged(/^Som: .*Realtek/)).toBe(false)
  })

  it('mostra a falha e não move o cabo', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const user = await renderWith({ switchDefault: fail })
    await user.click(screen.getByRole('radio', { name: /^Som: .*Realtek/ }))

    expect((await screen.findByRole('alert')).textContent).toContain('não confirmou a troca')
    expect(isPlugged(/^Som: .*EDIFIER/)).toBe(true)
  })

  it('separa microfones de saídas', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('radio', { name: 'Microfone' }))

    expect(isPlugged(/^Gravação: .*fifine/)).toBe(true)
    expect(screen.queryByRole('radio', { name: /Realtek/ })).toBeNull()
  })
})

describe('aparelhos', () => {
  it('desconecta e atualiza o estado', async () => {
    const user = await renderWith()
    await user.click(screen.getByRole('button', { name: 'Desconectar EDIFIER W800BT' }))

    expect(await screen.findByRole('button', { name: 'Conectar EDIFIER W800BT' })).toBeTruthy()
  })

  it('avisa quando a bateria é antiga', async () => {
    await renderWith()
    expect(screen.getByText('Última bateria conhecida: 100%')).toBeTruthy()
    expect(screen.getByText('Bateria em 60%')).toBeTruthy()
  })

  it('recolhe o que só conecta sozinho e não oferece conexão', async () => {
    await renderWith()
    expect(screen.getByText('Outros pareados (2)').closest('details')?.open).toBe(false)
    expect(screen.queryByRole('button', { name: /G3PRO/, hidden: true })).toBeNull()
  })

  it('explica a falha ao conectar', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const user = await renderWith({ setConnected: fail })
    await user.click(screen.getByRole('button', { name: 'Conectar JBL Flip 4' }))

    expect((await screen.findByRole('alert')).textContent).toContain('não respondeu')
  })
})

describe('leitura', () => {
  it('recusa dados fora do contrato e se recupera ao tentar de novo', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const demo = createDemoBridge(0)
    const readPanel = vi.fn(demo.readPanel).mockResolvedValueOnce({ audio: 'x' })
    const user = await renderWith({ readPanel })

    await user.click(await screen.findByRole('button', { name: 'Ler de novo' }))
    expect(await screen.findByRole('radio', { name: /^Som: .*EDIFIER/ })).toBeTruthy()
  })

  it('orienta quando não há dispositivos', async () => {
    await renderWith({ readPanel: async () => ({ audio: [], wireless: [], preferences: DEFAULT_PREFERENCES }) })
    expect(screen.getByText(/Nenhum aparelho pareado/)).toBeTruthy()
    expect(screen.getByText(/Nenhum dispositivo ativo/)).toBeTruthy()
  })
})
