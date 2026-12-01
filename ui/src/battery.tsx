const GOOD_BATTERY_PERCENT = 50
const BODY_WIDTH = 18

const levelOf = (percent: number, lowPercent: number) => {
  if (percent < lowPercent) return 'low'
  return percent < Math.max(GOOD_BATTERY_PERCENT, lowPercent) ? 'medium' : 'good'
}

/** Same ranges as ThemeColors.ForBattery, which draws the battery on the taskbar. */
export const Battery = ({ percent, lowPercent }: { percent: number; lowPercent: number }) => (
  <svg className="battery-icon" data-level={levelOf(percent, lowPercent)} viewBox="0 0 26 12" aria-hidden="true">
    <rect className="battery-body" x="0.75" y="0.75" width="21.5" height="10.5" rx="3" />
    <rect x="23.5" y="4" width="2" height="4" rx="0.8" />
    <rect x="2.5" y="2.5" width={Math.max(1, (BODY_WIDTH * percent) / 100)} height="7" rx="1.2" />
  </svg>
)
