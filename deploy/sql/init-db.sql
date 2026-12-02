-- Run by the db-init service on every `docker compose up` (idempotent). Signs in as sa.
-- Creates the app's login, or resets its password to APP_DB_PASSWORD from .env (sqlcmd reads the
-- variable from the environment). The login is in dbcreator so EF can create the database and the
-- nightly demo reset can drop and recreate it (D53); the database it creates is owned by it (dbo).
SET NOCOUNT ON;

IF SUSER_ID(N'carrental_app') IS NULL
    CREATE LOGIN [carrental_app] WITH PASSWORD = N'$(APP_DB_PASSWORD)', DEFAULT_DATABASE = [master], CHECK_POLICY = ON;
ELSE
    ALTER LOGIN [carrental_app] WITH PASSWORD = N'$(APP_DB_PASSWORD)';

IF IS_SRVROLEMEMBER(N'dbcreator', N'carrental_app') = 0
    ALTER SERVER ROLE [dbcreator] ADD MEMBER [carrental_app];

-- A database restored by sa (restore.sh) is owned by sa: hand it back to the app login.
IF DB_ID(N'CarRental') IS NOT NULL
   AND (SELECT owner_sid FROM sys.databases WHERE name = N'CarRental') <> SUSER_SID(N'carrental_app')
    ALTER AUTHORIZATION ON DATABASE::[CarRental] TO [carrental_app];

PRINT 'carrental_app login ready';
