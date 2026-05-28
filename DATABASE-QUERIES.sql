-- ============================================================
-- LEGACY — SQLite only (old setup)
-- ============================================================
-- APP AB SQL SERVER USE KARTI HAI.
-- Nayi queries: SQLSERVER-QUERIES.sql (SSMS)
-- Setup guide: SQLSERVER-DEPLOY.md
-- ============================================================
-- OLD SQLite file (import only, app does not use as main DB):
--   fbr_invoicing_v2.db
--
-- Other files in same folder:
--   fbr_invoicing.db     = old copy (app does NOT use if v2 exists)
--   fbr_invoicing_v3.db  = backup; app uses ONLY if v2 is deleted
-- ============================================================

-- --- VIEW ALL TABLES ---
SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;

-- --- USERS (login) ---
SELECT Username, Password, Role FROM Logins;

-- --- BUSINESS PROFILES ---
SELECT Username, BusinessName, NTN, Province, FbrApiToken FROM BusinessProfiles;

-- --- ALL INVOICES ---
SELECT InvoiceRefNo, Username, InvoiceType, Date, BusinessName, Status, GrandTotal, IRN
FROM Invoices
ORDER BY Date DESC;

-- --- ONE USER'S SALES ---
SELECT * FROM Invoices
WHERE Username = 'dawood@gmail.com' AND InvoiceType = 'Sale';

-- --- INVOICE LINE ITEMS ---
SELECT * FROM InvoiceItems WHERE InvoiceRefNo = 'SI-DAWOOD-2001';

-- --- DEBIT NOTES ---
SELECT * FROM DebitNotes;

-- --- FBR ERROR CODES (legal validation rules) ---
SELECT * FROM ErrorCodes;

-- ============================================================
-- COMMON CHANGES (examples)
-- ============================================================

-- Change a user's password:
-- UPDATE Logins SET Password = 'newpassword123' WHERE Username = 'dawood@gmail.com';

-- Make user Admin:
-- UPDATE Logins SET Role = 'Admin' WHERE Username = 'mdawood@gmail.com';

-- ============================================================
-- NEW ADMIN + DELETE OLD ADMIN (replace admin)
-- ============================================================
-- Step 1: See current admins
-- SELECT Username, Role FROM Logins WHERE Role = 'Admin';

-- Step 2a: NEW admin (new email) — insert login + profile
-- INSERT INTO Logins (Username, Password, Role) VALUES ('newadmin@gmail.com', 'StrongPass123', 'Admin');
-- INSERT INTO BusinessProfiles (Username, BusinessName, NTN, Address, Province, FbrApiToken)
-- VALUES ('newadmin@gmail.com', 'Main Admin', '', '', 'Punjab', '');

-- Step 2b: OR promote existing user to Admin (no new row)
-- UPDATE Logins SET Role = 'Admin', Password = 'StrongPass123' WHERE Username = 'newadmin@gmail.com';

-- Step 3: DELETE old admin (replace emails). Order matters — child tables first:
-- DELETE FROM InvoiceItems WHERE InvoiceRefNo IN (SELECT InvoiceRefNo FROM Invoices WHERE Username = 'oldadmin@gmail.com');
-- DELETE FROM DebitNotes WHERE OriginalInvoiceRefNo IN (SELECT InvoiceRefNo FROM Invoices WHERE Username = 'oldadmin@gmail.com' AND InvoiceType = 'Sale');
-- DELETE FROM Invoices WHERE Username = 'oldadmin@gmail.com';
-- DELETE FROM BusinessProfiles WHERE Username = 'oldadmin@gmail.com';
-- DELETE FROM Logins WHERE Username = 'oldadmin@gmail.com';

-- Note: On app restart, mdawood@gmail.com and admin@fbr.com are auto-set Admin IF they still exist in Logins.

-- Update NTN:
-- UPDATE BusinessProfiles SET NTN = '1234567-8' WHERE Username = 'dawood@gmail.com';

-- Delete one invoice and its items:
-- DELETE FROM InvoiceItems WHERE InvoiceRefNo = 'SI-XXX-1';
-- DELETE FROM Invoices WHERE InvoiceRefNo = 'SI-XXX-1' AND Username = 'dawood@gmail.com';

-- Add a new column manually (if needed in future):
-- ALTER TABLE BusinessProfiles ADD COLUMN MyNewField TEXT DEFAULT '';

-- ============================================================
-- After editing in DB Browser: File → Write Changes, then restart app
-- ============================================================
