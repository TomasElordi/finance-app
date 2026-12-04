using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class SharedAuthorship : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "created_by_user_id",
                table: "shared_settlements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_shared_settlements_created_by_user_id",
                table: "shared_settlements",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_shared_expenses_created_by_user_id",
                table: "shared_expenses",
                column: "created_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_shared_expenses_users_created_by_user_id",
                table: "shared_expenses",
                column: "created_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_shared_settlements_users_created_by_user_id",
                table: "shared_settlements",
                column: "created_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_shared_expenses_users_created_by_user_id",
                table: "shared_expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_shared_settlements_users_created_by_user_id",
                table: "shared_settlements");

            migrationBuilder.DropIndex(
                name: "ix_shared_settlements_created_by_user_id",
                table: "shared_settlements");

            migrationBuilder.DropIndex(
                name: "ix_shared_expenses_created_by_user_id",
                table: "shared_expenses");

            migrationBuilder.DropColumn(
                name: "created_by_user_id",
                table: "shared_settlements");
        }
    }
}
