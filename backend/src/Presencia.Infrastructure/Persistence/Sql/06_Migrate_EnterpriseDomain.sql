-- ============================================================================
-- Presencia · Migración no destructiva hacia nomenclatura empresarial
-- Renombra school_config -> organization_config y schoolDate -> workDate
-- preservando el 100% de los datos existentes.
-- ============================================================================

IF OBJECT_ID('dbo.school_config', 'U') IS NOT NULL
   AND OBJECT_ID('dbo.organization_config', 'U') IS NULL
BEGIN
    EXEC sys.sp_rename 'dbo.school_config', 'organization_config';
    UPDATE dbo.organization_config
    SET name = N'Mi Organización'
    WHERE id = 1 AND name = N'Centro Educativo';
END;

IF COL_LENGTH('dbo.attendance', 'schoolDate') IS NOT NULL
   AND COL_LENGTH('dbo.attendance', 'workDate') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_employee_date' AND object_id = OBJECT_ID('dbo.attendance'))
        DROP INDEX IX_attendance_employee_date ON dbo.attendance;

    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_schoolDate_covering' AND object_id = OBJECT_ID('dbo.attendance'))
        DROP INDEX IX_attendance_schoolDate_covering ON dbo.attendance;

    EXEC sys.sp_rename 'dbo.attendance.schoolDate', 'workDate', 'COLUMN';
END;

IF COL_LENGTH('dbo.attendance', 'workDate') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_employee_workdate' AND object_id = OBJECT_ID('dbo.attendance'))
    CREATE INDEX IX_attendance_employee_workdate
        ON dbo.attendance (employeeId, workDate, createdAt DESC);

IF COL_LENGTH('dbo.attendance', 'workDate') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_attendance_workDate_covering' AND object_id = OBJECT_ID('dbo.attendance'))
    CREATE NONCLUSTERED INDEX IX_attendance_workDate_covering
        ON dbo.attendance (workDate, employeeId)
        INCLUDE (direction, trafficLight, deviationMinutes, mode, createdAt);
