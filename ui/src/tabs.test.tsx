import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { App } from './app'
import { DEFAULT_PREFERENCES, type Bridge, type BridgeEvents, type Preferences } from './bridge'
import { createDemoBridge } from './demo-bridge'
import { contrast, readable } from './theme'
import { createQueryClient } from './use-panel'

const openTab = async (name: string, overrides: Partial<Bridge> = {}) => {
  let events: BridgeEvents | undefined
  const demo = createDemoBridge(0)
  const bridge: Bridge = {
    ...demo,
    subscribe: (listener) => {
      events = listener
      demo.subscribe(listener)
    },
    ...overrides,
  }
  const { container } = render(<App bridge={bridge} queryClient={createQueryClient(bridge)} />)
  const user = userEvent.setup()
  await user.click(await screen.findByRole('tab', { name }))
  return { user, container, events: () => events }
}

const fail = (reason: string) => async () => {
  throw new Error(reason)
}

beforeEach(() => void vi.spyOn(console, 'error').mockImplementation(() => {}))
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

describe('personalizar', () => {
  it('aplica e salva o modo claro na hora', async () => {
    const savePreferences = vi.fn(async (_preferences: Preferences) => {})
    const { user, container } = await openTab('Personalizar', { savePreferences })
    await user.click(screen.getByRole('radio', { name: 'Claro' }))

    expect(savePreferences).toHaveBeenCalledWith({ ...DEFAULT_PREFERENCES, theme: 'light' })
    expect(container.querySelector('style')?.textContent).toContain('color-scheme: ')
  })

  it('troca a cor principal sem mexer na das chamadas', async () => {
    const { user, container } = await openTab('Personalizar')
    await user.click(screen.getByRole('radio', { name: 'Cor principal: Violeta' }))

    await waitFor(() => expect(container.querySelector('style')?.textContent).toContain('--outline: light-dark(#a98bff, #a98bff)'))
    expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Cor das chamadas: Terracota' }).checked).toBe(true)
  })

  it('muda as ondas da logo junto com a cor principal', async () => {
    const { user, container } = await openTab('Personalizar')
    const wave = () => /--logo-wave: ([^;]+)/.exec(container.querySelector('style')?.textContent ?? '')?.[1]
    expect(wave()).toBe('light-dark(#4f7fb8, #8fc1d9)')
    await user.click(screen.getByRole('radio', { name: 'Cor principal: Violeta' }))
    await waitFor(() => expect(wave()).toContain('#a98bff)'))
  })

  it('só salva código de cor completo', async () => {
    const savePreferences = vi.fn(async (_preferences: Preferences) => {})
    const { user } = await openTab('Personalizar', { savePreferences })
    const field = screen.getByRole('textbox', { name: 'Cor principal: código da cor' })
    await user.clear(field)
    await user.type(field, '#12ab')
    expect(savePreferences).not.toHaveBeenCalled()
    expect(screen.getByText(/Use o formato/)).toBeTruthy()

    await user.type(field, 'EF')
    expect(savePreferences).toHaveBeenCalledExactlyOnceWith({ ...DEFAULT_PREFERENCES, accentColor: '#12abef' })
  })

  it('termina no último valor ao arrastar um controle', async () => {
    const saved: number[] = []
    await openTab('Personalizar', { savePreferences: async ({ cornerRadius }) => void saved.push(cornerRadius) })
    const slider = screen.getByRole('slider', { name: /Arredondamento/ })
    for (const value of [20, 15, 8]) fireEvent.change(slider, { target: { value } })
    await waitFor(() => expect(saved).toEqual([20, 15, 8]))
  })

  it('avisa e desfaz quando não consegue salvar', async () => {
    const { user } = await openTab('Personalizar', { savePreferences: fail('unexpected') })
    await user.click(screen.getByRole('radio', { name: 'Claro' }))

    expect((await screen.findByRole('alert')).textContent).toContain('não foram salvas')
    await waitFor(() => expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Escuro' }).checked).toBe(true))
  })

  it('restaura a aparência sem mexer em iniciar com o Windows', async () => {
    const { user } = await openTab('Personalizar')
    await user.click(screen.getByRole('switch', { name: 'Iniciar com o Windows' }))
    await user.click(screen.getByRole('radio', { name: 'Claro' }))
    await user.click(screen.getByRole('button', { name: 'Restaurar aparência padrão' }))

    await waitFor(() => expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Escuro' }).checked).toBe(true))
    expect(screen.getByRole<HTMLInputElement>('switch', { name: 'Iniciar com o Windows' }).checked).toBe(true)
  })

  it.each(['#ffffff', '#000000', '#ff7a1a', '#ffc233', '#0000ff'])('mantém texto legível com %s', (color) => {
    expect(contrast(readable(color, 'dark'), '#1c314e')).toBeGreaterThanOrEqual(4.5)
    expect(contrast(readable(color, 'light'), '#ebe3d2')).toBeGreaterThanOrEqual(4.5)
  })
})

describe('remover aparelho', () => {
  it('não remove nada no primeiro clique', async () => {
    const unpair = vi.fn(async () => {})
    const { user } = await openTab('Bluetooth', { unpair })
    await user.click(screen.getByRole('button', { name: 'Remover JBL Flip 4' }))
    expect(unpair).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'Manter' }))
    expect(unpair).not.toHaveBeenCalled()
    expect(screen.getByRole('button', { name: 'Remover JBL Flip 4' })).toBeTruthy()
  })

  it('remove só o escolhido depois de confirmar', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Remover JBL Flip 4' }))
    await user.click(screen.getByRole('button', { name: 'Remover JBL Flip 4 de vez' }))

    await waitFor(() => expect(screen.queryByText('JBL Flip 4')).toBeNull())
    expect(screen.getByText('EDIFIER W800BT')).toBeTruthy()
  })

  it('mostra a última conexão só de quem está desconectado', async () => {
    await openTab('Bluetooth')
    expect(screen.getByText('Última conexão: 16/09/2026 às', { exact: false })).toBeTruthy()
    expect(screen.getByText('Conectado agora')).toBeTruthy()
    expect(screen.queryByText('Sem registro de conexão')).toBeNull()
  })

  it('alerta que o aparelho está em uso', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Remover EDIFIER W800BT' }))
    expect(screen.getByText(/está em uso agora/)).toBeTruthy()
  })

  it('mantém na lista e avisa quando a remoção não é confirmada', async () => {
    const { user } = await openTab('Bluetooth', { unpair: fail('notConfirmed') })
    await user.click(screen.getByRole('button', { name: 'Remover JBL Flip 4' }))
    await user.click(screen.getByRole('button', { name: 'Remover JBL Flip 4 de vez' }))
    expect((await screen.findByRole('alert')).textContent).toContain('não confirmou a remoção')
    expect(screen.getByText('JBL Flip 4')).toBeTruthy()
  })
})

