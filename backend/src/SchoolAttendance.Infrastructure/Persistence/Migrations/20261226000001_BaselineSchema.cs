using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SchoolAttendance.Infrastructure.Persistence.Migrations;

[DbContext(typeof(SchoolAttendanceDbContext))]
[Migration("20261226000001_BaselineSchema")]
public sealed class BaselineSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Ejecuta el archivo T-SQL embebido (fuente única de verdad del esquema).
        migrationBuilder.Sql(SqlScriptLoader.Load("01_Schema_Tables_Keys_Constraints.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID('dbo.TR_employees_code_immutable', 'TR') IS NOT NULL DROP TRIGGER dbo.TR_employees_code_immutable;
            IF OBJECT_ID('dbo.employee_code_sequence', 'SO') IS NOT NULL DROP SEQUENCE dbo.employee_code_sequence;
            IF OBJECT_ID('dbo.enrollment_tickets', 'U') IS NOT NULL DROP TABLE dbo.enrollment_tickets;
            IF OBJECT_ID('dbo.attendance', 'U') IS NOT NULL DROP TABLE dbo.attendance;
            IF OBJECT_ID('dbo.biometrics', 'U') IS NOT NULL DROP TABLE dbo.biometrics;
            IF OBJECT_ID('dbo.employees', 'U') IS NOT NULL DROP TABLE dbo.employees;
            IF OBJECT_ID('dbo.school_config', 'U') IS NOT NULL DROP TABLE dbo.school_config;
            IF OBJECT_ID('dbo.admin_users', 'U') IS NOT NULL DROP TABLE dbo.admin_users;
            """);
    }
}
