import { describe, expect, it } from "vitest";
import { NEXT_PARAM, safeNextPath, withNext } from "./redirect";
import { PAGES } from "./pages";

describe("safeNextPath", () => {
  it.each([
    ["/budget", "/budget"],
    ["/shared-expenses?join=ABC123", "/shared-expenses?join=ABC123"],
    ["/reports#balance", "/reports#balance"],
    ["/entries?page=2#top", "/entries?page=2#top"],
  ])("keeps the same-site path %s", (value, expected) => {
    expect(safeNextPath(value)).toBe(expected);
  });

  it("returns the normalized path, not the raw value", () => {
    expect(safeNextPath("/a/../budget")).toBe("/budget");
    expect(safeNextPath("/budget?x=a b")).toBe("/budget?x=a%20b");
  });

  it.each([
    ["null", null],
    ["undefined", undefined],
    ["a number", 42],
    ["an array", ["/budget"]],
    ["an empty string", ""],
  ])("falls back to home for %s", (_label, value) => {
    expect(safeNextPath(value)).toBe(PAGES.HOME);
  });

  it.each([
    ["absolute URL", "https://evil.com"],
    ["relative path without slash", "budget"],
    ["protocol-relative URL", "//evil.com"],
    ["protocol-relative with path", "//evil.com/home"],
    ["backslash trick", "/\\evil.com"],
    ["double backslash", "\\\\evil.com"],
    ["tab inside //", "/\t/evil.com"],
    ["newline inside //", "/\n/evil.com"],
    ["carriage return inside //", "/\r/evil.com"],
    ["dot segment collapsing to //", "/.//evil.com"],
    ["javascript: URL", "javascript:alert(1)"],
    ["userinfo trick", "/@evil.com"],
  ])("never leaves the site (%s)", (_label, value) => {
    const result = safeNextPath(value);
    expect(result.startsWith("/")).toBe(true);
    expect(result.startsWith("//")).toBe(false);
    expect(new URL(result, "https://app.example").origin).toBe("https://app.example");
  });

  it("maps clearly external values to home", () => {
    expect(safeNextPath("//evil.com")).toBe(PAGES.HOME);
    expect(safeNextPath("/\\evil.com")).toBe(PAGES.HOME);
    expect(safeNextPath("/\t/evil.com")).toBe(PAGES.HOME);
    expect(safeNextPath("/.//evil.com")).toBe(PAGES.HOME);
  });

  it("does not send users back to an auth page (login loop)", () => {
    expect(safeNextPath(PAGES.LOGIN)).toBe(PAGES.HOME);
    expect(safeNextPath(PAGES.REGISTER)).toBe(PAGES.HOME);
    expect(safeNextPath("/login?next=/budget")).toBe(PAGES.HOME);
  });
});

describe("withNext", () => {
  it("adds an encoded next param", () => {
    expect(withNext(PAGES.LOGIN, "/shared-expenses?join=ABC")).toBe(
      `/login?${NEXT_PARAM}=${encodeURIComponent("/shared-expenses?join=ABC")}`,
    );
  });

  it("leaves the page alone when next would just be home", () => {
    expect(withNext(PAGES.LOGIN, null)).toBe("/login");
    expect(withNext(PAGES.LOGIN, undefined)).toBe("/login");
    expect(withNext(PAGES.LOGIN, "/home")).toBe("/login");
    expect(withNext(PAGES.REGISTER, "https://evil.com")).toBe("/register");
  });
});
