import { Suspense } from "react";
import { parsePeriod } from "@/src/shared/lib/period";
import { parseExpensesFilter } from "@/src/features/expenses/utils/expenses-filter";
import ExpensesSection from "@/src/features/expenses/components/expenses-section";
import ExpensesSkeleton from "@/src/features/expenses/components/expenses-skeleton";

type ExpensesSearchParams = Promise<{
  year?: string;
  month?: string;
  vista?: string;
  rubro?: string;
  cuenta?: string;
}>;

export default function ExpensesPage({ searchParams }: { searchParams: ExpensesSearchParams }) {
  return (
    <Suspense fallback={<ExpensesSkeleton />}>
      <ExpensesSectionWrapper searchParams={searchParams} />
    </Suspense>
  );
}

async function ExpensesSectionWrapper({ searchParams }: { searchParams: ExpensesSearchParams }) {
  const params = await searchParams;
  const { year, month } = parsePeriod(params);

  return <ExpensesSection year={year} month={month} filter={parseExpensesFilter(params)} />;
}
