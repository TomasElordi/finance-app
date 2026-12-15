// Turns the "Ajustar PPC al broker" form into the request: only the holdings with a PPC typed
// in go, each with the app's quantity (the form shows it so the user checks it against the
// broker's). Returns an error message when something typed isn't a valid PPC.
export function brokerPpcItems(
  holdings: { id: string; quantity: number }[],
  values: Record<string, string>,
): { items: { holdingId: string; averageCostUsd: number; quantity: number }[] } | { error: string } {
  const items = [];
  for (const h of holdings) {
    const raw = (values[h.id] ?? "").trim().replace(",", ".");
    if (raw === "") continue;
    const averageCostUsd = Number(raw);
    if (!Number.isFinite(averageCostUsd) || averageCostUsd <= 0) return { error: "Revisá los PPC: tienen que ser mayores a cero." };
    items.push({ holdingId: h.id, averageCostUsd, quantity: h.quantity });
  }
  if (items.length === 0) return { error: "Cargá el PPC de al menos una inversión." };
  return { items };
}
