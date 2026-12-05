import { AccountGroup } from "../types/account";
import { getNatureLabel, getNatureOrder } from "../utils/nature";
import ArchiveRubroButton from "./archive-rubro-button";
import DeleteRubroForm from "./delete-rubro-form";

// Rubros the user no longer uses. Their accounts are all archived, and the months where they had a budget still
// show it; here they can be unarchived or deleted.
export default function ArchivedRubros({ groups }: { groups: AccountGroup[] }) {
  const sorted = [...groups].sort(
    (a, b) => getNatureOrder(a.nature) - getNatureOrder(b.nature) || a.name.localeCompare(b.name, "es"),
  );

  return (
    <details className="rounded-lg border">
      <summary className="cursor-pointer px-4 py-3 text-sm font-medium text-muted-foreground">
        {`Archivados (${groups.length})`}
      </summary>
      <ul className="flex flex-col border-t px-1 py-1">
        {sorted.map((g) => (
          <li key={g.id} className="flex items-center justify-between gap-2 rounded-md px-3 py-2">
            <span className="text-sm">
              {g.name}
              <span className="ml-2 text-xs text-muted-foreground">{getNatureLabel(g.nature)}</span>
            </span>
            <div className="flex items-center gap-1">
              <ArchiveRubroButton id={g.id} name={g.name} archived />
              <DeleteRubroForm id={g.id} name={g.name} />
            </div>
          </li>
        ))}
      </ul>
    </details>
  );
}
