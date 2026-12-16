using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StarSailors.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddUserCreatedAndGachaExchange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsCreated",
                table: "game_user",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ExchangeCharacterCount",
                table: "gacha_state",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ExchangeMemoryPieceCount",
                table: "gacha_state",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // 旧版本在登录时给每个新号塞了一个 TID=11010 的占位角色，这个 ID 在 TCharacter 里不存在。
            // 老玩家的 IsCreated 默认是 false，下次登录会走选主角流程建出真正的主角，占位角色在这里删掉。
            migrationBuilder.Sql("DELETE FROM player_character WHERE \"TID\" = 11010;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsCreated",
                table: "game_user");

            migrationBuilder.DropColumn(
                name: "ExchangeCharacterCount",
                table: "gacha_state");

            migrationBuilder.DropColumn(
                name: "ExchangeMemoryPieceCount",
                table: "gacha_state");
        }
    }
}
