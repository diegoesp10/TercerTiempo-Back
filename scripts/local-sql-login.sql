-- Login SQL para que la API en Docker (Linux, sin autenticación de Windows) use el SQL Server local del equipo
-- (Start-Docker.ps1 -Database Local). Ejecutar en SSMS conectado al servidor local, cambiando la contraseña.
-- Antes, en el servidor:
--   1. Propiedades del servidor > Seguridad > «Modo de autenticación de SQL Server y Windows», y reiniciar el servicio.
--   2. SQL Server Configuration Manager > Protocolos de MSSQLSERVER > TCP/IP habilitado (puerto 1433), y reiniciar.
-- La misma contraseña va en .env.development: TT_LOCAL_SQL_PASSWORD.
USE [master];
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'atilen_app')
    CREATE LOGIN [atilen_app] WITH PASSWORD = N'CAMBIA-ESTA-CONTRASEÑA', CHECK_POLICY = ON, DEFAULT_DATABASE = [Atilen];
GO
USE [Atilen];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'atilen_app')
    CREATE USER [atilen_app] FOR LOGIN [atilen_app];
-- db_owner: la API aplica las migraciones al arrancar (crea y cambia tablas).
ALTER ROLE [db_owner] ADD MEMBER [atilen_app];
GO
-- La base de datos reales, que comparten todos los entornos: la crea la API al arrancar por primera vez (con un login que
-- pueda crear bases, como el de Windows de Visual Studio); después los contenedores entran con este mismo usuario.
IF DB_ID(N'atilen_DatosReales') IS NOT NULL
BEGIN
    EXEC (N'USE [atilen_DatosReales];
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N''atilen_app'')
            CREATE USER [atilen_app] FOR LOGIN [atilen_app];
        ALTER ROLE [db_owner] ADD MEMBER [atilen_app];');
END
GO
