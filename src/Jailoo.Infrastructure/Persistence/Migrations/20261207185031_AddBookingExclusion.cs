using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jailoo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingExclusion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE booking_items ADD CONSTRAINT ex_booking_items_no_overlap EXCLUDE USING gist (unit_id WITH =, period WITH &&) WHERE (is_active AND unit_id IS NOT NULL);");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE booking_items DROP CONSTRAINT ex_booking_items_no_overlap;");

        }
    }
}

