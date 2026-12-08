// How the budget page groups the month: by rubro (the default) or by account.
// It lives in the URL: ?vista=cuenta.
export type BudgetView = "rubro" | "cuenta";

// Anything else falls back to the rubro view.
export function parseBudgetView(vista: string | undefined): BudgetView {
  return vista === "cuenta" ? "cuenta" : "rubro";
}

export function budgetHref(year: number, month: number, view: BudgetView): string {
  const params = new URLSearchParams({ year: String(year), month: String(month) });
  if (view === "cuenta") params.set("vista", "cuenta");
  return `?${params.toString()}`;
}
