using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Presencia.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PresenciaDbContext))]
[Migration("20261226000003_RenameToEnterpriseDomain")]
public sealed class RenameToEnterpriseDomain : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(SqlScriptLoader.Load("06_Migrate_EnterpriseDomain.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("03_SP_Attendance_RegisterMark.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("04_SP_Reports_AttendanceSummaryByEmployee.sql"));
        migrationBuilder.Sql(SqlScriptLoader.Load("05_SP_Reports_DailyPunctualityTrend.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID('dbo.organization_config', 'U') IS NOT NULL
               AND OBJECT_ID('dbo.school_config', 'U') IS NULL
                EXEC sys.sp_rename 'dbo.organization_config', 'school_config';

            IF COL_LENGTH('dbo.attendance', 'workDate') IS NOT NULL
               AND COL_LENGTH('dbo.attendance', 'schoolDate') IS NULL
                EXEC sys.sp_rename 'dbo.attendance.workDate', 'schoolDate', 'COLUMN';
            """);
    }
}
