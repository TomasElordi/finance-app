import { getAccounts } from "@/src/features/accounts/data/get-accounts";
import { getCardStatement } from "../data/get-card-statement";
import { getCardUpcoming } from "../data/get-card-upcoming";
import { getPeople } from "../data/get-people";
import { getCreditCards } from "../data/get-credit-cards";
import { getCardPayments } from "../data/get-card-payments";
import CardExpensesView from "./card-expenses-view";

interface CardExpensesSectionProps {
  year: number;
  month: number;
}

export default async function CardExpensesSection({ year, month }: CardExpensesSectionProps) {
  const [statement, upcoming, accounts, people, cards, payments] = await Promise.all([
    getCardStatement(year, month),
    getCardUpcoming(year, month),
    getAccounts(),
    getPeople(),
    getCreditCards(),
    getCardPayments(year, month),
  ]);

  return (
    <CardExpensesView
      statement={statement}
      upcoming={upcoming}
      accounts={accounts}
      people={people}
      cards={cards}
      payments={payments}
      year={year}
      month={month}
    />
  );
}
