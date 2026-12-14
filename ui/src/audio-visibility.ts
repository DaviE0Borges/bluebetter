import type { AudioDevice } from './bridge'

/**
 * Splits endpoints into the ones on screen and the ones the user hid. A default stays on screen even if hidden:
 * the cable must always reach a row, and the system may make any endpoint the default.
 */
export const splitByVisibility = (devices: AudioDevice[], hiddenIds: readonly string[]) => {
  const hidden = new Set(hiddenIds)
  const isHidden = (device: AudioDevice) => hidden.has(device.id) && device.defaultFor.length === 0
  return {
    shown: devices.filter((device) => !isHidden(device)),
    hidden: devices.filter(isHidden),
  }
}
