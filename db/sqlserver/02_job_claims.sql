-- Reparto de trabajos entre varias instancias de la API.
--
-- Problema: con "SELECT ... WHERE Status='PENDING'" seguido de "UPDATE ... SET Status='PROCESSING'"
-- dos instancias pueden leer la misma fila antes de que una la marque, y el trabajo se ejecuta dos veces.
--
-- Solución:
--   * Claim atómico: UPDATE sobre un CTE con UPDLOCK + READPAST. Cada instancia salta las filas
--     que otra está tomando, en vez de esperarlas o duplicarlas.
--   * Lease: el claim vence. Si una instancia muere, otra recupera el trabajo cuando pasa LeaseUntil.
--   * Heartbeat: los trabajos largos renuevan el lease mientras corren.
--   * Fencing: cada claim genera un ClaimToken. Heartbeat y finalización exigen ese token, así que
--     una instancia que perdió el lease no puede pisar el resultado de la que lo recuperó.
--   * Reintentos con backoff exponencial e idempotencia en el alta.
USE LogiFlow;
GO

CREATE OR ALTER PROCEDURE dbo.usp_EnqueueJob
    @Type           nvarchar(50),
    @Payload        nvarchar(max),
    @IdempotencyKey nvarchar(100) = NULL,
    @MaxAttempts    int = 3
AS
BEGIN
    SET NOCOUNT ON;

    IF @IdempotencyKey IS NOT NULL
    BEGIN
        DECLARE @existing bigint = (SELECT Id FROM dbo.jobs WHERE IdempotencyKey = @IdempotencyKey);
        IF @existing IS NOT NULL
        BEGIN
            SELECT @existing AS Id, CAST(0 AS bit) AS Created;
            RETURN;
        END
    END

    BEGIN TRY
        INSERT dbo.jobs (Type, Payload, IdempotencyKey, MaxAttempts)
        VALUES (@Type, @Payload, @IdempotencyKey, @MaxAttempts);
        SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id, CAST(1 AS bit) AS Created;
    END TRY
    BEGIN CATCH
        -- Dos solicitudes con la misma clave al mismo tiempo: gana una, la otra recibe el Id existente.
        IF ERROR_NUMBER() IN (2601, 2627)
            SELECT Id, CAST(0 AS bit) AS Created FROM dbo.jobs WHERE IdempotencyKey = @IdempotencyKey;
        ELSE
            THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_ClaimJob
    @WorkerId     nvarchar(120),
    @LeaseSeconds int = 30
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @LeaseSeconds < 5 OR @LeaseSeconds > 3600
        THROW 50001, 'LeaseSeconds fuera de rango (5-3600).', 1;

    DECLARE @now datetime2(3) = SYSUTCDATETIME();

    -- Trabajos abandonados que ya agotaron los intentos: se cierran como ERROR en vez de reintentarse.
    UPDATE dbo.jobs
       SET Status = 'ERROR', CompletedAt = @now, ProcessedBy = WorkerId,
           ErrorMessage = 'Lease vencido sin intentos disponibles',
           WorkerId = NULL, ClaimToken = NULL, LeaseUntil = NULL, HeartbeatAt = NULL
     WHERE Status = 'PROCESSING' AND LeaseUntil < @now AND Attempts >= MaxAttempts;

    WITH candidate AS (
        SELECT TOP (1) *
          FROM dbo.jobs WITH (UPDLOCK, READPAST, ROWLOCK)
         WHERE Attempts < MaxAttempts
           AND (   (Status = 'PENDING'    AND AvailableAt <= @now)
                OR (Status = 'PROCESSING' AND LeaseUntil  <  @now))   -- recuperación de instancias caídas
         ORDER BY AvailableAt, Id
    )
    UPDATE candidate
       SET Status      = 'PROCESSING',
           WorkerId    = @WorkerId,
           ClaimToken  = NEWID(),
           LeaseUntil  = DATEADD(second, @LeaseSeconds, @now),
           HeartbeatAt = @now,
           StartedAt   = @now,
           Attempts    = Attempts + 1
    OUTPUT inserted.Id, inserted.Type, inserted.Payload, inserted.ClaimToken, inserted.Attempts, inserted.MaxAttempts;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_HeartbeatJob
    @Id           bigint,
    @Token        uniqueidentifier,
    @LeaseSeconds int = 30
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @now datetime2(3) = SYSUTCDATETIME();

    UPDATE dbo.jobs
       SET LeaseUntil = DATEADD(second, @LeaseSeconds, @now), HeartbeatAt = @now
     WHERE Id = @Id AND ClaimToken = @Token AND Status = 'PROCESSING' AND LeaseUntil > @now;

    SELECT @@ROWCOUNT AS Updated;   -- 0 = se perdió el lease: el worker debe abandonar el trabajo
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_FinishJob
    @Id      bigint,
    @Token   uniqueidentifier,
    @Success bit,
    @Result  nvarchar(400)  = NULL,
    @Error   nvarchar(2000) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @now datetime2(3) = SYSUTCDATETIME();

    -- En SQL Server todas las expresiones del SET leen los valores previos a la actualización.
    UPDATE dbo.jobs
       SET Status       = CASE WHEN @Success = 1 THEN 'COMPLETED'
                               WHEN Attempts >= MaxAttempts THEN 'ERROR'
                               ELSE 'PENDING' END,
           AvailableAt  = CASE WHEN @Success = 0 AND Attempts < MaxAttempts
                               THEN DATEADD(second, 5 * POWER(2, Attempts - 1), @now)   -- 5s, 10s, 20s...
                               ELSE AvailableAt END,
           CompletedAt  = CASE WHEN @Success = 1 OR Attempts >= MaxAttempts THEN @now ELSE NULL END,
           ProcessedBy  = CASE WHEN @Success = 1 OR Attempts >= MaxAttempts THEN WorkerId ELSE ProcessedBy END,
           Result       = @Result,
           ErrorMessage = CASE WHEN @Success = 1 THEN NULL ELSE @Error END,
           WorkerId = NULL, ClaimToken = NULL, LeaseUntil = NULL, HeartbeatAt = NULL
     WHERE Id = @Id AND ClaimToken = @Token AND Status = 'PROCESSING';

    SELECT @@ROWCOUNT AS Updated;   -- 0 = otra instancia ya recuperó el trabajo; este resultado se descarta
END
GO
