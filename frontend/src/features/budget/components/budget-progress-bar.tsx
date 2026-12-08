import { statusBarColor, statusTextColor } from "../utils/budget-status";

export default function BudgetProgressBar({ percentage }: { percentage: number }) {
  return (
    <div className="flex flex-col gap-1">
      <div className="h-2 w-full rounded-full bg-muted overflow-hidden">
        <div
          className={`h-full rounded-full transition-all ${statusBarColor(percentage)}`}
          style={{ width: `${Math.min(percentage, 100)}%` }}
        />
      </div>
      <span className={`text-xs font-semibold self-end ${statusTextColor(percentage)}`}>
        {percentage.toFixed(1)}%
      </span>
    </div>
  );
}