describe('conectar aparelho novo', () => {
  it('procura, lista e pareia', async () => {
    const { user } = await openTab('Bluetooth')
    await user.click(screen.getByRole('button', { name: 'Procurar aparelhos' }))
    await user.click(await screen.findByRole('button', { name: 'Parear Teclado K380' }))

    expect((await screen.findByRole('status')).textContent).toContain('pareado')
    expect(await screen.findByRole('button', { name: 'Remover Teclado K380' })).toBeTruthy()
  })

  it.each([['É igual', true], ['É diferente', false]] as const)('responde ao código: %s', async (button, expected) => {
    const answerPairing = vi.fn(async (_isAccepted: boolean) => {})
    const { user, events } = await openTab('Bluetooth', { answerPairing })
    events()?.pairingPrompt({ deviceName: 'Fone', pin: '012345', needsAnswer: true })

    expect(await screen.findByText('012345')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: button }))
    expect(answerPairing).toHaveBeenCalledWith(expected)
    await waitFor(() => expect(screen.queryByText('012345')).toBeNull())
  })

  it.each([
    ['refused', /recusado/],
    ['unreachable', /não respondeu/],
    ['notSupported', /Configurações do Windows/],
    ['qualquer', /falhou/],
  ])('explica a falha %s', async (reason, text) => {
    const { user } = await openTab('Bluetooth', { pair: fail(reason) })
    await user.click(screen.getByRole('button', { name: 'Procurar aparelhos' }))
    await user.click(await screen.findByRole('button', { name: /^Parear/ }))
    expect((await screen.findByRole('alert')).textContent).toMatch(text)
  })
})

describe('bateria', () => {
  it.each([[19, 'low'], [20, 'medium'], [49, 'medium'], [50, 'good'], [0, 'low'], [100, 'good']])(
    'em %i%% fica %s', async (batteryPercent, level) => {
      const readPanel = async () => ({
        audio: [],
        wireless: [{ id: 'x', name: 'X', kind: 'mouse', isConnected: true, canToggle: false, batteryPercent, lastConnected: null }],
        preferences: DEFAULT_PREFERENCES,
      })
      const { container } = await openTab('Início', { readPanel })
      expect(container.querySelector('.battery-icon')?.getAttribute('data-level')).toBe(level)
    })
})
