import { getAccounts } from "@/src/features/accounts/data/get-accounts";
import { getCardStatement } from "../data/get-card-statement";
import { getCardUpcoming } from "../data/get-card-upcoming";
import { getPeople } from "../data/get-people";
import { getCreditCards } from "../data/get-credit-cards";
import CardExpensesView from "./card-expenses-view";

interface CardExpensesSectionProps {
  year: number;
  month: number;
}

export default async function CardExpensesSection({ year, month }: CardExpensesSectionProps) {
  const [statement, upcoming, accounts, people, cards] = await Promise.all([
    getCardStatement(year, month),
    getCardUpcoming(year, month),
    getAccounts(),
    getPeople(),
    getCreditCards(),
  ]);

  return (
    <CardExpensesView
      statement={statement}
      upcoming={upcoming}
      accounts={accounts}
      people={people}
      cards={cards}
      year={year}
      month={month}
    />
  );
}
