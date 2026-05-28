-- ============================================================
-- FBR Invoicing — SQL Server setup (run in SSMS)
-- ============================================================
-- 1) Open SQL Server Management Studio (SSMS)
-- 2) Connect to your server (e.g. localhost, or (localdb)\mssqllocaldb)
-- 3) Run this script to create the database
-- 4) Update appsettings.json connection string if needed
-- 5) Run the app once — tables are created automatically (EF migrations)
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.databases WHERE name = N'FbrInvoicing')
BEGIN
    CREATE DATABASE FbrInvoicing;
END
GO

USE FbrInvoicing;
GO

-- Tables are created by the app on first run (dotnet run / F5).
-- To apply migrations manually from project folder:
--   dotnet ef database update

PRINT 'Database FbrInvoicing is ready. Start the app to create tables.';
