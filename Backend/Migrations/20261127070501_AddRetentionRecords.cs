using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialMediaWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddRetentionRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RetainedRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceId = table.Column<int>(type: "int", nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetainedRecords", x => x.Id);
                });

            // Preserve the remaining retention period for existing moderated content.
            migrationBuilder.Sql("""
                INSERT INTO RetainedRecords (Kind, SourceId, Payload, RecordedAt, ExpiresAt)
                SELECT 'Post', p.Id, (SELECT p.UserId, p.Descriprion, p.AltText, p.ImagePath,
                    p.MusicPath, p.CreatedAt FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                    p.HiddenAt, DATEADD(day, 180, p.HiddenAt)
                FROM Posts p WHERE p.HiddenAt > DATEADD(day, -180, SYSUTCDATETIME());

                INSERT INTO RetainedRecords (Kind, SourceId, Payload, RecordedAt, ExpiresAt)
                SELECT 'Comment', c.Id, (SELECT c.UserId, c.PostId, c.Text, c.GifId, c.CreatedAt,
                    a.Id AS AttachmentId, a.BlobName FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                    c.HiddenAt, DATEADD(day, 180, c.HiddenAt)
                FROM Comments c LEFT JOIN MediaAttachments a ON a.Id = c.AttachmentId
                WHERE c.HiddenAt > DATEADD(day, -180, SYSUTCDATETIME());
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RetainedRecords_ExpiresAt",
                table: "RetainedRecords",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RetainedRecords");
        }
    }
}
