using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace StarSailors.Database.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account",
                columns: table => new
                {
                    AccountUID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DID = table.Column<string>(type: "text", nullable: true),
                    Token = table.Column<string>(type: "text", nullable: true),
                    Platform = table.Column<int>(type: "integer", nullable: false),
                    EncryptKey = table.Column<string>(type: "text", nullable: true),
                    EncryptIv = table.Column<string>(type: "text", nullable: true),
                    AppGuardUCID = table.Column<string>(type: "text", nullable: true),
                    IsBlocked = table.Column<bool>(type: "boolean", nullable: false),
                    CreateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastLoginTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account", x => x.AccountUID);
                });

            migrationBuilder.CreateTable(
                name: "game_user",
                columns: table => new
                {
                    UserUID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AccountUID = table.Column<long>(type: "bigint", nullable: false),
                    SUID = table.Column<long>(type: "bigint", nullable: false),
                    ServerUID = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: true),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Exp = table.Column<long>(type: "bigint", nullable: false),
                    Gold = table.Column<long>(type: "bigint", nullable: false),
                    Diamond = table.Column<long>(type: "bigint", nullable: false),
                    Cash = table.Column<long>(type: "bigint", nullable: false),
                    Lang = table.Column<int>(type: "integer", nullable: false),
                    Sound = table.Column<int>(type: "integer", nullable: false),
                    Country = table.Column<int>(type: "integer", nullable: false),
                    GameOptionFlags = table.Column<int>(type: "integer", nullable: false),
                    GuildUID = table.Column<long>(type: "bigint", nullable: false),
                    CurStamina = table.Column<int>(type: "integer", nullable: false),
                    MaxStamina = table.Column<int>(type: "integer", nullable: false),
                    StaminaUpdateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TutorialJson = table.Column<string>(type: "text", nullable: true),
                    CreateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastLoginTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_game_user", x => x.UserUID);
                    table.ForeignKey(
                        name: "FK_game_user_account_AccountUID",
                        column: x => x.AccountUID,
                        principalTable: "account",
                        principalColumn: "AccountUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "gacha_history",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    GachaTID = table.Column<int>(type: "integer", nullable: false),
                    RewardTID = table.Column<int>(type: "integer", nullable: false),
                    RewardQuality = table.Column<int>(type: "integer", nullable: false),
                    PityCount = table.Column<int>(type: "integer", nullable: false),
                    CreateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gacha_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_gacha_history_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inventory",
                columns: table => new
                {
                    ItemUID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    TID = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: true),
                    Amount = table.Column<long>(type: "bigint", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Exp = table.Column<long>(type: "bigint", nullable: false),
                    EquipCharUID = table.Column<long>(type: "bigint", nullable: false),
                    IsLock = table.Column<bool>(type: "boolean", nullable: false),
                    EndTicks = table.Column<long>(type: "bigint", nullable: false),
                    ExtraJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory", x => x.ItemUID);
                    table.ForeignKey(
                        name: "FK_inventory_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "mail",
                columns: table => new
                {
                    MailUID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    MailTID = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: true),
                    Message = table.Column<string>(type: "text", nullable: true),
                    LinkURL = table.Column<string>(type: "text", nullable: true),
                    RewardListJson = table.Column<string>(type: "text", nullable: true),
                    Sender = table.Column<int>(type: "integer", nullable: false),
                    IsRead = table.Column<bool>(type: "boolean", nullable: false),
                    IsDelete = table.Column<bool>(type: "boolean", nullable: false),
                    CreateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpireTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mail", x => x.MailUID);
                    table.ForeignKey(
                        name: "FK_mail_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "player_character",
                columns: table => new
                {
                    CharacterUID = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    TID = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Exp = table.Column<long>(type: "bigint", nullable: false),
                    QualityValue = table.Column<int>(type: "integer", nullable: false),
                    RelationshipExp = table.Column<long>(type: "bigint", nullable: false),
                    Favorite = table.Column<bool>(type: "boolean", nullable: false),
                    CostumeID = table.Column<int>(type: "integer", nullable: false),
                    SkillListJson = table.Column<string>(type: "text", nullable: true),
                    EquipSlotMapJson = table.Column<string>(type: "text", nullable: true),
                    EquipArtifactSlotMapJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_player_character", x => x.CharacterUID);
                    table.ForeignKey(
                        name: "FK_player_character_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "quest",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    QuestTID = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "text", nullable: true),
                    Progress = table.Column<int>(type: "integer", nullable: false),
                    IsCompleted = table.Column<bool>(type: "boolean", nullable: false),
                    IsRewarded = table.Column<bool>(type: "boolean", nullable: false),
                    UpdateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quest", x => x.Id);
                    table.ForeignKey(
                        name: "FK_quest_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stage_progress",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserUID = table.Column<long>(type: "bigint", nullable: false),
                    StageTID = table.Column<int>(type: "integer", nullable: false),
                    StageType = table.Column<int>(type: "integer", nullable: false),
                    ClearRank = table.Column<int>(type: "integer", nullable: false),
                    PlayCnt = table.Column<int>(type: "integer", nullable: false),
                    ClearCnt = table.Column<int>(type: "integer", nullable: false),
                    BestTurn = table.Column<int>(type: "integer", nullable: false),
                    RewardFlags = table.Column<int>(type: "integer", nullable: false),
                    UpdateTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stage_progress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_stage_progress_game_user_UserUID",
                        column: x => x.UserUID,
                        principalTable: "game_user",
                        principalColumn: "UserUID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_account_DID",
                table: "account",
                column: "DID");

            migrationBuilder.CreateIndex(
                name: "IX_account_Token",
                table: "account",
                column: "Token");

            migrationBuilder.CreateIndex(
                name: "IX_gacha_history_UserUID",
                table: "gacha_history",
                column: "UserUID");

            migrationBuilder.CreateIndex(
                name: "IX_game_user_AccountUID",
                table: "game_user",
                column: "AccountUID");

            migrationBuilder.CreateIndex(
                name: "IX_game_user_SUID",
                table: "game_user",
                column: "SUID");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_UserUID",
                table: "inventory",
                column: "UserUID");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_UserUID_Kind",
                table: "inventory",
                columns: new[] { "UserUID", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_mail_UserUID",
                table: "mail",
                column: "UserUID");

            migrationBuilder.CreateIndex(
                name: "IX_player_character_UserUID",
                table: "player_character",
                column: "UserUID");

            migrationBuilder.CreateIndex(
                name: "IX_quest_UserUID",
                table: "quest",
                column: "UserUID");

            migrationBuilder.CreateIndex(
                name: "IX_stage_progress_UserUID_StageTID",
                table: "stage_progress",
                columns: new[] { "UserUID", "StageTID" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gacha_history");

            migrationBuilder.DropTable(
                name: "inventory");

            migrationBuilder.DropTable(
                name: "mail");

            migrationBuilder.DropTable(
                name: "player_character");

            migrationBuilder.DropTable(
                name: "quest");

            migrationBuilder.DropTable(
                name: "stage_progress");

            migrationBuilder.DropTable(
                name: "game_user");

            migrationBuilder.DropTable(
                name: "account");
        }
    }
}
