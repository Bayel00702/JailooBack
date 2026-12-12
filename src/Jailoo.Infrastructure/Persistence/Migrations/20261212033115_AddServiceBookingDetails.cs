using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jailoo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceBookingDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "direction",
                table: "booking_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "meeting_point",
                table: "booking_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "people",
                table: "booking_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "service_date",
                table: "booking_items",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "service_time",
                table: "booking_items",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_booking_items_people",
                table: "booking_items",
                sql: "people IS NULL OR people >= 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_booking_items_people",
                table: "booking_items");

            migrationBuilder.DropColumn(
                name: "direction",
                table: "booking_items");

            migrationBuilder.DropColumn(
                name: "meeting_point",
                table: "booking_items");

            migrationBuilder.DropColumn(
                name: "people",
                table: "booking_items");

            migrationBuilder.DropColumn(
                name: "service_date",
                table: "booking_items");

            migrationBuilder.DropColumn(
                name: "service_time",
                table: "booking_items");
        }
    }
}
