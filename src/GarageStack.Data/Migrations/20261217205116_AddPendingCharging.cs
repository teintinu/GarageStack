using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarageStack.Data.Migrations;

/// <inheritdoc />
public partial class _20261217205116_AddPendingCharging : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<double>(
            name: "GpsLatitude",
            table: "ChargingPlans",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "GpsLongitude",
            table: "ChargingPlans",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsPending",
            table: "ChargingPlans",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "GpsLatitude",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "GpsLongitude",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "IsPending",
            table: "ChargingPlans");
    }
}
