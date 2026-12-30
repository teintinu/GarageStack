using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GarageStack.Data.Migrations;

/// <inheritdoc />
public partial class _20261230004856_AddChargeLimitAndLockRetry : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "StopRequestedAt",
            table: "ChargingPlans",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "LockAttempts",
            table: "AutoLockRules",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "LockLastAttemptAt",
            table: "AutoLockRules",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LockRequestedAt",
            table: "AutoLockRules",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ChargeLimitRules",
            columns: table => new
            {
                VehicleId = table.Column<int>(type: "integer", nullable: false),
                TargetSocPercent = table.Column<double>(type: "double precision", nullable: false),
                AutoStop = table.Column<bool>(type: "boolean", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChargeLimitRules", x => x.VehicleId);
                table.ForeignKey(
                    name: "FK_ChargeLimitRules_Vehicles_VehicleId",
                    column: x => x.VehicleId,
                    principalTable: "Vehicles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ChargeLimitRules");

        migrationBuilder.DropColumn(
            name: "StopRequestedAt",
            table: "ChargingPlans");

        migrationBuilder.DropColumn(
            name: "LockAttempts",
            table: "AutoLockRules");

        migrationBuilder.DropColumn(
            name: "LockLastAttemptAt",
            table: "AutoLockRules");

        migrationBuilder.DropColumn(
            name: "LockRequestedAt",
            table: "AutoLockRules");
    }
}
