using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SchoolAttendance.Infrastructure.Persistence.Migrations;

[DbContext(typeof(SchoolAttendanceDbContext))]
[Migration("20261226000002_AddReportingStoredProceduresAndIndexes")]
public sealed class AddReportingStoredProceduresAndIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Cada archivo .sql es un recurso embebido: fuente única de verdad para EF Core y GitHub T-SQL.
        migrationBuilder.Sql(SqlScriptLoader.Load("02_Indexes_Reporting.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("03_SP_Attendance_RegisterMark.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("04_SP_Reports_AttendanceSummaryByEmployee.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("05_SP_Reports_DailyPunctualityTrend.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP PROCEDURE IF EXISTS dbo.usp_Reports_DailyPunctualityTrend;
            DROP PROCEDURE IF EXISTS dbo.usp_Reports_AttendanceSummaryByEmployee;
            DROP PROCEDURE IF EXISTS dbo.usp_Attendance_RegisterMark;
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_schoolDate_covering' AND object_id = OBJECT_ID('dbo.attendance'))
                DROP INDEX IX_attendance_schoolDate_covering ON dbo.attendance;
            """);
    }
}
