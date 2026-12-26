-- Las aplicaciones se conectan con un login de mínimo privilegio, nunca con "sa".
-- $(APP_DB_PASSWORD) lo reemplaza sqlcmd con la variable que recibe init.sh.
USE master;
GO
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'logiflow_app')
    CREATE LOGIN logiflow_app WITH PASSWORD = '$(APP_DB_PASSWORD)', CHECK_POLICY = ON;
ELSE
    ALTER LOGIN logiflow_app WITH PASSWORD = '$(APP_DB_PASSWORD)';
GO
USE LogiFlow;
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'logiflow_app')
    CREATE USER logiflow_app FOR LOGIN logiflow_app;
ALTER ROLE db_datareader ADD MEMBER logiflow_app;
ALTER ROLE db_datawriter ADD MEMBER logiflow_app;
GRANT EXECUTE ON SCHEMA::dbo TO logiflow_app;
GRANT UPDATE ON OBJECT::dbo.seq_tracking TO logiflow_app;   -- necesario para NEXT VALUE FOR
GO
