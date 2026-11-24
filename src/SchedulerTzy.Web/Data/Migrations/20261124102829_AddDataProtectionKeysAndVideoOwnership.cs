using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SchedulerTzy.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDataProtectionKeysAndVideoOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VideoItems_YouTubeVideoId",
                table: "VideoItems");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "VideoItems",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    Xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VideoItems_OwnerId_YouTubeVideoId",
                table: "VideoItems",
                columns: new[] { "OwnerId", "YouTubeVideoId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_VideoItems_AspNetUsers_OwnerId",
                table: "VideoItems",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_VideoItems_AspNetUsers_OwnerId",
                table: "VideoItems");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropIndex(
                name: "IX_VideoItems_OwnerId_YouTubeVideoId",
                table: "VideoItems");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "VideoItems");

            migrationBuilder.CreateIndex(
                name: "IX_VideoItems_YouTubeVideoId",
                table: "VideoItems",
                column: "YouTubeVideoId");
        }
    }
}
