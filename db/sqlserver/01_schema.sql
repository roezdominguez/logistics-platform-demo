-- Esquema de negocio (SQL Server). Idempotente.
IF DB_ID('LogiFlow') IS NULL CREATE DATABASE LogiFlow;
GO
USE LogiFlow;
GO

IF OBJECT_ID('dbo.users') IS NULL
CREATE TABLE dbo.users (
    Id           int IDENTITY(1,1) PRIMARY KEY,
    Username     nvarchar(50)  NOT NULL CONSTRAINT UQ_users_username UNIQUE,
    DisplayName  nvarchar(100) NOT NULL,
    PasswordHash nvarchar(200) NOT NULL,          -- PBKDF2-SHA256$iteraciones$sal$hash
    Role         nvarchar(30)  NOT NULL,
    Warehouse    nvarchar(30)  NULL,              -- NULL = acceso a todos los depósitos
    IsActive     bit           NOT NULL CONSTRAINT DF_users_active DEFAULT 1
);

IF OBJECT_ID('dbo.user_permissions') IS NULL
CREATE TABLE dbo.user_permissions (
    UserId     int          NOT NULL CONSTRAINT FK_user_permissions_user REFERENCES dbo.users(Id),
    Permission nvarchar(50) NOT NULL,
    CONSTRAINT PK_user_permissions PRIMARY KEY (UserId, Permission)
);

IF OBJECT_ID('dbo.seq_tracking') IS NULL
    CREATE SEQUENCE dbo.seq_tracking AS int START WITH 1 INCREMENT BY 1;

IF OBJECT_ID('dbo.shipments') IS NULL
CREATE TABLE dbo.shipments (
    Id           bigint IDENTITY(1,1) PRIMARY KEY,
    TrackingCode nvarchar(20)  NOT NULL CONSTRAINT UQ_shipments_tracking UNIQUE,
    ExternalRef  nvarchar(40)  NOT NULL CONSTRAINT UQ_shipments_external UNIQUE,
    Customer     nvarchar(100) NOT NULL,
    City         nvarchar(60)  NOT NULL,
    Carrier      nvarchar(40)  NOT NULL,
    Warehouse    nvarchar(30)  NOT NULL,
    Packages     int           NOT NULL,
    Status       nvarchar(20)  NOT NULL,          -- CREATED, PICKED, IN_TRANSIT, DELIVERED, FAILED
    PromisedDate date          NOT NULL,
    CreatedAt    datetime2(3)  NOT NULL CONSTRAINT DF_shipments_created DEFAULT SYSUTCDATETIME(),
    UpdatedAt    datetime2(3)  NOT NULL CONSTRAINT DF_shipments_updated DEFAULT SYSUTCDATETIME()
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_shipments_warehouse_status')
    CREATE INDEX IX_shipments_warehouse_status ON dbo.shipments(Warehouse, Status) INCLUDE (PromisedDate);

IF OBJECT_ID('dbo.shipment_events') IS NULL
CREATE TABLE dbo.shipment_events (
    Id         bigint IDENTITY(1,1) PRIMARY KEY,
    ShipmentId bigint        NOT NULL CONSTRAINT FK_events_shipment REFERENCES dbo.shipments(Id),
    Status     nvarchar(20)  NOT NULL,
    Note       nvarchar(200) NULL,
    Source     nvarchar(40)  NOT NULL,
    CreatedAt  datetime2(3)  NOT NULL CONSTRAINT DF_events_created DEFAULT SYSUTCDATETIME()
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_shipment_events_shipment')
    CREATE INDEX IX_shipment_events_shipment ON dbo.shipment_events(ShipmentId, Id);

IF OBJECT_ID('dbo.sync_runs') IS NULL
CREATE TABLE dbo.sync_runs (
    Id         bigint IDENTITY(1,1) PRIMARY KEY,
    [Trigger]  nvarchar(20)   NOT NULL,           -- scheduled | manual
    StartedAt  datetime2(3)   NOT NULL,
    FinishedAt datetime2(3)   NULL,
    Updated    int            NOT NULL CONSTRAINT DF_sync_updated DEFAULT 0,
    Created    int            NOT NULL CONSTRAINT DF_sync_created DEFAULT 0,
    Error      nvarchar(1000) NULL
);

-- Cola de trabajos que se reparten las réplicas de la API mediante claims con lease.
IF OBJECT_ID('dbo.jobs') IS NULL
CREATE TABLE dbo.jobs (
    Id             bigint IDENTITY(1,1) PRIMARY KEY,
    Type           nvarchar(50)     NOT NULL,
    Payload        nvarchar(max)    NOT NULL,
    Status         nvarchar(20)     NOT NULL CONSTRAINT DF_jobs_status DEFAULT 'PENDING',  -- PENDING, PROCESSING, COMPLETED, ERROR
    Attempts       int              NOT NULL CONSTRAINT DF_jobs_attempts DEFAULT 0,
    MaxAttempts    int              NOT NULL CONSTRAINT DF_jobs_max DEFAULT 3,
    AvailableAt    datetime2(3)     NOT NULL CONSTRAINT DF_jobs_available DEFAULT SYSUTCDATETIME(),
    IdempotencyKey nvarchar(100)    NULL,
    WorkerId       nvarchar(120)    NULL,         -- quién lo tiene tomado ahora
    ClaimToken     uniqueidentifier NULL,         -- token de fencing del claim vigente
    LeaseUntil     datetime2(3)     NULL,
    HeartbeatAt    datetime2(3)     NULL,
    StartedAt      datetime2(3)     NULL,
    CompletedAt    datetime2(3)     NULL,
    ProcessedBy    nvarchar(120)    NULL,         -- quién lo terminó (se conserva para métricas)
    Result         nvarchar(400)    NULL,
    ErrorMessage   nvarchar(2000)   NULL,
    CreatedAt      datetime2(3)     NOT NULL CONSTRAINT DF_jobs_created DEFAULT SYSUTCDATETIME()
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_jobs_claim')
    CREATE INDEX IX_jobs_claim ON dbo.jobs(Status, AvailableAt, Id) INCLUDE (LeaseUntil, Attempts, MaxAttempts);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_jobs_idempotency')
    CREATE UNIQUE INDEX UX_jobs_idempotency ON dbo.jobs(IdempotencyKey) WHERE IdempotencyKey IS NOT NULL;
GO
