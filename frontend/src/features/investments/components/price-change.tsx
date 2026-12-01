import { ArrowDown, ArrowUp } from "lucide-react";
import { formatChange, gainClass } from "../utils/format";

// A price move in percent, green with an up arrow or red with a down arrow.
export default function PriceChange({ percent, className = "" }: { percent: number; className?: string }) {
  const Icon = percent > 0.005 ? ArrowUp : percent < -0.005 ? ArrowDown : null;
  return (
    <span className={`inline-flex items-center gap-0.5 tabular-nums ${gainClass(percent)} ${className}`}>
      {Icon && <Icon className="size-3.5" />}
      {formatChange(percent)}
    </span>
  );
}
