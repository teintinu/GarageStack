using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GarageStack.Data.Migrations;

/// <inheritdoc />
public partial class _20261216170158_AddChargingPlans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ChargingPlans",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                VehicleId = table.Column<int>(type: "integer", nullable: false),
                StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ChargingStartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                StartSocPercent = table.Column<double>(type: "double precision", nullable: false),
                TargetSocPercent = table.Column<double>(type: "double precision", nullable: false),
                AutoStop = table.Column<bool>(type: "boolean", nullable: false),
                ChargerType = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                StartPowerKw = table.Column<double>(type: "double precision", nullable: false),
                ActivationFee = table.Column<double>(type: "double precision", nullable: false),
                PricePerKwh = table.Column<double>(type: "double precision", nullable: false),
                IdlePricePerMinute = table.Column<double>(type: "double precision", nullable: false),
                IdleGraceMinutes = table.Column<int>(type: "integer", nullable: false),
                FinalSocPercent = table.Column<double>(type: "double precision", nullable: true),
                EnergyKwh = table.Column<double>(type: "double precision", nullable: true),
                TotalCost = table.Column<double>(type: "double precision", nullable: true),
                TargetReached = table.Column<bool>(type: "boolean", nullable: false),
                StopReason = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChargingPlans", x => x.Id);
                table.ForeignKey(
                    name: "FK_ChargingPlans_Vehicles_VehicleId",
                    column: x => x.VehicleId,
                    principalTable: "Vehicles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ChargingPlans_VehicleId_EndedAt",
            table: "ChargingPlans",
            columns: new[] { "VehicleId", "EndedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ChargingPlans");
    }
}
