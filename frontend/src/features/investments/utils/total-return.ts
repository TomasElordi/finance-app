import { InvestmentSnapshot } from "../types/investment";

// Same as the "Rendimiento total" card: price gain + realized gains - fees + income. The extra
// fields may be missing in data cached before they existed, hence the fallbacks. Snapshots
// from when the fees were part of the cost have feesUsd 0: their cost already includes them.
export function snapshotTotalReturn(
  s: Pick<InvestmentSnapshot, "valueUsd" | "costUsd"> & Partial<Pick<InvestmentSnapshot, "realizedGainUsd" | "feesUsd" | "incomeUsd">>,
) {
  return s.valueUsd - s.costUsd + (s.realizedGainUsd ?? 0) - (s.feesUsd ?? 0) + (s.incomeUsd ?? 0);
}
