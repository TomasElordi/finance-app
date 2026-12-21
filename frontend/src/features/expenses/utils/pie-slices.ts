export interface PieItem {
  id: string;
  name: string;
  amount: number;
}

export interface PieSlice {
  // Missing in "Otros", which groups several items and can't be selected
  id?: string;
  name: string;
  amount: number;
  color: string;
}

export interface ExpensePie {
  slices: PieSlice[];
  // The color of each item's slice, for the list that works as the legend
  colors: Record<string, string>;
  // A negative amount (a refund) has no slice, so the slices add up to more than the total
  hasNegatives: boolean;
}

const COLORS = ["var(--pie-1)", "var(--pie-2)", "var(--pie-3)", "var(--pie-4)", "var(--pie-5)"];
const OTHER_COLOR = "var(--pie-other)";

// The month's largest expenses, one slice each, and the rest together in "Otros".
export function expensePie(items: PieItem[]): ExpensePie {
  const positive = items.filter((item) => item.amount > 0).sort((a, b) => b.amount - a.amount);
  const top = positive.slice(0, COLORS.length);
  const rest = positive.slice(COLORS.length);

  const slices: PieSlice[] = top.map(({ id, name, amount }, i) => ({
    id,
    name,
    amount,
    color: COLORS[i],
  }));
  if (rest.length > 0) {
    slices.push({
      name: "Otros",
      amount: rest.reduce((sum, item) => sum + item.amount, 0),
      color: OTHER_COLOR,
    });
  }

  return {
    slices,
    colors: Object.fromEntries(
      positive.map((item, i) => [item.id, COLORS[i] ?? OTHER_COLOR]),
    ),
    hasNegatives: items.some((item) => item.amount < 0),
  };
}

// Share of the month's total, as a whole percentage.
export function formatShare(amount: number, total: number): string {
  return `${(total > 0 ? (amount / total) * 100 : 0).toFixed(0)}%`;
}
