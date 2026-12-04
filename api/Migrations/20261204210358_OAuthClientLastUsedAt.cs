using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class OAuthClientLastUsedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "last_used_at",
                table: "oauth_clients",
                type: "timestamp with time zone",
                nullable: true);

            // Clients that still hold refresh tokens are in use: the newest token was issued
            // 90 days (its lifetime) before it expires. The rest stay null and, being older
            // than a day, are deleted on the next registration.
            migrationBuilder.Sql("""
                UPDATE oauth_clients c
                SET last_used_at = t.last_issued
                FROM (
                    SELECT client_id, max(expires_at) - interval '90 days' AS last_issued
                    FROM oauth_refresh_tokens
                    GROUP BY client_id
                ) t
                WHERE t.client_id = c.id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_used_at",
                table: "oauth_clients");
        }
    }
}
