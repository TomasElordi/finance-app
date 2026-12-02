import { describe, expect, it } from "vitest";
import { niceScale } from "./chart-scale";

describe("niceScale", () => {
  it("builds round ticks for a simple range", () => {
    expect(niceScale(0, 100)).toEqual({ domain: [0, 100], ticks: [0, 25, 50, 75, 100] });
  });

  it("widens the domain out to the nearest round steps", () => {
    expect(niceScale(3, 97)).toEqual({ domain: [0, 100], ticks: [0, 25, 50, 75, 100] });
  });

  it("uses steps of 1, 2, 2.5 or 5 times a power of ten", () => {
    expect(niceScale(0, 1000).ticks).toEqual([0, 250, 500, 750, 1000]);
    expect(niceScale(0, 40).ticks).toEqual([0, 10, 20, 30, 40]);
    expect(niceScale(0, 70).ticks).toEqual([0, 20, 40, 60, 80]);
    expect(niceScale(0, 180).ticks).toEqual([0, 50, 100, 150, 200]);
  });

  it("honours a custom tick count", () => {
    expect(niceScale(0, 100, 10).ticks).toEqual([0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100]);
  });

  it("handles negative ranges", () => {
    expect(niceScale(-100, -20)).toEqual({ domain: [-100, -20], ticks: [-100, -80, -60, -40, -20] });
  });

  it("handles ranges that cross zero", () => {
    const { domain, ticks } = niceScale(-30, 70);
    expect(domain).toEqual([-50, 75]);
    expect(ticks).toContain(0);
  });

  it("pads a flat series by 5% around the value", () => {
    expect(niceScale(50, 50)).toEqual({ domain: [46, 54], ticks: [46, 48, 50, 52, 54] });
  });

  it("pads a flat series at zero by one unit", () => {
    const { domain, ticks } = niceScale(0, 0);
    expect(domain).toEqual([-1, 1]);
    expect(ticks).toEqual([-1, -0.5, 0, 0.5, 1]);
  });

  it("falls back to [0, 1] for non-finite input", () => {
    const fallback = { domain: [0, 1], ticks: [0, 1] };
    expect(niceScale(NaN, 10)).toEqual(fallback);
    expect(niceScale(0, Infinity)).toEqual(fallback);
    expect(niceScale(-Infinity, 0)).toEqual(fallback);
  });

  it("works with small decimal ranges without drifting off the step", () => {
    const { domain, ticks } = niceScale(0.1, 0.3);
    expect(domain[0]).toBeCloseTo(0.1);
    expect(domain[1]).toBeCloseTo(0.3);
    expect(ticks).toHaveLength(5);
    ticks.forEach((t, i) => expect(t).toBeCloseTo(0.1 + i * 0.05, 10));
  });

  it.each([
    [1234.5, 98765.4],
    [0.0012, 0.0087],
    [-5, 5],
    [17, 18],
    [1e6, 3.3e6],
  ])("always covers the data with evenly spaced ticks (%s..%s)", (min, max) => {
    const { domain, ticks } = niceScale(min, max);
    expect(domain[0]).toBeLessThanOrEqual(min);
    expect(domain[1]).toBeGreaterThanOrEqual(max);
    expect(ticks[0]).toBeCloseTo(domain[0]);
    expect(ticks[ticks.length - 1]).toBeCloseTo(domain[1]);
    const step = ticks[1] - ticks[0];
    for (let i = 1; i < ticks.length; i++) {
      expect(ticks[i] - ticks[i - 1]).toBeCloseTo(step);
    }
    expect(ticks.length).toBeGreaterThanOrEqual(2);
    expect(ticks.length).toBeLessThanOrEqual(9);
  });
});
