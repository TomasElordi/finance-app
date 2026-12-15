import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import {
  InvestmentGroupInput,
  InvestmentHoldingInput,
  InvestmentPricesInput,
  IncomeInput,
  TradeInput,
} from "../types/investment";
import {
  addIncomeAction,
  addTradeAction,
  deleteGroupAction,
  deleteHoldingAction,
  deleteIncomeAction,
  deleteTradeAction,
  fetchIolQuotesAction,
  getActivityAction,
  saveGroupAction,
  saveHoldingAction,
  rebaseToMepAction,
  setBrokerPpcAction,
  setHoldingArchivedAction,
  simulateContributionAction,
  updatePortfolioAction,
  updatePricesAction,
} from "./investment-actions";

const fetchMock = vi.mocked(serverFetch);
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const ok = (data: unknown = {}) => ({ success: true, message: "", data });

const group = { name: "Cedears", color: "blue" } as unknown as InvestmentGroupInput;
const holding = { ticker: "AAPL" } as unknown as InvestmentHoldingInput;
const prices = { prices: [] } as unknown as InvestmentPricesInput;
const brokerPpc = { items: [{ holdingId: ID, averageCostUsd: 10.51, quantity: 145 }] };
const trade = { quantity: 1, priceUsd: 10 } as unknown as TradeInput;
const income = { amountUsd: 5 } as unknown as IncomeInput;

function bodyOf(call = 0) {
  const body = fetchMock.mock.calls[call][1]?.body;
  return body === undefined ? undefined : JSON.parse(body as string);
}

describe("mutations sent through send()", () => {
  it.each([
    ["updatePortfolioAction", () => updatePortfolioAction({ targetAmountUsd: 1000, usdRate: 1200 }), "/investments/portfolio", "PUT", { targetAmountUsd: 1000, usdRate: 1200 }],
    ["updatePricesAction", () => updatePricesAction(prices), "/investments/prices", "PUT", prices],
    ["saveGroupAction (create)", () => saveGroupAction(group), "/investments/groups", "POST", group],
    ["saveGroupAction (update)", () => saveGroupAction(group, ID), `/investments/groups/${ID}`, "PUT", group],
    ["deleteGroupAction", () => deleteGroupAction(ID), `/investments/groups/${ID}`, "DELETE", undefined],
    ["saveHoldingAction (create)", () => saveHoldingAction(holding), "/investments/holdings", "POST", holding],
    ["saveHoldingAction (update)", () => saveHoldingAction(holding, ID), `/investments/holdings/${ID}`, "PUT", holding],
    ["deleteHoldingAction", () => deleteHoldingAction(ID), `/investments/holdings/${ID}`, "DELETE", undefined],
    ["setBrokerPpcAction", () => setBrokerPpcAction(brokerPpc), "/investments/broker-ppc", "PUT", brokerPpc],
    ["rebaseToMepAction", () => rebaseToMepAction(), "/investments/rebase-mep", "POST", undefined],
    ["setHoldingArchivedAction (archive)", () => setHoldingArchivedAction(ID, true), `/investments/holdings/${ID}/archive`, "POST", undefined],
    ["setHoldingArchivedAction (unarchive)", () => setHoldingArchivedAction(ID, false), `/investments/holdings/${ID}/unarchive`, "POST", undefined],
    ["addTradeAction", () => addTradeAction(ID, trade), "/investments/trades", "POST", { ...trade, holdingId: ID }],
    ["deleteTradeAction", () => deleteTradeAction(ID), `/investments/trades/${ID}`, "DELETE", undefined],
    ["addIncomeAction", () => addIncomeAction(income), "/investments/incomes", "POST", income],
    ["deleteIncomeAction", () => deleteIncomeAction(ID), `/investments/incomes/${ID}`, "DELETE", undefined],
  ] as const)("%s calls %s with %s", async (_name, run, path, method, body) => {
    fetchMock.mockResolvedValue(ok());

    expect(await run()).toEqual({ status: "success" });

    const [calledPath, init] = fetchMock.mock.calls[0];
    expect(calledPath).toBe(path);
    expect(init).toMatchObject({ method, auth: true });
    expect(bodyOf()).toEqual(body);
    expect(revalidateTag).toHaveBeenCalledWith("investments", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("treats 204 (null) as success", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await deleteHoldingAction(ID)).toEqual({ status: "success" });
  });

  it("returns the API message on failure without refreshing", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Grupo con inversiones", data: null });
    expect(await deleteGroupAction(ID)).toEqual({ status: "error", message: "Grupo con inversiones", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
    expect(refresh).not.toHaveBeenCalled();
  });

  it("falls back to a default message when the API sends none", async () => {
    fetchMock.mockResolvedValue({ success: false });
    expect(await updatePricesAction(prices)).toEqual({ status: "error", message: "Error al guardar", errors: {} });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await saveHoldingAction(holding)).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });

  it.each([
    ["saveGroupAction", () => saveGroupAction(group, "../portfolio")],
    ["deleteGroupAction", () => deleteGroupAction("../portfolio")],
    ["saveHoldingAction", () => saveHoldingAction(holding, "x?y")],
    ["deleteHoldingAction", () => deleteHoldingAction("/")],
    ["setHoldingArchivedAction", () => setHoldingArchivedAction("../portfolio", true)],
    ["deleteTradeAction", () => deleteTradeAction("..")],
    ["deleteIncomeAction", () => deleteIncomeAction("%2e%2e")],
  ])("%s never calls the API with an unsafe id", async (_name, run) => {
    await run().catch(() => undefined);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  // apiPath runs before send() (outside its try/catch), so a bad id makes the server
  // action throw instead of returning { status: "error" } like every other failure.
  it("returns { status: 'error' } instead of throwing for an unsafe id", async () => {
    await expect(deleteGroupAction("../portfolio")).resolves.toMatchObject({ status: "error" });
    await expect(saveHoldingAction(holding, "x?y")).resolves.toMatchObject({ status: "error" });
  });
});

describe("simulateContributionAction", () => {
  it("posts amount and currency and returns the plan without refreshing anything", async () => {
    const plan = { items: [] };
    fetchMock.mockResolvedValue(ok(plan));

    expect(await simulateContributionAction(500, "USD")).toEqual({ status: "success", plan });
    expect(fetchMock).toHaveBeenCalledWith("/investments/simulate", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ amount: 500, currency: "USD" }),
    });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns the API message, or a default one, on failure", async () => {
    fetchMock.mockResolvedValueOnce({ success: false, message: "Monto inválido", data: null });
    expect(await simulateContributionAction(-1, "ARS")).toEqual({ status: "error", message: "Monto inválido" });

    fetchMock.mockResolvedValueOnce(null);
    expect(await simulateContributionAction(1, "ARS")).toEqual({ status: "error", message: "No se pudo simular" });

    fetchMock.mockResolvedValueOnce(ok(null));
    expect(await simulateContributionAction(1, "ARS")).toMatchObject({ status: "error" });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await simulateContributionAction(1, "USD")).toEqual({ status: "error", message: "Error de conexión" });
  });
});

