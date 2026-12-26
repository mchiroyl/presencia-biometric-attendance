-- ============================================================================
-- Presencia · Tendencia diaria de asistencia y puntualidad por fecha escolar
-- ============================================================================

CREATE OR ALTER PROCEDURE dbo.usp_Reports_DailyPunctualityTrend
    @FromDate date,
    @ToDate   date
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        a.schoolDate,
        COUNT(DISTINCT a.employeeId) AS presentEmployees,
        COUNT(a.id) AS totalMarks,
        SUM(CASE WHEN a.direction = 'IN' THEN 1 ELSE 0 END) AS entries,
        SUM(CASE WHEN a.direction = 'OUT' THEN 1 ELSE 0 END) AS exits,
        SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'green' THEN 1 ELSE 0 END) AS onTimeCount,
        SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'yellow' THEN 1 ELSE 0 END) AS lateCount,
        SUM(CASE WHEN a.direction = 'IN' AND a.trafficLight = 'red' THEN 1 ELSE 0 END) AS veryLateCount,
        SUM(CASE WHEN a.direction = 'OUT' AND a.trafficLight = 'yellow' THEN 1 ELSE 0 END) AS earlyExitCount
    FROM dbo.attendance a
    WHERE a.schoolDate BETWEEN @FromDate AND @ToDate
    GROUP BY a.schoolDate
    ORDER BY a.schoolDate DESC;
END
