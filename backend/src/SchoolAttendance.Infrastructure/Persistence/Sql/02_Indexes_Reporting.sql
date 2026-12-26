-- ============================================================================
-- Presencia · Índice de cobertura para reportes por rango de fechas
-- Evita Key Lookups en dbo.usp_Reports_AttendanceSummaryByEmployee
-- y dbo.usp_Reports_DailyPunctualityTrend.
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_attendance_schoolDate_covering' AND object_id = OBJECT_ID('dbo.attendance')
)
CREATE NONCLUSTERED INDEX IX_attendance_schoolDate_covering
    ON dbo.attendance (schoolDate, employeeId)
    INCLUDE (direction, trafficLight, deviationMinutes, mode, createdAt);
