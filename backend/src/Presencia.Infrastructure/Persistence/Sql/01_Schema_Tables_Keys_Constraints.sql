-- ============================================================================
-- Presencia · Esquema base de SQL Server (idempotente)
-- Fuente única de verdad ejecutada por EF Core (BaselineSchema)
-- Incluye: tablas, PKs, FKs, UNIQUE, CHECK, índices, SEQUENCE y TRIGGER.
-- Sin contraseñas ni datos personales: seguro para control de versiones.
-- ============================================================================

IF OBJECT_ID('dbo.admin_users', 'U') IS NULL
CREATE TABLE dbo.admin_users (
    id           uniqueidentifier NOT NULL DEFAULT NEWID() PRIMARY KEY,
    createdAt    datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),
    email        nvarchar(254)    NOT NULL UNIQUE,
    passwordHash nvarchar(256)    NOT NULL,
    active       bit              NOT NULL DEFAULT 1,
    tokenVersion int              NOT NULL DEFAULT 0
);

IF OBJECT_ID('dbo.organization_config', 'U') IS NULL AND OBJECT_ID('dbo.school_config', 'U') IS NULL
CREATE TABLE dbo.organization_config (
    id       int           NOT NULL PRIMARY KEY CHECK (id = 1),
    name     nvarchar(120) NOT NULL,
    timeZone nvarchar(80)  NOT NULL
);

IF OBJECT_ID('dbo.employees', 'U') IS NULL
CREATE TABLE dbo.employees (
    id               uniqueidentifier NOT NULL DEFAULT NEWID() PRIMARY KEY,
    createdAt        datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),
    code             nvarchar(40)     NOT NULL UNIQUE,
    fullName         nvarchar(120)    NOT NULL,
    position         nvarchar(100)    NOT NULL DEFAULT '',
    active           bit              NOT NULL DEFAULT 1,
    consentSignature nvarchar(200)    NULL,
    consentSignedAt  datetime2        NULL,
    consentVersion   nvarchar(20)     NULL,
    scheduledExit    nvarchar(5)      NULL CONSTRAINT CK_employee_exit CHECK (scheduledExit IN ('12:45', '13:00')),
    encryptedPhoto   nvarchar(MAX)    NULL,
    hasPhoto         bit              NOT NULL CONSTRAINT DF_employee_photo DEFAULT 0
);

IF COL_LENGTH('dbo.employees', 'scheduledExit') IS NULL
    ALTER TABLE dbo.employees
        ADD scheduledExit nvarchar(5) NULL CONSTRAINT CK_employee_exit CHECK (scheduledExit IN ('12:45', '13:00'));

IF COL_LENGTH('dbo.employees', 'encryptedPhoto') IS NULL
    ALTER TABLE dbo.employees
        ADD encryptedPhoto nvarchar(MAX) NULL,
            hasPhoto bit NOT NULL CONSTRAINT DF_employee_photo DEFAULT 0;

IF OBJECT_ID('dbo.biometrics', 'U') IS NULL
CREATE TABLE dbo.biometrics (
    id           uniqueidentifier NOT NULL DEFAULT NEWID() PRIMARY KEY,
    createdAt    datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),
    employeeId   uniqueidentifier NOT NULL UNIQUE REFERENCES dbo.employees(id) ON DELETE CASCADE,
    encryptedFmd nvarchar(MAX)    NOT NULL,
    format       nvarchar(40)     NOT NULL,
    mode         nvarchar(16)     NOT NULL CHECK (mode IN ('hardware', 'simulation'))
);

