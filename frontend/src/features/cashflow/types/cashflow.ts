export type CashflowStatus = "Ok" | "Warning" | "Danger";

export type CashflowMovementKind = "Entry" | "Card" | "FixedBudget" | "VariableBudget" | "Event";

export interface CashflowMovement {
  kind: CashflowMovementKind;
  title: string;
  // Positive comes in, negative goes out.
  amount: number;
  eventId: string | null;
  // Was due on an earlier day and hasn't happened: moved to tomorrow.
  overdue: boolean;
  // Taken from the current month because its own month has no budget or events yet.
  assumed: boolean;
}

export interface CashflowDay {
  // yyyy-mm-dd
  date: string;
  projected: boolean;
  opening: number;
  movements: CashflowMovement[];
  closing: number;
}

// Which month a cash flow shows, from today: past is all real, next is all projected.
export type CashflowPeriod = "past" | "current" | "next";

// Day-by-day balance of the cash accounts: real up to today, projected after.
export interface Cashflow {
  year: number;
  month: number;
  today: string;
  from: string;
  // For the current month, today + 35 days: into next month. Otherwise the month's last day.
  to: string;
  hasCashAccounts: boolean;
  cashAccounts: string[];
  cashCushion: number | null;
  // End of today; for a past month, of its last day; for next month, the projected opening.
  currentBalance: number;
  floorBalance: number;
  floorDate: string;
  monthEndBalance: number;
  status: CashflowStatus;
  days: CashflowDay[];
  // Card statements due from the month's first day to `to` (current and next month only).
  cardStatements: CashflowCardStatement[];
  warnings: string[];
}

export interface CashflowCardStatement {
  cardId: string;
  cardName: string;
  year: number;
  month: number;
  dueDate: string;
  amount: number;
  paid: boolean;
  // Paid through a payment booked against the card's liability account: can't be unmarked.
  paidByLiability: boolean;
  // The entry the payment was registered with, from the card section: can't be unmarked.
  entryId: string | null;
}

export type CashflowEventType = "Inflow" | "Outflow";

export interface CashflowEvent {
  id: string;
  date: string;
  title: string;
  amount: number;
  type: CashflowEventType;
  accountId: string;
  accountName: string;
  counterpartAccountId: string | null;
  counterpartAccountName: string | null;
  repeats: boolean;
  confirmed: boolean;
  entryId: string | null;
}
