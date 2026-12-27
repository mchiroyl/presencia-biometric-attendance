using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Presencia.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PresenciaDbContext))]
[Migration("20261226000002_AddReportingStoredProceduresAndIndexes")]
public sealed class AddReportingStoredProceduresAndIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(SqlScriptLoader.Load("02_Indexes_Reporting.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_workDate_covering' AND object_id = OBJECT_ID('dbo.attendance'))
                DROP INDEX IX_attendance_workDate_covering ON dbo.attendance;
            """);
    }
}
