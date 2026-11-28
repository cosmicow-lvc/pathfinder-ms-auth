using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace msauth.Migrations;

/// <inheritdoc />
public partial class _20261128143753_PersistRefreshTokenHashes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RefreshTokenHash",
            table: "sessions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_sessions_RefreshTokenHash",
            table: "sessions",
            column: "RefreshTokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_sessions_TokenHash",
            table: "sessions",
            column: "TokenHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_sessions_RefreshTokenHash",
            table: "sessions");

        migrationBuilder.DropIndex(
            name: "IX_sessions_TokenHash",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "RefreshTokenHash",
            table: "sessions");
    }
}
