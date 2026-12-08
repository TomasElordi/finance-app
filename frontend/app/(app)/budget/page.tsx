import { Suspense } from "react";
import { parsePeriod } from "@/src/shared/lib/period";
import { parseBudgetView } from "@/src/features/budget/utils/budget-view";
import BudgetSection from "@/src/features/budget/components/budget-section";
import BudgetSkeleton from "@/src/features/budget/components/budget-skeleton";

interface BudgetPageProps {
  searchParams: Promise<{ year?: string; month?: string; vista?: string }>;
}

export default function BudgetPage({ searchParams }: BudgetPageProps) {
  return (
    <Suspense fallback={<BudgetSkeleton />}>
      <BudgetSectionWrapper searchParams={searchParams} />
    </Suspense>
  );
}

async function BudgetSectionWrapper({
  searchParams,
}: {
  searchParams: Promise<{ year?: string; month?: string; vista?: string }>;
}) {
  const params = await searchParams;
  const { year, month } = parsePeriod(params);

  return <BudgetSection year={year} month={month} view={parseBudgetView(params.vista)} />;
}
