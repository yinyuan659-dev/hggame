using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace StarSailors.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddShopPurchase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shop_purchase",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    ProductTID = table.Column<int>(type: "integer", nullable: false),
                    ShopTID = table.Column<int>(type: "integer", nullable: false),
                    BuyCount = table.Column<int>(type: "integer", nullable: false),
                    TotalBuyCount = table.Column<int>(type: "integer", nullable: false),
                    LastBuyTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shop_purchase", x => x.Id);
                    table.ForeignKey(
                        name: "FK_shop_purchase_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_shop_purchase_UserUID_ProductTID",
                table: "shop_purchase",
                columns: new[] { "UserUID", "ProductTID" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shop_purchase");
        }
    }
}
