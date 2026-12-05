// How the expenses page groups the month's expenses, and which rubro or account is selected.
// It lives in the URL: ?rubro=<id> (the default view) or ?vista=cuenta&cuenta=<id>.
export type ExpensesView = "rubro" | "cuenta";

export interface ExpensesFilter {
  view: ExpensesView;
  id?: string;
}

const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function validId(value: string | undefined): string | undefined {
  return value && UUID_PATTERN.test(value) ? value : undefined;
}

// An edited URL falls back to the plain rubro view: anything that isn't a UUID is dropped
// before it reaches the API.
export function parseExpensesFilter(params: {
  vista?: string;
  rubro?: string;
  cuenta?: string;
}): ExpensesFilter {
  if (params.vista === "cuenta" || params.cuenta !== undefined) {
    return { view: "cuenta", id: validId(params.cuenta) };
  }
  return { view: "rubro", id: validId(params.rubro) };
}

export function expensesHref(year: number, month: number, filter?: ExpensesFilter): string {
  const params = new URLSearchParams({ year: String(year), month: String(month) });
  if (filter?.view === "cuenta") {
    params.set("vista", "cuenta");
    if (filter.id) params.set("cuenta", filter.id);
  } else if (filter?.id) {
    params.set("rubro", filter.id);
  }
  return `?${params.toString()}`;
}
