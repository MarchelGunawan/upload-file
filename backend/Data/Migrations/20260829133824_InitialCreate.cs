using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "meta_data",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WrapKey = table.Column<string>(type: "text", nullable: false),
                    FileNameOriginal = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    FileNameStored = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    MimeType = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FileSize = table.Column<long>(type: "bigint", nullable: false),
                    StorageUrl = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    FileHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    KeyId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EncryptionVersion = table.Column<byte>(type: "smallint", nullable: false),
                    EncryptionAlgo = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    WrapAlgo = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ChunkSize = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meta_data", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "upload_jobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    MetaDataId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Progress = table.Column<int>(type: "integer", nullable: false),
                    OriginalFileName = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    MimeType = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SrcPath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    EncPath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    PlaintextSize = table.Column<long>(type: "bigint", nullable: false),
                    EncryptedSize = table.Column<long>(type: "bigint", nullable: false),
                    GcsObjectName = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    GcsSessionUri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    GcsCommittedOffset = table.Column<long>(type: "bigint", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_upload_jobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_upload_jobs_meta_data_MetaDataId",
                        column: x => x.MetaDataId,
                        principalTable: "meta_data",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_meta_data_CreatedDate",
                table: "meta_data",
                column: "CreatedDate");

            migrationBuilder.CreateIndex(
                name: "IX_meta_data_UserId",
                table: "meta_data",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_upload_jobs_BatchId",
                table: "upload_jobs",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_upload_jobs_MetaDataId",
                table: "upload_jobs",
                column: "MetaDataId");

            migrationBuilder.CreateIndex(
                name: "IX_upload_jobs_Status",
                table: "upload_jobs",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_upload_jobs_UserId",
                table: "upload_jobs",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "upload_jobs");

            migrationBuilder.DropTable(
                name: "meta_data");
        }
    }
}
