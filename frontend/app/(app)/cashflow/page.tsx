import { Suspense } from "react";
import { parsePeriod } from "@/src/shared/lib/period";
import { argentinaToday } from "@/src/shared/lib/argentina-date";
import CashflowSection from "@/src/features/cashflow/components/cashflow-section";
import CashflowSkeleton from "@/src/features/cashflow/components/cashflow-skeleton";

interface CashflowPageProps {
  searchParams: Promise<{ year?: string; month?: string }>;
}

export default function CashflowPage({ searchParams }: CashflowPageProps) {
  return (
    <Suspense fallback={<CashflowSkeleton />}>
      <CashflowSectionWrapper searchParams={searchParams} />
    </Suspense>
  );
}

async function CashflowSectionWrapper({ searchParams }: { searchParams: Promise<{ year?: string; month?: string }> }) {
  const params = await searchParams;
  let { year, month } = parsePeriod(params);
  // The cash flow is projected from the current month: a later one in the URL shows this one.
  const today = argentinaToday();
  if (year * 12 + month > today.year * 12 + today.month) ({ year, month } = today);

  return <CashflowSection year={year} month={month} />;
}
