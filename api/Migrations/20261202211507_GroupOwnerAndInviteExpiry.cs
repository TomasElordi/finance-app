using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class GroupOwnerAndInviteExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "invite_code_expires_at",
                table: "shared_groups",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "owner_user_id",
                table: "shared_groups",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing groups: the owner is the oldest member, and the current code stays valid for
            // a full lifetime from now so nobody's pending invitation breaks with the deploy.
            // A group without members can't exist (the last member leaving deletes it); if one
            // did, nobody could reach it, and it would break the foreign key, so it goes.
            migrationBuilder.Sql("""
                DELETE FROM shared_groups g
                WHERE NOT EXISTS (SELECT 1 FROM shared_group_members m WHERE m.group_id = g.id);

                UPDATE shared_groups g
                SET owner_user_id = (
                        SELECT m.user_id FROM shared_group_members m
                        WHERE m.group_id = g.id
                        ORDER BY m.joined_at, m.id
                        LIMIT 1),
                    invite_code_expires_at = now() + interval '7 days';
                """);

            migrationBuilder.CreateIndex(
                name: "ix_shared_groups_owner_user_id",
                table: "shared_groups",
                column: "owner_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_shared_groups_users_owner_user_id",
                table: "shared_groups",
                column: "owner_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_shared_groups_users_owner_user_id",
                table: "shared_groups");

            migrationBuilder.DropIndex(
                name: "ix_shared_groups_owner_user_id",
                table: "shared_groups");

            migrationBuilder.DropColumn(
                name: "invite_code_expires_at",
                table: "shared_groups");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "shared_groups");
        }
    }
}
