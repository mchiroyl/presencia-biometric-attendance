-- ============================================================================
-- Presencia · Reporte consolidado de asistencia y puntualidad por empleado
-- Aprovecha IX_attendance_schoolDate_covering para agregaciones eficientes.
-- ============================================================================

CREATE OR ALTER PROCEDURE dbo.usp_Reports_AttendanceSummaryByEmployee
    @FromDate   date,
    @ToDate     date,
    @EmployeeId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        e.id AS employeeId,
        e.code,
        e.fullName,
        e.position,
        e.scheduledExit,
        COUNT(a.id) AS totalMarks,
        COALESCE(SUM(CASE WHEN a.direction = 'IN' THEN 1 ELSE 0 END), 0) AS entries,
        COALESCE(SUM(CASE WHEN a.direction = 'OUT' THEN 1 ELSE 0 END), 0) AS exits,
        COALESCE(SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'green' THEN 1 ELSE 0 END), 0) AS onTimeCount,
        COALESCE(SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'yellow' THEN 1 ELSE 0 END), 0) AS lateCount,
        COALESCE(SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'red' THEN 1 ELSE 0 END), 0) AS veryLateCount,
        COALESCE(SUM(CASE WHEN a.direction = 'OUT' AND a.trafficLight = 'yellow' THEN 1 ELSE 0 END), 0) AS earlyExitCount,
        COALESCE(SUM(CASE WHEN a.deviationMinutes IS NOT NULL THEN a.deviationMinutes ELSE 0 END), 0) AS totalDeviationMinutes,
        CAST(COALESCE(AVG(CASE WHEN a.deviationMinutes IS NOT NULL THEN CAST(a.deviationMinutes AS decimal(10, 2)) END), 0) AS decimal(10, 2)) AS averageDeviationMinutes
    FROM dbo.employees e
    LEFT JOIN dbo.attendance a
        ON a.employeeId = e.id
        AND a.schoolDate BETWEEN @FromDate AND @ToDate
    WHERE (@EmployeeId IS NULL OR e.id = @EmployeeId)
      AND (e.active = 1 OR a.id IS NOT NULL)
    GROUP BY e.id, e.code, e.fullName, e.position, e.scheduledExit
    ORDER BY e.fullName ASC;
END
