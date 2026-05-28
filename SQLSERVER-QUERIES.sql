-- ============================================================
-- FBR Invoicing — SQL Server queries (SSMS)
-- Database: FbrInvoicing
-- ============================================================

USE FbrInvoicing;
GO

-- All tables
SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME;

-- Users
SELECT Username, Password, Role FROM Logins;

-- Profiles
SELECT Username, BusinessName, NTN, Province, LEFT(FbrApiToken, 8) AS TokenPreview FROM BusinessProfiles;

-- Invoices
SELECT InvoiceRefNo, Username, InvoiceType, Date, BusinessName, Status, GrandTotal, IRN
FROM Invoices
ORDER BY Date DESC;

-- One user's sales
SELECT * FROM Invoices WHERE Username = N'dawood@gmail.com' AND InvoiceType = N'Sale';

-- Line items
SELECT * FROM InvoiceItems WHERE InvoiceRefNo = N'SI-DAWOOD-2001';

-- Debit notes
SELECT * FROM DebitNotes;

-- Error codes
SELECT * FROM ErrorCodes;

-- Make Admin
-- UPDATE Logins SET Role = N'Admin' WHERE Username = N'newadmin@gmail.com';

-- Change password
-- UPDATE Logins SET Password = N'newpass123' WHERE Username = N'admin@fbr.com';

-- Delete user (order matters)
-- DELETE FROM InvoiceItems WHERE InvoiceRefNo IN (SELECT InvoiceRefNo FROM Invoices WHERE Username = N'old@gmail.com');
-- DELETE FROM DebitNotes WHERE OriginalInvoiceRefNo IN (SELECT InvoiceRefNo FROM Invoices WHERE Username = N'old@gmail.com' AND InvoiceType = N'Sale');
-- DELETE FROM Invoices WHERE Username = N'old@gmail.com';
-- DELETE FROM BusinessProfiles WHERE Username = N'old@gmail.com';
-- DELETE FROM Logins WHERE Username = N'old@gmail.com';
