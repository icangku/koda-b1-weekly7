using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ewallet.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIdempotencyKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TopUpRequests_WalletId",
                table: "TopUpRequests");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "Transactions",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "TopUpRequests",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_SenderWalletId_IdempotencyKey",
                table: "Transactions",
                columns: new[] { "SenderWalletId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TopUpRequests_WalletId_IdempotencyKey",
                table: "TopUpRequests",
                columns: new[] { "WalletId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_SenderWalletId_IdempotencyKey",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_TopUpRequests_WalletId_IdempotencyKey",
                table: "TopUpRequests");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "TopUpRequests");

            migrationBuilder.CreateIndex(
                name: "IX_TopUpRequests_WalletId",
                table: "TopUpRequests",
                column: "WalletId");
        }
    }
}