IF OBJECT_ID('dbo.attendance', 'U') IS NULL
CREATE TABLE dbo.attendance (
    id               uniqueidentifier NOT NULL DEFAULT NEWID() PRIMARY KEY,
    createdAt        datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),
    sequence         bigint IDENTITY(1,1) NOT NULL,
    employeeId       uniqueidentifier NOT NULL REFERENCES dbo.employees(id),
    captureId        uniqueidentifier NOT NULL UNIQUE,
    deviceId         nvarchar(64)     NOT NULL,
    capturedAt       datetime2        NOT NULL,
    workDate         date             NOT NULL,
    direction        nvarchar(3)      NOT NULL CHECK (direction IN ('IN', 'OUT')),
    mode             nvarchar(16)     NOT NULL CHECK (mode IN ('hardware', 'simulation')),
    trafficLight     nvarchar(16)     NULL,
    scheduledExit    nvarchar(5)      NULL,
    deviationMinutes int              NULL
);

IF COL_LENGTH('dbo.attendance', 'sequence') IS NULL
    ALTER TABLE dbo.attendance ADD sequence bigint IDENTITY(1,1) NOT NULL;

IF COL_LENGTH('dbo.attendance', 'trafficLight') IS NULL
    ALTER TABLE dbo.attendance
        ADD trafficLight nvarchar(16) NULL,
            scheduledExit nvarchar(5) NULL,
            deviationMinutes int NULL;

IF COL_LENGTH('dbo.attendance', 'workDate') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE name = 'IX_attendance_employee_workdate' AND object_id = OBJECT_ID('dbo.attendance')
   )
    CREATE INDEX IX_attendance_employee_workdate
        ON dbo.attendance (employeeId, workDate, createdAt DESC);

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_attendance_sequence' AND object_id = OBJECT_ID('dbo.attendance')
)
    CREATE UNIQUE INDEX UX_attendance_sequence
        ON dbo.attendance (sequence);

IF OBJECT_ID('dbo.enrollment_tickets', 'U') IS NULL
CREATE TABLE dbo.enrollment_tickets (
    id           uniqueidentifier NOT NULL DEFAULT NEWID() PRIMARY KEY,
    createdAt    datetime2        NOT NULL DEFAULT SYSUTCDATETIME(),
    employeeId   uniqueidentifier NOT NULL REFERENCES dbo.employees(id) ON DELETE CASCADE,
    tokenHash    nvarchar(64)     NOT NULL UNIQUE,
    adminId      uniqueidentifier NOT NULL REFERENCES dbo.admin_users(id),
    adminVersion int              NOT NULL,
    expiresAt    datetime2        NOT NULL,
    usedAt       datetime2        NULL
);

-- Secuencia atómica para generar códigos EMP-000001 únicos sin condiciones de carrera.
IF OBJECT_ID('dbo.employee_code_sequence', 'SO') IS NULL
BEGIN
    DECLARE @start bigint = (
        SELECT COALESCE(MAX(TRY_CONVERT(bigint, SUBSTRING(code, 5, 36))), 0) + 1
        FROM dbo.employees
        WHERE code LIKE 'EMP-%'
    );
    IF @start < 1 SET @start = 1;
    DECLARE @ddl nvarchar(250) = N'CREATE SEQUENCE dbo.employee_code_sequence AS bigint START WITH '
        + CONVERT(nvarchar(20), @start) + N' INCREMENT BY 1 NO CYCLE';
    EXEC sys.sp_executesql @ddl;
END;

-- Trigger que garantiza la inmutabilidad del código de empleado incluso fuera de la API.
IF OBJECT_ID('dbo.TR_employees_code_immutable', 'TR') IS NULL
BEGIN
    EXEC sys.sp_executesql N'
        CREATE TRIGGER dbo.TR_employees_code_immutable ON dbo.employees AFTER UPDATE AS
        BEGIN
            SET NOCOUNT ON;
            IF UPDATE(code) AND EXISTS (
                SELECT 1
                FROM inserted i
                JOIN deleted d ON i.id = d.id
                WHERE CONVERT(varbinary(max), i.code) <> CONVERT(varbinary(max), d.code)
            )
                THROW 51001, ''El codigo de empleado no se puede modificar'', 1;
        END';
END;
