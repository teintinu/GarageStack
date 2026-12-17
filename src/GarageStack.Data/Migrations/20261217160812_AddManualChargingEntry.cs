using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarageStack.Data.Migrations;

/// <inheritdoc />
public partial class _20261217160812_AddManualChargingEntry : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsManual",
            table: "ChargingPlans",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<double>(
            name: "Latitude",
            table: "ChargingPlans",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LocationName",
            table: "ChargingPlans",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "Longitude",
            table: "ChargingPlans",
            type: "double precision",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsManual",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "Latitude",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "LocationName",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "Longitude",
            table: "ChargingPlans");
    }
}
