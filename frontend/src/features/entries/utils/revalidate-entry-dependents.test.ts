import { describe, expect, it, vi } from "vitest";

vi.mock("next/cache", () => ({ revalidateTag: vi.fn() }));

import { revalidateTag } from "next/cache";
import { revalidateEntryDependents } from "./revalidate-entry-dependents";

describe("revalidateEntryDependents", () => {
  it("invalidates every cached view derived from entries", () => {
    revalidateEntryDependents();
    const tags = vi.mocked(revalidateTag).mock.calls.map(([tag]) => tag);
    expect(tags.sort()).toEqual(["accounts", "budget-summary", "cashflow", "entries", "reports"]);
  });
});
