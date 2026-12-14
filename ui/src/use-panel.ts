import { QueryClient, useMutation, useQuery, useQueryClient, useSuspenseQuery } from '@tanstack/react-query'
import { createContext, use } from 'react'
import {
  failureReasonSchema,
  panelSchema,
  type AudioUsage,
  type Bridge,
  type Discovery,
  type PairingPrompt,
  type Panel,
  type Preferences,
} from './bridge'

const QUERY_KEYS = { panel: ['panel'], discovery: ['discovery'], prompt: ['prompt'] } as const
const PREFERENCES_SCOPE = { id: 'preferences' }
const NO_DISCOVERY: Discovery = { isSearching: false, devices: [] }

export const createQueryClient = (bridge: Bridge) => {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { networkMode: 'always' } } })
  queryClient.setQueryDefaults(QUERY_KEYS.panel, { networkMode: 'always' })
  bridge.subscribe({
    // A notification mid-save would bring the old preferences back on screen.
    changed: () => {
      if (queryClient.isMutating({ mutationKey: [PREFERENCES_SCOPE.id] }) > 0) return
      void queryClient.invalidateQueries({ queryKey: QUERY_KEYS.panel })
    },
    discovery: (discovery) => queryClient.setQueryData<Discovery>(QUERY_KEYS.discovery, discovery),
    pairingPrompt: (prompt) => queryClient.setQueryData<PairingPrompt>(QUERY_KEYS.prompt, prompt),
  })
  return queryClient
}

export const BridgeContext = createContext<Bridge | null>(null)

export const useBridge = () => {
  const bridge = use(BridgeContext)
  if (!bridge) throw new Error('BridgeContext is missing')
  return bridge
}

export const usePanel = () => {
  const bridge = useBridge()
  return useSuspenseQuery({
    queryKey: QUERY_KEYS.panel,
    queryFn: async () => panelSchema.parse(await bridge.readPanel()),
  }).data
}

// These two only receive notifications from the app; they are never fetched.
export const useDiscovery = () =>
  useQuery<Discovery>({
    queryKey: QUERY_KEYS.discovery, queryFn: () => NO_DISCOVERY, initialData: NO_DISCOVERY, enabled: false,
  }).data

export const usePairingPrompt = () =>
  useQuery<PairingPrompt>({ queryKey: QUERY_KEYS.prompt, queryFn: () => null, initialData: null, enabled: false }).data

export const failureReason = (error: Error) => failureReasonSchema.safeParse(error.message).data ?? null

const useChange = <Variables,>(name: string, change: (bridge: Bridge, variables: Variables) => Promise<void>) => {
  const bridge = useBridge()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (variables: Variables) => change(bridge, variables),
    onError: (error) => console.error(name, error),
    onSettled: () => queryClient.invalidateQueries({ queryKey: QUERY_KEYS.panel }),
  })
}

export const useSwitchDefault = () =>
  useChange('switchDefault', (bridge, change: { deviceId: string; usage: AudioUsage }) =>
    bridge.switchDefault(change.deviceId, change.usage))

export const useSetConnected = () =>
  useChange('setConnected', (bridge, change: { deviceId: string; isConnected: boolean }) =>
    bridge.setConnected(change.deviceId, change.isConnected))

export const useUnpair = () => useChange('unpair', (bridge, deviceId: string) => bridge.unpair(deviceId))

export const useReconnect = () => useChange('reconnect', (bridge, deviceId: string) => bridge.reconnect(deviceId))

export const useRenameDevice = () =>
  useChange('renameDevice', (bridge, change: { deviceId: string; name: string | null }) =>
    bridge.renameDevice(change.deviceId, change.name))

export const useSetSwitchOnConnect = () =>
  useChange('setSwitchOnConnect', (bridge, change: { deviceId: string; isOn: boolean }) =>
    bridge.setSwitchOnConnect(change.deviceId, change.isOn))

export const useSetAudioHidden = () =>
  useChange('setAudioHidden', (bridge, change: { deviceId: string; isHidden: boolean }) =>
    bridge.setAudioHidden(change.deviceId, change.isHidden))

export const useInstallUpdate = () => useChange('installUpdate', (bridge, _: void) => bridge.installUpdate())

export const useSetDiscovery = () =>
  useChange('setDiscovery', (bridge, isSearching: boolean) => bridge.setDiscovery(isSearching))

const useClosePrompt = () => {
  const queryClient = useQueryClient()
  return () => queryClient.setQueryData<PairingPrompt>(QUERY_KEYS.prompt, null)
}

export const usePair = () => {
  const closePrompt = useClosePrompt()
  return useChange('pair', (bridge, deviceId: string) => bridge.pair(deviceId).finally(closePrompt))
}

export const usePairingAnswer = () => {
  const closePrompt = useClosePrompt()
  return useChange('answerPairing', (bridge, isAccepted: boolean) =>
    bridge.answerPairing(isAccepted).finally(closePrompt))
}

export const useSavePreferences = () => {
  const bridge = useBridge()
  const queryClient = useQueryClient()
  const mutationKey = [PREFERENCES_SCOPE.id]

  return useMutation({
    mutationKey,
    // One at a time and in order: dragging a slider produces many saves in a row.
    scope: PREFERENCES_SCOPE,
    mutationFn: (preferences: Preferences) => bridge.savePreferences(preferences),
    onMutate: (preferences) => {
      void queryClient.cancelQueries({ queryKey: QUERY_KEYS.panel })
      queryClient.setQueryData<Panel>(QUERY_KEYS.panel, (panel) => panel && { ...panel, preferences })
    },
    onError: (error) => console.error('savePreferences', error),
    onSettled: () => {
      const isLast = queryClient.isMutating({ mutationKey }) === 1
      return isLast ? queryClient.invalidateQueries({ queryKey: QUERY_KEYS.panel }) : undefined
    },
  })
}
