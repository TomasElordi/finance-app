import { describe, expect, it } from "vitest";
import { snapshotTotalReturn } from "./total-return";

describe("snapshotTotalReturn", () => {
  it("subtracts the fees from price gain, realized gains and income", () => {
    // 10 unrealized + 10 realized - 1.5 fees + 2 income
    expect(snapshotTotalReturn({ valueUsd: 60, costUsd: 50, realizedGainUsd: 10, feesUsd: 1.5, incomeUsd: 2 })).toBe(20.5);
  });

  it("treats missing fields as zero (snapshots cached before they existed)", () => {
    expect(snapshotTotalReturn({ valueUsd: 120, costUsd: 101 })).toBe(19);
  });
});
