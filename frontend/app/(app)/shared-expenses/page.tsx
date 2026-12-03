import { Suspense } from "react";
import { parsePeriod } from "@/src/shared/lib/period";
import SharedExpensesSection from "@/src/features/shared-expenses/components/shared-expenses-section";
import SharedExpensesSkeleton from "@/src/features/shared-expenses/components/shared-expenses-skeleton";

type SearchParams = Promise<{ group?: string; year?: string; month?: string; join?: string }>;

export default function SharedExpensesPage({ searchParams }: { searchParams: SearchParams }) {
  return (
    <Suspense fallback={<SharedExpensesSkeleton />}>
      <SharedExpensesSectionWrapper searchParams={searchParams} />
    </Suspense>
  );
}

async function SharedExpensesSectionWrapper({ searchParams }: { searchParams: SearchParams }) {
  const params = await searchParams;
  const { year, month } = parsePeriod(params);

  return (
    <SharedExpensesSection
      groupId={params.group}
      year={year}
      month={month}
      joinCode={params.join}
    />
  );
}
