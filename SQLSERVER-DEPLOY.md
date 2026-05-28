# FBR Invoicing — SQL Server (production)

## Kyun SQL Server?

SQLite single-file database hai — **ek waqt mein zyada users** ke liye suitable nahi.  
**SQL Server** + **SSMS** production / company deploy ke liye standard hai.

---

## 1) Install (development PC)

Visual Studio ke sath **SQL Server LocalDB** aksar pehle se hota hai.

Ya install karein:

- [SQL Server Express](https://www.microsoft.com/en-us/sql-server/sql-server-downloads)
- [SQL Server Management Studio (SSMS)](https://learn.microsoft.com/en-us/sql/ssms/download-sql-server-management-studio-ssms)

---

## 2) Database banana (SSMS)

1. SSMS kholo  
2. Connect: `(localdb)\mssqllocaldb` ya `localhost`  
3. File open: **`SQLSERVER-SETUP.sql`** → Execute  
4. Database **`FbrInvoicing`** ban jayegi  

---

## 3) Connection string

File: **`appsettings.json`** (development)

```json
"DefaultConnection": "Server=(localdb)\\mssqllocaldb;Database=FbrInvoicing;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
```

**Production server** par: **`appsettings.Production.json`** update karein:

```json
"Server=YOUR_SERVER;Database=FbrInvoicing;User Id=appuser;Password=***;TrustServerCertificate=True"
```

Ya environment variable (Azure / IIS):

`ConnectionStrings__DefaultConnection`

---

## 4) App start — tables auto

**F5** ya **`OPEN-APP.bat`** — EF migrations tables create/update karengi.

Manual (optional):

```bash
dotnet ef database update
```

---

## 5) Purana SQLite data

Pehli run par agar project folder mein **`fbr_invoicing_v2.db`** hai, users/profiles **SQL Server mein copy** ho jayenge (one-time).

---

## 6) Queries / admin (SSMS)

Use **`SQLSERVER-QUERIES.sql`** — sab T-SQL queries yahan hain.

Purani file **`DATABASE-QUERIES.sql`** sirf SQLite ke liye thi (archive).

---

## 7) Deploy checklist

- [ ] SQL Server on server (Express / Standard)
- [ ] Database `FbrInvoicing` created
- [ ] SQL login with least privilege (not sa in production)
- [ ] Connection string in Production config / secrets
- [ ] HTTPS + firewall
- [ ] Backup job on SQL Server
