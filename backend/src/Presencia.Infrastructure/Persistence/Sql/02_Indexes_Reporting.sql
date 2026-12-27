-- ============================================================================
-- Presencia · Índice de cobertura para reportes por rango de fechas
-- Evita Key Lookups en dbo.usp_Reports_AttendanceSummaryByEmployee
-- y dbo.usp_Reports_DailyPunctualityTrend.
-- ============================================================================

IF COL_LENGTH('dbo.attendance', 'workDate') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE name = 'IX_attendance_workDate_covering' AND object_id = OBJECT_ID('dbo.attendance')
   )
CREATE NONCLUSTERED INDEX IX_attendance_workDate_covering
    ON dbo.attendance (workDate, employeeId)
    INCLUDE (direction, trafficLight, deviationMinutes, mode, createdAt);
