using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialMediaWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddMediaAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AttachmentId",
                table: "Comments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AttachmentId",
                table: "ChatMessages",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MediaAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<int>(type: "int", nullable: false),
                    BlobName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaAttachments_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Comments_AttachmentId",
                table: "Comments",
                column: "AttachmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_AttachmentId",
                table: "ChatMessages",
                column: "AttachmentId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaAttachments_OwnerId",
                table: "MediaAttachments",
                column: "OwnerId");

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_MediaAttachments_AttachmentId",
                table: "ChatMessages",
                column: "AttachmentId",
                principalTable: "MediaAttachments",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Comments_MediaAttachments_AttachmentId",
                table: "Comments",
                column: "AttachmentId",
                principalTable: "MediaAttachments",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_MediaAttachments_AttachmentId",
                table: "ChatMessages");

            migrationBuilder.DropForeignKey(
                name: "FK_Comments_MediaAttachments_AttachmentId",
                table: "Comments");

            migrationBuilder.DropTable(
                name: "MediaAttachments");

            migrationBuilder.DropIndex(
                name: "IX_Comments_AttachmentId",
                table: "Comments");

            migrationBuilder.DropIndex(
                name: "IX_ChatMessages_AttachmentId",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "AttachmentId",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AttachmentId",
                table: "ChatMessages");
        }
    }
}
