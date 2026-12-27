-- ============================================================================
-- Presencia · Registro transaccional e idempotente de marcajes biométricos
-- Control de concurrencia: SERIALIZABLE + UPDLOCK/ROWLOCK/HOLDLOCK.
-- Códigos de error de negocio:
--   51010 = Empleado inactivo o consentimiento revocado (403)
--   51011 = No existe huella registrada para este modo (403)
--   51012 = Identificador de captura reutilizado (409)
--   51013 = Intervalo mínimo entre marcajes no cumplido (409)
-- ============================================================================

CREATE OR ALTER PROCEDURE dbo.usp_Attendance_RegisterMark
    @EmployeeId         uniqueidentifier,
    @CaptureId          uniqueidentifier,
    @DeviceId           nvarchar(64),
    @CapturedAt         datetime2,
    @Mode               nvarchar(16),
    @MinIntervalSeconds int,
    @WorkDate           date,
    @TrafficLightIn     nvarchar(16) = NULL,
    @DeviationIn        int = NULL,
    @TrafficLightOut    nvarchar(16) = NULL,
    @DeviationOut       int = NULL,
    @ServerNowUtc       datetime2
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @OwnsTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;

    BEGIN TRY
        IF @OwnsTransaction = 1
        BEGIN
            SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
            BEGIN TRANSACTION;
        END

        DECLARE @Active bit;
        DECLARE @ConsentSignedAt datetime2;
        DECLARE @ScheduledExit nvarchar(5);
        DECLARE @EmployeeName nvarchar(120);

        -- UPDLOCK serializa incluso cuando el empleado todavía no tiene marcajes hoy.
        SELECT
            @Active = e.active,
            @ConsentSignedAt = e.consentSignedAt,
            @ScheduledExit = e.scheduledExit,
            @EmployeeName = e.fullName
        FROM dbo.employees e WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
        WHERE e.id = @EmployeeId;

        IF @Active IS NULL OR @Active = 0 OR @ConsentSignedAt IS NULL
            THROW 51010, 'Empleado inactivo o consentimiento revocado', 1;

        IF NOT EXISTS (
            SELECT 1 FROM dbo.biometrics b
            WHERE b.employeeId = @EmployeeId AND b.mode = @Mode
        )
            THROW 51011, 'No existe huella registrada para este modo', 1;

        -- Idempotencia por captureId: un reintento válido devuelve el mismo registro sin duplicar.
        IF EXISTS (SELECT 1 FROM dbo.attendance a WHERE a.captureId = @CaptureId)
        BEGIN
            DECLARE @ExistingEmployeeId uniqueidentifier;
            DECLARE @ExistingDeviceId nvarchar(64);

            SELECT @ExistingEmployeeId = a.employeeId, @ExistingDeviceId = a.deviceId
            FROM dbo.attendance a
            WHERE a.captureId = @CaptureId;

            IF @ExistingEmployeeId <> @EmployeeId OR @ExistingDeviceId <> @DeviceId
                THROW 51012, 'Identificador de captura reutilizado', 1;

            IF @OwnsTransaction = 1 COMMIT TRANSACTION;

            SELECT
                a.id, a.createdAt, a.sequence, a.employeeId, a.captureId, a.deviceId,
                a.capturedAt, a.workDate, a.direction, a.mode,
                a.trafficLight, a.scheduledExit, a.deviationMinutes,
                @EmployeeName AS employeeName,
                CAST(1 AS bit) AS isDuplicate
            FROM dbo.attendance a
            WHERE a.captureId = @CaptureId;
            RETURN;
        END

        -- Participa en el mismo bloqueo lógico de organization_config que UpdateOrganization.
        DECLARE @OrgId int;
        SELECT @OrgId = o.id FROM dbo.organization_config o WITH (HOLDLOCK) WHERE o.id = 1;

        DECLARE @LastDirection nvarchar(3);
        DECLARE @LastCreatedAt datetime2;

        SELECT TOP (1)
            @LastDirection = a.direction,
            @LastCreatedAt = a.createdAt
        FROM dbo.attendance a
        WHERE a.employeeId = @EmployeeId AND a.workDate = @WorkDate
        ORDER BY a.sequence DESC;

        IF @LastCreatedAt IS NOT NULL
           AND DATEDIFF_BIG(MILLISECOND, @LastCreatedAt, @ServerNowUtc) < CAST(@MinIntervalSeconds AS bigint) * 1000
            THROW 51013, 'Espere antes de volver a marcar', 1;

        DECLARE @Direction nvarchar(3) = CASE WHEN @LastDirection = 'IN' THEN 'OUT' ELSE 'IN' END;
        DECLARE @TrafficLight nvarchar(16) = CASE WHEN @Direction = 'IN' THEN @TrafficLightIn ELSE @TrafficLightOut END;
        DECLARE @DeviationMinutes int = CASE WHEN @Direction = 'IN' THEN @DeviationIn ELSE @DeviationOut END;
        DECLARE @NewId uniqueidentifier = NEWID();

        INSERT INTO dbo.attendance (
            id, createdAt, employeeId, captureId, deviceId, capturedAt,
            workDate, direction, mode, trafficLight, scheduledExit, deviationMinutes
        )
        VALUES (
            @NewId, @ServerNowUtc, @EmployeeId, @CaptureId, @DeviceId, @CapturedAt,
            @WorkDate, @Direction, @Mode, @TrafficLight, @ScheduledExit, @DeviationMinutes
        );

        IF @OwnsTransaction = 1 COMMIT TRANSACTION;

        SELECT
            a.id, a.createdAt, a.sequence, a.employeeId, a.captureId, a.deviceId,
            a.capturedAt, a.workDate, a.direction, a.mode,
            a.trafficLight, a.scheduledExit, a.deviationMinutes,
            @EmployeeName AS employeeName,
            CAST(0 AS bit) AS isDuplicate
        FROM dbo.attendance a
        WHERE a.id = @NewId;
    END TRY
    BEGIN CATCH
        IF @OwnsTransaction = 1 AND @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
