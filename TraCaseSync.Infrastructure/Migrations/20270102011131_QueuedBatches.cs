using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TraCaseSync.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class QueuedBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportRecordResults_BatchId",
                table: "ImportRecordResults");

            migrationBuilder.AddColumn<int>(
                name: "SourceIndex",
                table: "ImportRecordResults",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "NotifiedUtc",
                table: "ImportBatches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceHash",
                table: "ImportBatches",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Total",
                table: "ImportBatches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Existing rows need distinct values before the unique index can be built.
            migrationBuilder.Sql("UPDATE ImportRecordResults SET SourceIndex = Id;");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRecordResults_BatchId_SourceIndex",
                table: "ImportRecordResults",
                columns: new[] { "BatchId", "SourceIndex" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportRecordResults_BatchId_SourceIndex",
                table: "ImportRecordResults");

            migrationBuilder.DropColumn(
                name: "SourceIndex",
                table: "ImportRecordResults");

            migrationBuilder.DropColumn(
                name: "NotifiedUtc",
                table: "ImportBatches");

            migrationBuilder.DropColumn(
                name: "SourceHash",
                table: "ImportBatches");

            migrationBuilder.DropColumn(
                name: "Total",
                table: "ImportBatches");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRecordResults_BatchId",
                table: "ImportRecordResults",
                column: "BatchId");
        }
    }
}
