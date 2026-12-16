using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    // Row level security per user (docs/security.md, "Base de datos"). The API sets
    // app.user_id on every connection it opens (UserContextConnectionInterceptor), and every
    // table with user data only shows that user's rows (or their groups' rows).
    //
    // The policies only bind once finance_app loses BYPASSRLS (app-role.sql, applied by hand
    // after the deploy): until then they exist but don't filter, so this migration can go
    // out before the code that sets app.user_id is live.
    //
    // Policies are TO finance_app: Supabase's anon and authenticated roles keep no policy at
    // all, so its Data API stays blocked. That's why finance_app has to exist before this
    // migration runs (it does in production; the tests create it first).
    /// <inheritdoc />
    public partial class AddRowLevelSecurityPolicies : Migration
    {
        // Tables whose rows belong to one user, by their user_id column.
        internal static readonly string[] OwnedTables =
        [
            "accounts", "account_groups", "entries", "budgets", "people", "card_items",
            "investment_portfolios", "investment_groups", "investment_holdings",
            "investment_trades", "investment_incomes", "investment_snapshots",
            "iol_login_failures"
        ];

        // Tables of a shared group, by their group_id column.
        internal static readonly string[] GroupTables =
        [
            "shared_group_members", "shared_categories", "shared_expenses", "shared_settlements"
        ];

        // Read before anyone is logged in (login, refresh, OAuth, token revocation, rate
        // limits) or shared between users (a group member's name): open to the app's role.
        internal static readonly string[] AppTables =
        [
            "users", "refresh_token", "oauth_clients", "oauth_authorization_codes",
            "oauth_refresh_tokens", "login_failures", "revoked_tokens", "rate_limit_counters"
        ];

        private const string UserId = "(SELECT public.app_user_id())";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'finance_app') THEN
                        RAISE EXCEPTION 'The finance_app role must exist before this migration: run api/Database/app-role.sql first.';
                    END IF;
                END $$;
                """);

            // The user of the request, or NULL when there is none (anonymous endpoints): then
            // every policy below is false and nothing shows. Fails closed.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.app_user_id() RETURNS uuid
                    LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('app.user_id', true), '')::uuid $$;
                """);

            // SECURITY DEFINER so the policy of shared_group_members can ask about membership
            // without running into itself. The owner is always a member too; checking it lets
            // the first rows of a new group (its owner's membership, its categories) go in.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.app_is_group_member(p_group_id uuid) RETURNS boolean
                    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
                    AS $$
                        SELECT EXISTS (SELECT 1 FROM public.shared_group_members m
                                       WHERE m.group_id = p_group_id AND m.user_id = public.app_user_id())
                            OR EXISTS (SELECT 1 FROM public.shared_groups g
                                       WHERE g.id = p_group_id AND g.owner_user_id = public.app_user_id())
                    $$;
                """);

            // Joining by invite code happens before the user can see the group. Validates the
            // code and the member cap and adds the membership with the group's row locked, all
            // for the user of the connection (app.user_id), never for one passed in.
            // result: joined | member (already was) | full | invalid (wrong or expired code).
            migrationBuilder.Sql("""
                CREATE FUNCTION public.shared_group_join(p_code text, p_max_members integer)
                    RETURNS TABLE (result text, joined_group_id uuid)
                    LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = ''
                    AS $$
                    DECLARE
                        v_user uuid := public.app_user_id();
                        v_group uuid;
                    BEGIN
                        IF v_user IS NULL THEN
                            RETURN QUERY SELECT 'invalid'::text, NULL::uuid;
                            RETURN;
                        END IF;

                        SELECT g.id INTO v_group FROM public.shared_groups g
                        WHERE g.invite_code = p_code AND g.invite_code_expires_at > now()
                        FOR UPDATE;
                        IF v_group IS NULL THEN
                            RETURN QUERY SELECT 'invalid'::text, NULL::uuid;
                            RETURN;
                        END IF;

                        IF EXISTS (SELECT 1 FROM public.shared_group_members m
                                   WHERE m.group_id = v_group AND m.user_id = v_user) THEN
                            RETURN QUERY SELECT 'member'::text, v_group;
                            RETURN;
                        END IF;

                        IF (SELECT count(*) FROM public.shared_group_members m WHERE m.group_id = v_group) >= p_max_members THEN
                            RETURN QUERY SELECT 'full'::text, NULL::uuid;
                            RETURN;
                        END IF;

                        INSERT INTO public.shared_group_members (id, group_id, user_id, joined_at)
                        VALUES (gen_random_uuid(), v_group, v_user, now());
                        RETURN QUERY SELECT 'joined'::text, v_group;
                    END $$;
                """);

            // Invite codes are unique across all groups, most of which the user can't see.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.shared_group_invite_code_exists(p_code text) RETURNS boolean
                    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
                    AS $$ SELECT EXISTS (SELECT 1 FROM public.shared_groups g WHERE g.invite_code = p_code) $$;
                """);

            // Only the app's role runs them. Supabase grants EXECUTE on new functions in public
            // to anon and authenticated, which its Data API exposes as RPC.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    f text;
                    r text;
                BEGIN
                    FOREACH f IN ARRAY ARRAY[
                        'public.app_user_id()',
                        'public.app_is_group_member(uuid)',
                        'public.shared_group_join(text, integer)',
                        'public.shared_group_invite_code_exists(text)']
                    LOOP
                        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
                        FOREACH r IN ARRAY ARRAY['anon', 'authenticated']
                        LOOP
                            IF EXISTS (SELECT FROM pg_roles WHERE rolname = r) THEN
                                EXECUTE format('REVOKE ALL ON FUNCTION %s FROM %I', f, r);
                            END IF;
                        END LOOP;
                        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO finance_app', f);
                    END LOOP;
                END $$;
                """);

            // Explicit, without relying on Supabase's ensure_rls trigger.
            foreach (var table in OwnedTables.Concat(["entry_lines", "investment_snapshot_groups", "shared_groups", "shared_expense_splits"]).Concat(GroupTables).Concat(AppTables))
                migrationBuilder.Sql($"ALTER TABLE public.{table} ENABLE ROW LEVEL SECURITY;");

            // WITH CHECK keeps rows from being inserted for, or moved to, another user.
            foreach (var table in OwnedTables)
                migrationBuilder.Sql($"""
                    CREATE POLICY user_rows ON public.{table} FOR ALL TO finance_app
                        USING (user_id = {UserId}) WITH CHECK (user_id = {UserId});
                    """);

            migrationBuilder.Sql("""
                CREATE POLICY user_rows ON public.entry_lines FOR ALL TO finance_app
                    USING (EXISTS (SELECT 1 FROM public.entries e WHERE e.id = entry_id))
                    WITH CHECK (EXISTS (SELECT 1 FROM public.entries e WHERE e.id = entry_id));
                """);
            migrationBuilder.Sql("""
                CREATE POLICY user_rows ON public.investment_snapshot_groups FOR ALL TO finance_app
                    USING (EXISTS (SELECT 1 FROM public.investment_snapshots s WHERE s.id = snapshot_id))
                    WITH CHECK (EXISTS (SELECT 1 FROM public.investment_snapshots s WHERE s.id = snapshot_id));
                """);

            // shared_groups by command: a new group only for oneself, and an owner who leaves
            // hands the group over (the update's new row no longer has them as owner, and their
            // membership may already be gone in the same save).
            migrationBuilder.Sql($"""
                CREATE POLICY member_select ON public.shared_groups FOR SELECT TO finance_app
                    USING (owner_user_id = {UserId} OR public.app_is_group_member(id));
                CREATE POLICY member_insert ON public.shared_groups FOR INSERT TO finance_app
                    WITH CHECK (owner_user_id = {UserId});
                CREATE POLICY member_update ON public.shared_groups FOR UPDATE TO finance_app
                    USING (owner_user_id = {UserId} OR public.app_is_group_member(id))
                    WITH CHECK (true);
                CREATE POLICY member_delete ON public.shared_groups FOR DELETE TO finance_app
                    USING (owner_user_id = {UserId} OR public.app_is_group_member(id));
                """);

            foreach (var table in GroupTables)
                migrationBuilder.Sql($"""
                    CREATE POLICY group_rows ON public.{table} FOR ALL TO finance_app
                        USING (public.app_is_group_member(group_id))
                        WITH CHECK (public.app_is_group_member(group_id));
                    """);

            migrationBuilder.Sql("""
                CREATE POLICY group_rows ON public.shared_expense_splits FOR ALL TO finance_app
                    USING (EXISTS (SELECT 1 FROM public.shared_expenses e WHERE e.id = expense_id))
                    WITH CHECK (EXISTS (SELECT 1 FROM public.shared_expenses e WHERE e.id = expense_id));
                """);

            foreach (var table in AppTables)
                migrationBuilder.Sql($"""
                    CREATE POLICY app_rows ON public.{table} FOR ALL TO finance_app
                        USING (true) WITH CHECK (true);
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // RLS itself stays on: Supabase turns it on for every table anyway.
            foreach (var table in OwnedTables.Concat(["entry_lines", "investment_snapshot_groups"]))
                migrationBuilder.Sql($"DROP POLICY IF EXISTS user_rows ON public.{table};");
            foreach (var name in new[] { "member_select", "member_insert", "member_update", "member_delete" })
                migrationBuilder.Sql($"DROP POLICY IF EXISTS {name} ON public.shared_groups;");
            foreach (var table in GroupTables.Append("shared_expense_splits"))
                migrationBuilder.Sql($"DROP POLICY IF EXISTS group_rows ON public.{table};");
            foreach (var table in AppTables)
                migrationBuilder.Sql($"DROP POLICY IF EXISTS app_rows ON public.{table};");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.shared_group_invite_code_exists(text);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.shared_group_join(text, integer);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.app_is_group_member(uuid);");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.app_user_id();");
        }
    }
}
