-- Datos sintéticos para la demo. Solo se cargan si la base está vacía.
USE LogiFlow;
GO
SET NOCOUNT ON;

IF NOT EXISTS (SELECT 1 FROM dbo.users)
BEGIN
    -- Contraseñas de demo: Admin#2026 / Operador#2026 / Consulta#2026 (hash PBKDF2-SHA256, 100.000 iteraciones)
    INSERT dbo.users (Username, DisplayName, PasswordHash, Role, Warehouse) VALUES
    ('admin',    N'Administración', 'PBKDF2-SHA256$100000$x2ktti8oqe+rJbnsKG/p7A==$WwnfkqN5w8y4rSZ/HcgEwVhpwGY81VUhEyMMEavjvI0=', 'admin',    NULL),
    ('operador', N'Operador Norte', 'PBKDF2-SHA256$100000$hr3TwqvX19Z9A9BEpkp5qg==$XrVr4ycznPQSd22gwrwbpIrD+iV4nDLngbVn1nzeAtw=', 'operator', 'NORTE'),
    ('consulta', N'Consulta Sur',   'PBKDF2-SHA256$100000$NxGX09XAb+Qu/TVOMZVYNQ==$W8ODso4ibCF2MHYWKnf/olnsStcvzes/ORbA3IMXZSc=', 'viewer',   'SUR');

    INSERT dbo.user_permissions (UserId, Permission)
    SELECT u.Id, p.Permission
      FROM dbo.users u
      JOIN (VALUES
            ('admin', 'shipments:read'), ('admin', 'jobs:read'), ('admin', 'jobs:write'), ('admin', 'ai:chat'), ('admin', 'sync:run'),
            ('operador', 'shipments:read'), ('operador', 'jobs:read'), ('operador', 'jobs:write'), ('operador', 'ai:chat'),
            ('consulta', 'shipments:read'), ('consulta', 'jobs:read')
           ) AS p(Username, Permission) ON p.Username = u.Username;
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.shipments)
BEGIN
    DECLARE @cities TABLE (n int IDENTITY(0,1), City nvarchar(60));
    INSERT @cities (City) VALUES (N'Córdoba'), (N'Rosario'), (N'Mendoza'), (N'La Plata'), (N'Mar del Plata'),
                                 (N'Salta'), (N'Neuquén'), (N'Tucumán'), (N'Santa Fe'), (N'Bahía Blanca');
    DECLARE @carriers TABLE (n int IDENTITY(0,1), Carrier nvarchar(40));
    INSERT @carriers (Carrier) VALUES (N'Flota propia'), (N'RutaSur Express'), (N'TransAndes Cargo');
    DECLARE @warehouses TABLE (n int IDENTITY(0,1), Warehouse nvarchar(30));
    INSERT @warehouses (Warehouse) VALUES ('NORTE'), ('SUR'), ('CENTRO');
    DECLARE @statuses TABLE (n int IDENTITY(0,1), Status nvarchar(20));
    INSERT @statuses (Status) VALUES ('CREATED'), ('PICKED'), ('IN_TRANSIT'), ('IN_TRANSIT'), ('DELIVERED'), ('DELIVERED'), ('FAILED');

    DECLARE @i int = 1, @seq int, @r1 int, @r2 int;
    WHILE @i <= 150
    BEGIN
        SELECT @seq = NEXT VALUE FOR dbo.seq_tracking;
        SET @r1 = ABS(CHECKSUM(NEWID()) % 1000000);
        SET @r2 = ABS(CHECKSUM(NEWID()) % 1000000);

        INSERT dbo.shipments (TrackingCode, ExternalRef, Customer, City, Carrier, Warehouse, Packages, Status, PromisedDate, CreatedAt, UpdatedAt)
        SELECT CONCAT('LF-', RIGHT('000000' + CAST(@seq AS varchar(10)), 6)),
               CONCAT('EXT-', CAST(100000 + @seq AS varchar(10))),
               CONCAT(N'Cliente ', RIGHT('0000' + CAST(@r1 % 500 AS varchar(10)), 4)),
               (SELECT City FROM @cities WHERE n = @r1 % 10),
               (SELECT Carrier FROM @carriers WHERE n = @r2 % 3),
               (SELECT Warehouse FROM @warehouses WHERE n = @i % 3),
               1 + @r2 % 5,
               (SELECT Status FROM @statuses WHERE n = @r2 % 7),
               DATEADD(day, (@r1 % 9) - 4, CAST(SYSUTCDATETIME() AS date)),
               DATEADD(hour, -(@r1 % 240), SYSUTCDATETIME()),
               SYSUTCDATETIME();

        INSERT dbo.shipment_events (ShipmentId, Status, Note, Source)
        SELECT Id, Status, N'Alta inicial', 'seed' FROM dbo.shipments WHERE Id = SCOPE_IDENTITY();

        SET @i += 1;
    END
END
GO
