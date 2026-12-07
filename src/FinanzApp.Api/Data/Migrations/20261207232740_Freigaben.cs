using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanzApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Freigaben : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Vehicles",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Vehicles",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Purchases",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Purchases",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Policies",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Policies",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "MedicalBills",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "MedicalBills",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Loans",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Loans",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Employments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Employments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                table: "Depots",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "Depots",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "DepotShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DepotId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepotShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepotShares_Depots_DepotId",
                        column: x => x.DepotId,
                        principalTable: "Depots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DepotShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DocumentId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentShares_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DocumentShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EmploymentShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EmploymentId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmploymentShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmploymentShares_Employments_EmploymentId",
                        column: x => x.EmploymentId,
                        principalTable: "Employments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EmploymentShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LoanShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LoanId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LoanShares_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LoanShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MedicalBillShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MedicalBillId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalBillShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedicalBillShares_MedicalBills_MedicalBillId",
                        column: x => x.MedicalBillId,
                        principalTable: "MedicalBills",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MedicalBillShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PolicyShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PolicyId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PolicyShares_Policies_PolicyId",
                        column: x => x.PolicyId,
                        principalTable: "Policies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PolicyShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PurchaseId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseShares_Purchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "Purchases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PurchaseShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VehicleShares",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    HouseholdId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VehicleShares_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_OwnerUserId",
                table: "Vehicles",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_OwnerUserId",
                table: "Purchases",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Policies_OwnerUserId",
                table: "Policies",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalBills_OwnerUserId",
                table: "MedicalBills",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_OwnerUserId",
                table: "Loans",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Employments_OwnerUserId",
                table: "Employments",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Depots_OwnerUserId",
                table: "Depots",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DepotShares_DepotId_UserId",
                table: "DepotShares",
                columns: new[] { "DepotId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DepotShares_UserId",
                table: "DepotShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShares_DocumentId_UserId",
                table: "DocumentShares",
                columns: new[] { "DocumentId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentShares_UserId",
                table: "DocumentShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmploymentShares_EmploymentId_UserId",
                table: "EmploymentShares",
                columns: new[] { "EmploymentId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmploymentShares_UserId",
                table: "EmploymentShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanShares_LoanId_UserId",
                table: "LoanShares",
                columns: new[] { "LoanId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanShares_UserId",
                table: "LoanShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalBillShares_MedicalBillId_UserId",
                table: "MedicalBillShares",
                columns: new[] { "MedicalBillId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MedicalBillShares_UserId",
                table: "MedicalBillShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyShares_PolicyId_UserId",
                table: "PolicyShares",
                columns: new[] { "PolicyId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyShares_UserId",
                table: "PolicyShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseShares_PurchaseId_UserId",
                table: "PurchaseShares",
                columns: new[] { "PurchaseId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseShares_UserId",
                table: "PurchaseShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleShares_UserId",
                table: "VehicleShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleShares_VehicleId_UserId",
                table: "VehicleShares",
                columns: new[] { "VehicleId", "UserId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Depots_Users_OwnerUserId",
                table: "Depots",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Employments_Users_OwnerUserId",
                table: "Employments",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_Users_OwnerUserId",
                table: "Loans",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_MedicalBills_Users_OwnerUserId",
                table: "MedicalBills",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Policies_Users_OwnerUserId",
                table: "Policies",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Purchases_Users_OwnerUserId",
                table: "Purchases",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Vehicles_Users_OwnerUserId",
                table: "Vehicles",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Depots_Users_OwnerUserId",
                table: "Depots");

            migrationBuilder.DropForeignKey(
                name: "FK_Employments_Users_OwnerUserId",
                table: "Employments");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_Users_OwnerUserId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_MedicalBills_Users_OwnerUserId",
                table: "MedicalBills");

            migrationBuilder.DropForeignKey(
                name: "FK_Policies_Users_OwnerUserId",
                table: "Policies");

            migrationBuilder.DropForeignKey(
                name: "FK_Purchases_Users_OwnerUserId",
                table: "Purchases");

            migrationBuilder.DropForeignKey(
                name: "FK_Vehicles_Users_OwnerUserId",
                table: "Vehicles");

            migrationBuilder.DropTable(
                name: "DepotShares");

            migrationBuilder.DropTable(
                name: "DocumentShares");

            migrationBuilder.DropTable(
                name: "EmploymentShares");

            migrationBuilder.DropTable(
                name: "LoanShares");

            migrationBuilder.DropTable(
                name: "MedicalBillShares");

            migrationBuilder.DropTable(
                name: "PolicyShares");

            migrationBuilder.DropTable(
                name: "PurchaseShares");

            migrationBuilder.DropTable(
                name: "VehicleShares");

            migrationBuilder.DropIndex(
                name: "IX_Vehicles_OwnerUserId",
                table: "Vehicles");

            migrationBuilder.DropIndex(
                name: "IX_Purchases_OwnerUserId",
                table: "Purchases");

            migrationBuilder.DropIndex(
                name: "IX_Policies_OwnerUserId",
                table: "Policies");

            migrationBuilder.DropIndex(
                name: "IX_MedicalBills_OwnerUserId",
                table: "MedicalBills");

            migrationBuilder.DropIndex(
                name: "IX_Loans_OwnerUserId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Employments_OwnerUserId",
                table: "Employments");

            migrationBuilder.DropIndex(
                name: "IX_Depots_OwnerUserId",
                table: "Depots");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Purchases");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Purchases");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Policies");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "MedicalBills");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "MedicalBills");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Employments");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Employments");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "Depots");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "Depots");
        }
    }
}
