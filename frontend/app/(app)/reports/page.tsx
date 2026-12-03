import { Suspense } from "react";
import { parsePeriod, parseYear } from "@/src/shared/lib/period";
import ReportsSection from "@/src/features/reports/components/reports-section";
import ReportsSkeleton from "@/src/features/reports/components/reports-skeleton";

interface ReportsPageProps {
  searchParams: Promise<{ tab?: string; year?: string; month?: string; bsYear?: string }>;
}

export default function ReportsPage({ searchParams }: ReportsPageProps) {
  return (
    <Suspense fallback={<ReportsSkeleton />}>
      <ReportsSectionWrapper searchParams={searchParams} />
    </Suspense>
  );
}

async function ReportsSectionWrapper({
  searchParams,
}: {
  searchParams: Promise<{ tab?: string; year?: string; month?: string; bsYear?: string }>;
}) {
  const params = await searchParams;
  const { year, month } = parsePeriod(params);
  const bsYear = parseYear(params.bsYear);
  const tab = params.tab === "balance" ? "balance" : "income";

  return <ReportsSection tab={tab} year={year} month={month} bsYear={bsYear} />;
}
