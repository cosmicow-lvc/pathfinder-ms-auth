using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace msauth.Migrations;

/// <inheritdoc />
public partial class _20261128144921_PersistRefreshTokenExpiration : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RefreshExpiresAt",
            table: "sessions",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RefreshExpiresAt",
            table: "sessions");
    }
}