describe("getActivityAction", () => {
  it("reads a holding's activity with a GET", async () => {
    const activity = { trades: [], incomes: [] };
    fetchMock.mockResolvedValue(ok(activity));

    expect(await getActivityAction(ID)).toEqual(activity);
    expect(fetchMock).toHaveBeenCalledWith(`/investments/activity?holdingId=${ID}`, { auth: true });
  });

  it("returns null on failure, on errors and for unsafe ids", async () => {
    fetchMock.mockResolvedValueOnce({ success: false, message: "x", data: null });
    expect(await getActivityAction(ID)).toBeNull();

    fetchMock.mockRejectedValueOnce(new Error("down"));
    expect(await getActivityAction(ID)).toBeNull();

    fetchMock.mockClear();
    expect(await getActivityAction(`${ID}&holdingId=other`)).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("fetchIolQuotesAction", () => {
  const USER = "iol-user";
  const PASSWORD = "Pa$$w0rd-IOL-123";
  const result = { updated: [], notFound: [], usdRate: 1200, portfolio: {} };
  const consoleMethods = ["log", "info", "warn", "error", "debug", "trace"] as const;
  let spies: ReturnType<typeof vi.spyOn>[];

  beforeEach(() => {
    spies = consoleMethods.map((m) => vi.spyOn(console, m).mockImplementation(() => {}));
  });

  function expectPasswordNeverLogged() {
    for (const spy of spies) {
      const printed = spy.mock.calls.flat().map((arg) => (arg instanceof Error ? `${arg.message} ${arg.stack}` : JSON.stringify(arg) ?? String(arg)));
      expect(printed.join("\n")).not.toContain(PASSWORD);
    }
  }

  it("posts the credentials to our API and returns the quotes", async () => {
    fetchMock.mockResolvedValue(ok(result));

    expect(await fetchIolQuotesAction(USER, PASSWORD)).toEqual({ status: "success", result });
    expect(fetchMock).toHaveBeenCalledWith("/investments/quotes/iol", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ username: USER, password: PASSWORD }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("investments", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("sends the password only in the request body, never in the URL or headers", async () => {
    fetchMock.mockResolvedValue(ok(result));
    await fetchIolQuotesAction(USER, PASSWORD);

    const [path, init] = fetchMock.mock.calls[0];
    expect(path).not.toContain(PASSWORD);
    expect(path).not.toContain(encodeURIComponent(PASSWORD));
    expect(init?.method).toBe("POST");
    expect(JSON.stringify(init?.headers ?? {})).not.toContain(PASSWORD);
    const { body, ...rest } = init!;
    expect(JSON.stringify(rest)).not.toContain(PASSWORD);
    expect(JSON.parse(body as string)).toEqual({ username: USER, password: PASSWORD });
  });

  it("does not echo the password back in the result", async () => {
    fetchMock.mockResolvedValue(ok(result));
    expect(JSON.stringify(await fetchIolQuotesAction(USER, PASSWORD))).not.toContain(PASSWORD);
  });

  it("never logs the password, on success or on any failure", async () => {
    fetchMock.mockResolvedValueOnce(ok(result));
    await fetchIolQuotesAction(USER, PASSWORD);

    fetchMock.mockResolvedValueOnce({ success: false, message: "Usuario o contraseña incorrectos", data: null });
    await fetchIolQuotesAction(USER, PASSWORD);

    fetchMock.mockRejectedValueOnce(new Error(`request failed with body {"password":"${PASSWORD}"}`));
    const thrown = await fetchIolQuotesAction(USER, PASSWORD);

    expectPasswordNeverLogged();
    expect(JSON.stringify(thrown)).not.toContain(PASSWORD);
  });

  it("returns the API message (e.g. wrong IOL credentials) without refreshing", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Usuario o contraseña incorrectos", data: null });
    expect(await fetchIolQuotesAction(USER, PASSWORD)).toEqual({
      status: "error",
      message: "Usuario o contraseña incorrectos",
    });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a default message for an empty response", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await fetchIolQuotesAction(USER, PASSWORD)).toEqual({
      status: "error",
      message: "No se pudieron traer las cotizaciones",
    });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await fetchIolQuotesAction(USER, PASSWORD)).toEqual({ status: "error", message: "Error de conexión" });
  });
});
