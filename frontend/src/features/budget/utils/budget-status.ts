// Progress colors: green below 80%, yellow from 80%, red from 100%.
export function statusBarColor(percentage: number): string {
  if (percentage >= 100) return "bg-red-500";
  if (percentage >= 80) return "bg-yellow-500";
  return "bg-green-500";
}

export function statusTextColor(percentage: number): string {
  if (percentage >= 100) return "text-red-600";
  if (percentage >= 80) return "text-yellow-600";
  return "text-green-600";
}
