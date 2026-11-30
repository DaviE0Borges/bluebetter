import { QueryClient, useMutation, useQueryClient, useSuspenseQuery } from '@tanstack/react-query'
import { createContext, use } from 'react'
import { panelSchema, type AudioUsage, type Bridge } from './bridge'

const QUERY_KEYS = { panel: ['panel'] } as const

export const createQueryClient = (bridge: Bridge) => {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { networkMode: 'always' } } })
  queryClient.setQueryDefaults(QUERY_KEYS.panel, { networkMode: 'always' })
  bridge.subscribe(() => void queryClient.invalidateQueries({ queryKey: QUERY_KEYS.panel }))
  return queryClient
}

export const BridgeContext = createContext<Bridge | null>(null)

export const useBridge = () => {
  const bridge = use(BridgeContext)
  if (!bridge) throw new Error('BridgeContext ausente')
  return bridge
}

export const usePanel = () => {
  const bridge = useBridge()
  return useSuspenseQuery({
    queryKey: QUERY_KEYS.panel,
    queryFn: async () => panelSchema.parse(await bridge.readPanel()),
  }).data
}

const useRefresh = () => {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: QUERY_KEYS.panel })
}

export const useSwitchDefault = () => {
  const bridge = useBridge()
  return useMutation({
    mutationFn: (change: { deviceId: string; usage: AudioUsage }) =>
      bridge.switchDefault(change.deviceId, change.usage),
    onError: (error) => console.error('switchDefault', error),
    onSettled: useRefresh(),
  })
}

export const useSetConnected = () => {
  const bridge = useBridge()
  return useMutation({
    mutationFn: (change: { deviceId: string; isConnected: boolean }) =>
      bridge.setConnected(change.deviceId, change.isConnected),
    onError: (error) => console.error('setConnected', error),
    onSettled: useRefresh(),
  })
}
