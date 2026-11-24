using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BugBeading.Migrations
{
    /// <inheritdoc />
    public partial class ProductEngagementPredictions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProductEngagementPredictions",
                columns: table => new
                {
                    ID = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductName = table.Column<string>(type: "TEXT", maxLength: 25, nullable: false),
                    PredictionDateUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ObservationStartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ObservationEndUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EngagementScore = table.Column<float>(type: "REAL", nullable: false),
                    PredictedHighEngagement = table.Column<bool>(type: "INTEGER", nullable: false),
                    ModelVersion = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    TrainingDataType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductEngagementPredictions", x => x.ID);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductEngagementPredictions");
        }
    }
}
