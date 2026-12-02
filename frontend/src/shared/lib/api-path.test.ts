import { describe, expect, it } from "vitest";
import { apiPath } from "./api-path";

const UUID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

describe("apiPath", () => {
  describe("accepted values", () => {
    it("returns templates without interpolations unchanged", () => {
      expect(apiPath`/account`).toBe("/account");
    });

    it("interpolates UUIDs (any case)", () => {
      expect(apiPath`/entry/${UUID}`).toBe(`/entry/${UUID}`);
      expect(apiPath`/entry/${UUID.toUpperCase()}`).toBe(`/entry/${UUID.toUpperCase()}`);
    });

    it("interpolates safe integers given as numbers", () => {
      expect(apiPath`/budget/x?year=${2026}&month=${11}`).toBe("/budget/x?year=2026&month=11");
      expect(apiPath`/n/${0}`).toBe("/n/0");
      expect(apiPath`/n/${-5}`).toBe("/n/-5");
    });

    it("interpolates integer strings of up to 9 digits", () => {
      expect(apiPath`/n/${"2026"}`).toBe("/n/2026");
      expect(apiPath`/n/${"-12"}`).toBe("/n/-12");
      expect(apiPath`/n/${"123456789"}`).toBe("/n/123456789");
    });

    it("interpolates several values in order", () => {
      expect(apiPath`/${UUID}/expenses/${UUID}`).toBe(`/${UUID}/expenses/${UUID}`);
    });
  });

  describe("rejected values", () => {
    it.each([
      ["parent directory", ".."],
      ["parent traversal", "../../oauth/x"],
      ["current directory", "."],
      ["slash", "/"],
      ["nested path", "a/b"],
      ["UUID followed by a path", `${UUID}/members`],
      ["query string", "?x=y"],
      ["integer with a query", "1?x=y"],
      ["fragment", "#top"],
      ["UUID with a fragment", `${UUID}#x`],
      ["empty string", ""],
      ["whitespace", " "],
      ["integer with surrounding spaces", " 1 "],
      ["trailing newline", "1\n"],
      ["encoded dots", "%2e%2e"],
      ["encoded slash", "%2F"],
      ["encoded UUID-like traversal", `${UUID}%2F..`],
      ["backslash", "..\\x"],
      ["arbitrary text", "abc"],
      ["UUID without dashes", UUID.replaceAll("-", "")],
      ["UUID with a non-hex char", UUID.replace("3", "g")],
      ["10-digit integer", "1234567890"],
      ["decimal string", "1.5"],
      ["unicode digits", "１"],
    ])("rejects a %s", (_label, value) => {
      expect(() => apiPath`/entry/${value}`).toThrow("Invalid API path parameter");
    });

    it.each([
      ["a non-integer number", 1.5],
      ["NaN", NaN],
      ["Infinity", Infinity],
      ["an unsafe integer", 2 ** 53],
      ["null", null],
      ["undefined", undefined],
      ["a boolean", true],
      ["an object", { id: UUID }],
      ["an array", [UUID]],
      ["an object whose toString is a UUID", { toString: () => UUID }],
    ])("rejects %s", (_label, value) => {
      expect(() => apiPath`/entry/${value}`).toThrow("Invalid API path parameter");
    });

    it("rejects as soon as any one of several values is unsafe", () => {
      expect(() => apiPath`/${UUID}/expenses/${"../x"}`).toThrow();
      expect(() => apiPath`/x?year=${2026}&month=${"1&admin=1"}`).toThrow();
    });
  });
});
