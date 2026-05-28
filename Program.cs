using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using FbrInvoicing.Data;
using FbrInvoicing.Models;
using BC = BCrypt.Net.BCrypt;

static string GetProjectRoot()
{
    var dir = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.Exists(Path.Combine(dir, "wwwroot")) ||
            File.Exists(Path.Combine(dir, "FbrInvoicing.csproj")))
            return dir;
        dir = Directory.GetParent(dir)?.FullName ?? string.Empty;
    }
    return AppContext.BaseDirectory;
}

var projectRoot = GetProjectRoot();
var webRoot = Path.Combine(projectRoot, "wwwroot");

if (!Directory.Exists(webRoot) || !File.Exists(Path.Combine(webRoot, "index.html")))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("ERROR: wwwroot/index.html not found.");
    Console.WriteLine($"Project root detected: {projectRoot}");
    Console.WriteLine("Fix: Open solution from folder:");
    Console.WriteLine(@"  C:\Users\User\Desktop\sofware project\FbrInvoicing.sln");
    Console.ResetColor();
    Environment.Exit(1);
}

Console.WriteLine();
Console.WriteLine("========================================");
Console.WriteLine("  FBR Digital Invoicing — starting...");
Console.WriteLine($"  Folder: {projectRoot}");
Console.WriteLine("  URL:    http://localhost:5000");
Console.WriteLine("========================================");
Console.WriteLine();

static async Task<Login?> GetAdminFromRequest(HttpRequest request, AppDbContext db)
{
    if (!request.Headers.TryGetValue("X-User-Email", out var emailHeader))
        return null;
    var email = emailHeader.ToString().Trim().ToLowerInvariant();
    if (string.IsNullOrEmpty(email)) return null;
    var login = await db.Logins.FirstOrDefaultAsync(l => l.Username.ToLower() == email);
    return login != null && login.Role == "Admin" ? login : null;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = projectRoot,
    WebRootPath = webRoot
});

var useSqlite = string.Equals(Environment.GetEnvironmentVariable("USE_SQLITE"), "true", StringComparison.OrdinalIgnoreCase);
var sqlitePath = Environment.GetEnvironmentVariable("SQLITE_PATH") ?? Path.Combine(projectRoot, "data", "FbrInvoicing.db");

string? connectionString = null;
string dbProvider;

if (useSqlite)
{
    // Free-tier deployment: use SQLite (no SQL Server needed)
    var sqliteDir = Path.GetDirectoryName(sqlitePath);
    if (!string.IsNullOrEmpty(sqliteDir)) Directory.CreateDirectory(sqliteDir);
    connectionString = $"Data Source={sqlitePath}";
    dbProvider = "SQLite";
    Console.WriteLine($"  Database: SQLite → {sqlitePath}");

    builder.Services.AddDbContext<AppDbContext>(options =>
    {
        options.UseSqlite(connectionString);
        options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    });
}
else
{
    // Local development: use SQL Server
    connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException(
            "Connection string 'DefaultConnection' missing. Set it in appsettings.json or environment variable ConnectionStrings__DefaultConnection.");
    dbProvider = "SQL Server";

    builder.Services.AddDbContext<AppDbContext>(options =>
    {
        options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3));
        options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    });
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll",
        policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});
// Use PORT env var for cloud deployment, fallback to 5000 for local dev
var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
var listenUrl = useSqlite ? $"http://+:{port}" : "http://localhost:5000";
builder.WebHost.UseUrls(listenUrl);

var app = builder.Build();

app.Lifetime.ApplicationStarted.Register(() =>
{
    var appUrl = useSqlite ? $"http://localhost:{port}" : "http://localhost:5000";
    Console.WriteLine();
    Console.WriteLine("========================================");
    Console.WriteLine("  SERVER IS READY");
    Console.WriteLine($"  Open in browser: {appUrl}");
    Console.WriteLine($"  Database: {dbProvider}");
    Console.WriteLine("========================================");
    Console.WriteLine();

    if (!string.Equals(Environment.GetEnvironmentVariable("FBR_NO_BROWSER"), "1", StringComparison.OrdinalIgnoreCase))
    {
        try
        {
            Process.Start(new ProcessStartInfo(appUrl) { UseShellExecute = true });
        }
        catch
        {
            Console.WriteLine("Could not open browser automatically — paste the URL above.");
        }
    }
});

// 2. Configure HTTP Pipeline & Middleware
app.UseCors("AllowAll");
app.UseDefaultFiles();
app.UseStaticFiles();

// 3. Database migrations + seed
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DatabaseBootstrap.InitializeAsync(db, projectRoot);
    Console.WriteLine($"Database: {dbProvider} — ready");
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("Database startup warning: " + ex.Message);
    if (ex.InnerException != null)
        Console.WriteLine("  " + ex.InnerException.Message);
    Console.WriteLine($"Fix: {(useSqlite ? "Check SQLITE_PATH env var" : "SQL Server running? See appsettings.json")}");
    Console.ResetColor();
}

// ----------------------------------------------------
// 4. REST API ROUTES
// ----------------------------------------------------

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    database = dbProvider,
    timestamp = DateTime.UtcNow
}));

// 4.1 Login Authentication
// 4.1a Login — BCrypt password verification
app.MapPost("/api/auth/login", async (HttpContext context, AppDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;
    if (!root.TryGetProperty("username", out var userProp) || !root.TryGetProperty("password", out var passProp))
        return Results.BadRequest(new { error = "Username and password required." });

    var username = (userProp.GetString() ?? string.Empty).Trim().ToLowerInvariant();
    var password = passProp.GetString() ?? string.Empty;

    if (string.IsNullOrEmpty(username))
        return Results.BadRequest(new { error = "Email is required." });

    var login = await db.Logins.FirstOrDefaultAsync(l => l.Username.ToLower() == username);

    bool passwordValid = false;
    if (login != null)
    {
        if (login.Password.StartsWith("$2"))
            passwordValid = BC.Verify(password, login.Password);
        else
            passwordValid = login.Password == password; // fallback for un-migrated
    }

    if (login == null || !passwordValid)
        return Results.Json(new { authenticated = false, error = "Invalid email or password." }, statusCode: 401);

    var profile = await db.BusinessProfiles.FirstOrDefaultAsync(p => p.Username.ToLower() == login.Username.ToLower());
    return Results.Ok(new
    {
        authenticated = true,
        username = login.Username,
        role = login.Role ?? "User",
        hasFbrToken = !string.IsNullOrWhiteSpace(profile?.FbrApiToken),
        profile = profile == null ? null : new
        {
            profile.Username,
            profile.BusinessName,
            profile.NTN,
            profile.Address,
            profile.Province
        }
    });
});

// FBR API token (per user) — real-time submit only when token is saved
app.MapGet("/api/settings/fbr", async (string? username, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(username))
        return Results.BadRequest(new { error = "Username required." });
    var profile = await db.BusinessProfiles.FirstOrDefaultAsync(p => p.Username.ToLower() == username.ToLower());
    if (profile == null)
        return Results.NotFound(new { error = "Profile not found." });
    var token = profile.FbrApiToken ?? "";
    return Results.Ok(new
    {
        hasToken = !string.IsNullOrWhiteSpace(token),
        tokenPreview = string.IsNullOrEmpty(token) ? "" : token.Length <= 8 ? "****" : token[..4] + "****" + token[^4..],
        fbrPosId = profile.FbrPosId ?? "",
        fbrEnvironment = profile.FbrEnvironment ?? "Sandbox",
        fbrStaticIp = profile.FbrStaticIp ?? ""
    });
});

app.MapPut("/api/settings/fbr", async (HttpContext context, AppDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;
    var username = (root.GetProperty("username").GetString() ?? "").Trim().ToLowerInvariant();
    var token = root.TryGetProperty("fbrApiToken", out var t) ? t.GetString()?.Trim() ?? "" : "";
    var posId = root.TryGetProperty("fbrPosId", out var pId) ? pId.GetString()?.Trim() ?? "" : "";
    var env = root.TryGetProperty("fbrEnvironment", out var envProp) ? envProp.GetString()?.Trim() ?? "Sandbox" : "Sandbox";
    var staticIp = root.TryGetProperty("fbrStaticIp", out var ipProp) ? ipProp.GetString()?.Trim() ?? "" : "";

    if (string.IsNullOrWhiteSpace(username))
        return Results.BadRequest(new { error = "Username required." });
    var profile = await db.BusinessProfiles.FirstOrDefaultAsync(p => p.Username.ToLower() == username);
    if (profile == null)
        return Results.NotFound(new { error = "Profile not found." });
    
    profile.FbrApiToken = token;
    profile.FbrPosId = posId;
    profile.FbrEnvironment = env;
    profile.FbrStaticIp = staticIp;
    
    await db.SaveChangesAsync();
    return Results.Ok(new
    {
        saved = true,
        hasToken = !string.IsNullOrWhiteSpace(token),
        message = "FBR Settings successfully updated."
    });
});

// 4.1b Admin only: create new user account
app.MapPost("/api/auth/register", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Only Admin can create users. Login as Admin first." }, statusCode: 403);

    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;

    if (!root.TryGetProperty("username", out var userProp) ||
        !root.TryGetProperty("password", out var passProp))
    {
        return Results.BadRequest(new { error = "Email and password are required." });
    }

    var username = (userProp.GetString()?.Trim() ?? string.Empty).ToLowerInvariant();
    var password = passProp.GetString() ?? string.Empty;
    var ntn = root.TryGetProperty("ntn", out var ntnProp) ? ntnProp.GetString()?.Trim() ?? "" : "";
    var role = root.TryGetProperty("role", out var roleProp) ? roleProp.GetString()?.Trim() ?? "User" : "User";
    if (role != "Admin" && role != "User") role = "User";
    // Only one admin tier — new accounts are User unless explicitly Admin (optional)
    if (role == "Admin" && admin.Username.ToLower() != username)
    {
        // allow admin to create another admin if needed
    }

    if (string.IsNullOrWhiteSpace(username) || !username.Contains('@'))
        return Results.BadRequest(new { error = "Please enter a valid email address." });
    if (password.Length < 6)
        return Results.BadRequest(new { error = "Password must be at least 6 characters." });

    var emailLocalPart = username.Split('@')[0];
    var businessName = "Registered Business";
    if (!string.IsNullOrWhiteSpace(emailLocalPart))
    {
        var displayName = emailLocalPart.Replace('.', ' ').Replace('_', ' ');
        businessName = char.ToUpper(displayName[0]) + (displayName.Length > 1 ? displayName[1..] : "");
    }

    if (await db.Logins.AnyAsync(l => l.Username.ToLower() == username))
        return Results.Json(new { registered = false, error = "This email is already registered." }, statusCode: 409);

    var hashed = BC.HashPassword(password, workFactor: 11);
    db.Logins.Add(new Login { Username = username, Password = hashed, Role = role });
    db.BusinessProfiles.Add(new BusinessProfile
    {
        Username = username,
        BusinessName = businessName,
        NTN = ntn,
        Address = "",
        Province = "Punjab"
    });
    await db.SaveChangesAsync();

    return Results.Ok(new
    {
        registered = true,
        message = "User account created by Admin.",
        username,
        role,
        profile = new { username, businessName, ntn, address = "", province = "Punjab" }
    });
});

// 4.1e Admin: change user password
app.MapPost("/api/admin/change-password", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;
    var targetUser = (root.TryGetProperty("username", out var up) ? up.GetString() ?? "" : "").Trim().ToLowerInvariant();
    var newPassword = root.TryGetProperty("password", out var pp) ? pp.GetString() ?? "" : "";

    if (string.IsNullOrWhiteSpace(targetUser) || newPassword.Length < 6)
        return Results.BadRequest(new { error = "Username and password (min 6 chars) required." });

    var login = await db.Logins.FirstOrDefaultAsync(l => l.Username.ToLower() == targetUser);
    if (login == null)
        return Results.NotFound(new { error = "User not found." });

    login.Password = BC.HashPassword(newPassword, workFactor: 11);
    await db.SaveChangesAsync();
    return Results.Ok(new { success = true, message = "Password updated." });
});

// 4.1f Admin: change user role (promote/demote)
app.MapPost("/api/admin/change-role", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;
    var targetUser = (root.TryGetProperty("username", out var up) ? up.GetString() ?? "" : "").Trim().ToLowerInvariant();
    var newRole = root.TryGetProperty("role", out var rp) ? rp.GetString() ?? "User" : "User";

    if (newRole != "Admin" && newRole != "User") newRole = "User";

    if (string.IsNullOrWhiteSpace(targetUser))
        return Results.BadRequest(new { error = "Username required." });

    if (targetUser.Equals(admin.Username, StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "You cannot change your own role." });

    var login = await db.Logins.FirstOrDefaultAsync(l => l.Username.ToLower() == targetUser);
    if (login == null)
        return Results.NotFound(new { error = "User not found." });

    login.Role = newRole;
    await db.SaveChangesAsync();
    return Results.Ok(new { success = true, message = $"Role updated to {newRole}.", username = login.Username, role = newRole });
});

// 4.1g Admin: change own password
app.MapPost("/api/admin/change-own-password", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;
    var currentPassword = root.TryGetProperty("currentPassword", out var cp) ? cp.GetString() ?? "" : "";
    var newPassword = root.TryGetProperty("newPassword", out var np) ? np.GetString() ?? "" : "";

    if (newPassword.Length < 6)
        return Results.BadRequest(new { error = "New password must be at least 6 characters." });

    // Verify current password
    bool currentValid = false;
    if (admin.Password.StartsWith("$2"))
        currentValid = BC.Verify(currentPassword, admin.Password);
    else
        currentValid = admin.Password == currentPassword;

    if (!currentValid)
        return Results.Json(new { error = "Current password is incorrect." }, statusCode: 401);

    admin.Password = BC.HashPassword(newPassword, workFactor: 11);
    await db.SaveChangesAsync();
    return Results.Ok(new { success = true, message = "Admin password updated successfully." });
});

// 4.1h Admin: get per-user activity stats
app.MapGet("/api/admin/stats", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    var users = await (
        from login in db.Logins
        join profile in db.BusinessProfiles on login.Username equals profile.Username into profiles
        from profile in profiles.DefaultIfEmpty()
        orderby login.Username
        select new
        {
            username = login.Username,
            role = login.Role,
            businessName = profile != null ? profile.BusinessName : "",
            ntn = profile != null ? profile.NTN : ""
        }
    ).ToListAsync();

    // Get invoice counts per user
    var invoiceCounts = await db.Invoices
        .GroupBy(i => i.Username)
        .Select(g => new { username = g.Key, count = g.Count(), lastDate = g.Max(i => i.Date) })
        .ToListAsync();

    var result = users.Select(u =>
    {
        var stats = invoiceCounts.FirstOrDefault(ic => ic.username == u.username);
        return new
        {
            u.username,
            u.role,
            u.businessName,
            u.ntn,
            invoiceCount = stats?.count ?? 0,
            lastActivity = stats?.lastDate
        };
    });

    return Results.Ok(result);
});

// 4.1c List all users — Admin only
app.MapGet("/api/auth/users", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    var users = await (
        from login in db.Logins
        join profile in db.BusinessProfiles on login.Username equals profile.Username into profiles
        from profile in profiles.DefaultIfEmpty()
        orderby login.Username
        select new
        {
            username = login.Username,
            role = login.Role,
            businessName = profile != null ? profile.BusinessName : "",
            ntn = profile != null ? profile.NTN : ""
        }
    ).ToListAsync();
    return Results.Ok(users);
});

// 4.1d Delete user — Admin only
app.MapDelete("/api/auth/users", async (HttpContext context, string username, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    if (string.IsNullOrWhiteSpace(username))
        return Results.BadRequest(new { error = "Email is required." });

    if (username.Equals(admin.Username, StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "You cannot delete your own admin account." });

    var login = await db.Logins.FindAsync(username);
    if (login == null)
        return Results.NotFound(new { error = "User not found." });

    var invoiceRefs = await db.Invoices.Where(i => i.Username == username).Select(i => i.InvoiceRefNo).ToListAsync();
    var saleRefs = await db.Invoices.Where(i => i.Username == username && i.InvoiceType == "Sale").Select(i => i.InvoiceRefNo).ToListAsync();

    db.InvoiceItems.RemoveRange(db.InvoiceItems.Where(x => invoiceRefs.Contains(x.InvoiceRefNo)));
    db.DebitNotes.RemoveRange(db.DebitNotes.Where(d => saleRefs.Contains(d.OriginalInvoiceRefNo)));
    db.Invoices.RemoveRange(db.Invoices.Where(i => i.Username == username));

    var profile = await db.BusinessProfiles.FindAsync(username);
    if (profile != null) db.BusinessProfiles.Remove(profile);
    db.Logins.Remove(login);

    await db.SaveChangesAsync();
    return Results.Ok(new { deleted = true, message = "User and all related data removed from database." });
});

// 4.1e Clear all invoice data — Admin only
app.MapDelete("/api/data/transactions", async (HttpContext context, AppDbContext db) =>
{
    var admin = await GetAdminFromRequest(context.Request, db);
    if (admin == null)
        return Results.Json(new { error = "Admin access only." }, statusCode: 403);

    db.InvoiceItems.RemoveRange(db.InvoiceItems);
    db.DebitNotes.RemoveRange(db.DebitNotes);
    db.Invoices.RemoveRange(db.Invoices);
    await db.SaveChangesAsync();
    return Results.Ok(new { cleared = true, message = "All invoices, items, and debit notes removed from database." });
});

// 4.2 Get Sale Invoices (optional ?username= filters to logged-in user)
app.MapGet("/api/invoices/sales", async (string? username, AppDbContext db) =>
{
    var query = db.Invoices.Where(i => i.InvoiceType == "Sale");
    if (!string.IsNullOrWhiteSpace(username))
        query = query.Where(i => i.Username == username);
    var sales = await query.ToListAsync();
    return Results.Ok(sales);
});

// 4.3 Get Purchase Invoices
app.MapGet("/api/invoices/purchases", async (string? username, AppDbContext db) =>
{
    var query = db.Invoices.Where(i => i.InvoiceType == "Purchase");
    if (!string.IsNullOrWhiteSpace(username))
        query = query.Where(i => i.Username == username);
    var purchases = await query.ToListAsync();
    return Results.Ok(purchases);
});

// 4.4 Create/Register Sale Invoice with Compliance Validation
app.MapPost("/api/invoices/sales", async (HttpContext context, AppDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;

    // Build invoice model
    var invoice = new Invoice
    {
        InvoiceRefNo = root.GetProperty("invoiceRefNo").GetString() ?? "",
        Date = DateTime.TryParse(root.GetProperty("date").GetString(), out var dateVal) ? dateVal : DateTime.Now,
        Username = root.GetProperty("username").GetString() ?? "",
        InvoiceType = "Sale",
        BusinessName = root.GetProperty("businessName").GetString() ?? "",
        NTN = root.GetProperty("ntn").GetString() ?? "",
        CNIC = root.GetProperty("cnic").GetString() ?? "",
        Province = root.GetProperty("province").GetString() ?? "",
        Address = root.GetProperty("address").GetString() ?? "",
        TaxRate = 18,
        Status = root.GetProperty("status").GetString() ?? "Draft",
        Subtotal = root.GetProperty("subtotal").GetDouble(),
        GST = root.GetProperty("gst").GetDouble(),
        FurtherTax = root.GetProperty("furtherTax").GetDouble(),
        ExtraTax = root.GetProperty("extraTax").GetDouble(),
        Fed = root.GetProperty("fed").GetDouble(),
        Discount = root.GetProperty("discount").GetDouble(),
        GrandTotal = root.GetProperty("grandTotal").GetDouble()
    };

    var itemsList = root.GetProperty("items").EnumerateArray().Select(el => new InvoiceItem
    {
        InvoiceRefNo = invoice.InvoiceRefNo,
        ItemName = el.GetProperty("itemName").GetString() ?? "",
        HSCode = el.GetProperty("hsCode").GetString() ?? "",
        Quantity = el.GetProperty("quantity").GetInt32(),
        Price = el.GetProperty("price").GetDouble(),
        TaxRate = 18,
        Discount = el.TryGetProperty("discount", out var dProp) ? dProp.GetDouble() : 0.0,
        FurtherTax = el.TryGetProperty("furtherTax", out var fProp) ? fProp.GetDouble() : 0.0
    }).ToList();

    var statusRaw = root.GetProperty("status").GetString() ?? "Draft";
    
    // Front-end no longer sends FBRRealtime, it just sends "Submitted" or "Draft".
    if (statusRaw.Equals("Submitted", StringComparison.OrdinalIgnoreCase))
        invoice.Status = "Submitted";
    else
        invoice.Status = "Draft";

    var fbrRealtimeSent = false;

    // Legal validation when submitting (local or FBR real-time)
    if (invoice.Status == "Submitted")
    {
        // ERR-101: Seller Profile Validation
        var sellerProfile = await db.BusinessProfiles.FirstOrDefaultAsync(p => p.Username == invoice.Username);
        if (sellerProfile != null && !string.IsNullOrEmpty(sellerProfile.NTN))
        {
            var ntnRegex = new Regex(@"^\d{7}-\d{1}$");
            if (!ntnRegex.IsMatch(sellerProfile.NTN))
            {
                var errObj = await db.ErrorCodes.FindAsync("ERR-101");
                return Results.Json(new { validated = false, errorCode = "ERR-101", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
            }
        }

        // ERR-105: CNIC and Buyer NTN Format validation
        if (!string.IsNullOrEmpty(invoice.CNIC))
        {
            var cnicRegex = new Regex(@"^\d{5}-\d{7}-\d{1}$");
            if (!cnicRegex.IsMatch(invoice.CNIC))
            {
                var errObj = await db.ErrorCodes.FindAsync("ERR-105");
                return Results.Json(new { validated = false, errorCode = "ERR-105", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
            }
        }
        if (!string.IsNullOrEmpty(invoice.NTN))
        {
            var ntnRegex = new Regex(@"^\d{7}-\d{1}$");
            if (!ntnRegex.IsMatch(invoice.NTN))
            {
                var errObj = await db.ErrorCodes.FindAsync("ERR-105");
                return Results.Json(new { validated = false, errorCode = "ERR-105", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
            }
        }

        // ERR-102: Mandatory CNIC check (>50,000 unregistered B2C)
        if (invoice.GrandTotal > 50000 && string.IsNullOrEmpty(invoice.NTN) && string.IsNullOrEmpty(invoice.CNIC))
        {
            var errObj = await db.ErrorCodes.FindAsync("ERR-102");
            return Results.Json(new { validated = false, errorCode = "ERR-102", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
        }

        // ERR-103: Valid 6-digit HS Code checking
        foreach (var item in itemsList)
        {
            if (string.IsNullOrEmpty(item.HSCode) || item.HSCode.Length != 6 || !item.HSCode.All(char.IsDigit))
            {
                var errObj = await db.ErrorCodes.FindAsync("ERR-103");
                return Results.Json(new { validated = false, errorCode = "ERR-103", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
            }
        }

        // ERR-104: Value Consistency sum check calculations
        double sumSubtotal = 0;
        double sumGst = 0;
        double sumFurtherTax = 0;
        foreach (var item in itemsList)
        {
            double lineSubtotal = (item.Quantity * item.Price) - item.Discount;
            sumSubtotal += lineSubtotal;
            sumGst += lineSubtotal * 0.18;
            sumFurtherTax += item.FurtherTax;
        }
        double sumGrandTotal = sumSubtotal + sumGst + sumFurtherTax;
        const double delta = 1.0;
        if (Math.Abs(sumSubtotal - invoice.Subtotal) > delta ||
            Math.Abs(sumGst - invoice.GST) > delta ||
            Math.Abs(sumFurtherTax - invoice.FurtherTax) > delta ||
            Math.Abs(sumGrandTotal - invoice.GrandTotal) > delta)
        {
            var errObj = await db.ErrorCodes.FindAsync("ERR-104");
            return Results.Json(new { validated = false, errorCode = "ERR-104", type = errObj?.MessageType, desc = errObj?.MessageDesc }, statusCode: 400);
        }

        // Success - Generate IRN
        var randomNum = new Random().Next(100000, 999999);
        invoice.IRN = $"IRN-{DateTime.Now:yyyyMMdd}-{randomNum}-{invoice.InvoiceRefNo.Replace("-", "")}";
        
        // -------------------------------------------------------------------------------------------------
        // [FUTURE FBR INTEGRATION PLACEHOLDER - 5 YEAR PLAN]
        // -------------------------------------------------------------------------------------------------
        // 1. Fetch the user's FBR API Token from `BusinessProfiles` using `invoice.Username`.
        // 2. Initialize an HttpClient.
        // 3. Serialize the `invoice` and `itemsList` to JSON matching FBR's required schema.
        // 4. Send a POST request to `https://fbr.gov.pk/api/invoice` (or the sandbox URL).
        // 5. Parse the response.
        // 6. If FBR accepts it, they will return a real `IRN`. Assign it to `invoice.IRN`.
        // 7. If FBR rejects it, return a 400 BadRequest with FBR's error code to the frontend.
        // -------------------------------------------------------------------------------------------------
    }

    if (string.IsNullOrWhiteSpace(invoice.Username))
    {
        return Results.BadRequest(new { error = "User account (username) is required for this invoice." });
    }

    // Each user has their own invoices — match by RefNo AND Username (not RefNo alone)
    var existingInvoice = await db.Invoices.FirstOrDefaultAsync(i =>
        i.InvoiceRefNo == invoice.InvoiceRefNo && i.Username == invoice.Username);

    var ownedByOtherUser = await db.Invoices.AnyAsync(i =>
        i.InvoiceRefNo == invoice.InvoiceRefNo && i.Username != invoice.Username);
    if (ownedByOtherUser && existingInvoice == null)
    {
        return Results.Json(new
        {
            error = "This invoice number is already used by another account. Please use a different Invoice RefNo."
        }, statusCode: 409);
    }

    if (existingInvoice != null)
    {
        existingInvoice.Date = invoice.Date;
        existingInvoice.BusinessName = invoice.BusinessName;
        existingInvoice.NTN = invoice.NTN;
        existingInvoice.CNIC = invoice.CNIC;
        existingInvoice.Province = invoice.Province;
        existingInvoice.Address = invoice.Address;
        existingInvoice.Status = invoice.Status;
        existingInvoice.Subtotal = invoice.Subtotal;
        existingInvoice.GST = invoice.GST;
        existingInvoice.FurtherTax = invoice.FurtherTax;
        existingInvoice.ExtraTax = invoice.ExtraTax;
        existingInvoice.Fed = invoice.Fed;
        existingInvoice.Discount = invoice.Discount;
        existingInvoice.GrandTotal = invoice.GrandTotal;
        existingInvoice.IRN = invoice.IRN;

        var oldItems = db.InvoiceItems.Where(i => i.InvoiceRefNo == invoice.InvoiceRefNo);
        db.InvoiceItems.RemoveRange(oldItems);
        db.InvoiceItems.AddRange(itemsList);
    }
    else
    {
        db.Invoices.Add(invoice);
        db.InvoiceItems.AddRange(itemsList);
    }
    await db.SaveChangesAsync();

    return Results.Ok(new
    {
        validated = true,
        invoiceRefNo = invoice.InvoiceRefNo,
        irn = invoice.IRN,
        fbrRealtimeSent
    });
});

// 4.5 Save Purchase Invoice
app.MapPost("/api/invoices/purchases", async (HttpContext context, AppDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;

    var invoice = new Invoice
    {
        InvoiceRefNo = root.GetProperty("invoiceRefNo").GetString() ?? "",
        Date = DateTime.TryParse(root.GetProperty("date").GetString(), out var dateVal) ? dateVal : DateTime.Now,
        Username = root.GetProperty("username").GetString() ?? "",
        InvoiceType = "Purchase",
        BusinessName = root.GetProperty("businessName").GetString() ?? "",
        NTN = root.GetProperty("ntn").GetString() ?? "",
        CNIC = root.GetProperty("cnic").GetString() ?? "",
        Province = root.GetProperty("province").GetString() ?? "",
        Address = root.GetProperty("address").GetString() ?? "",
        TaxRate = 18,
        Status = root.GetProperty("status").GetString() ?? "Pending",
        Subtotal = root.GetProperty("subtotal").GetDouble(),
        GST = root.GetProperty("gst").GetDouble(),
        FurtherTax = root.GetProperty("furtherTax").GetDouble(),
        ExtraTax = root.GetProperty("extraTax").GetDouble(),
        Fed = root.GetProperty("fed").GetDouble(),
        Discount = root.GetProperty("discount").GetDouble(),
        GrandTotal = root.GetProperty("grandTotal").GetDouble()
    };

    if (string.IsNullOrWhiteSpace(invoice.Username))
        return Results.BadRequest(new { error = "User account (username) is required." });

    var exists = await db.Invoices.AnyAsync(i =>
        i.InvoiceRefNo == invoice.InvoiceRefNo && i.Username == invoice.Username);
    if (exists)
        return Results.Json(new { error = "This purchase invoice number already exists for your account." }, statusCode: 409);

    if (await db.Invoices.AnyAsync(i => i.InvoiceRefNo == invoice.InvoiceRefNo && i.Username != invoice.Username))
        return Results.Json(new { error = "This invoice number belongs to another account." }, statusCode: 409);

    db.Invoices.Add(invoice);

    if (root.TryGetProperty("items", out var itemsElement) && itemsElement.ValueKind == JsonValueKind.Array)
    {
        var itemsList = itemsElement.EnumerateArray().Select(el => new InvoiceItem
        {
            InvoiceRefNo = invoice.InvoiceRefNo,
            ItemName = el.GetProperty("itemName").GetString() ?? "",
            HSCode = el.GetProperty("hsCode").GetString() ?? "",
            Quantity = el.GetProperty("quantity").GetInt32(),
            Price = el.GetProperty("price").GetDouble(),
            TaxRate = 18,
            Discount = el.TryGetProperty("discount", out var dProp) ? dProp.GetDouble() : 0.0,
            FurtherTax = el.TryGetProperty("furtherTax", out var fProp) ? fProp.GetDouble() : 0.0
        }).ToList();
        
        db.InvoiceItems.AddRange(itemsList);
    }
    
    await db.SaveChangesAsync();
    return Results.Ok(invoice);
});

// 4.6 Get Invoice Items
app.MapGet("/api/invoices/items", async (string? username, AppDbContext db) =>
{
    if (!string.IsNullOrWhiteSpace(username))
    {
        var userRefs = await db.Invoices.Where(i => i.Username == username).Select(i => i.InvoiceRefNo).ToListAsync();
        var userDnRefs = await db.DebitNotes.Where(d => userRefs.Contains(d.OriginalInvoiceRefNo)).Select(d => d.NoteRefNo).ToListAsync();
        var allUserRefs = userRefs.Concat(userDnRefs).ToList();
        var items = await db.InvoiceItems.Where(x => allUserRefs.Contains(x.InvoiceRefNo)).ToListAsync();
        return Results.Ok(items);
    }
    var allItems = await db.InvoiceItems.ToListAsync();
    return Results.Ok(allItems);
});

// 4.7 Add Invoice Item
app.MapPost("/api/invoices/items", async (InvoiceItem item, AppDbContext db) =>
{
    db.InvoiceItems.Add(item);
    await db.SaveChangesAsync();
    return Results.Ok(item);
});

// 4.8 Delete Invoice Item
app.MapDelete("/api/invoices/items/{id:int}", async (int id, AppDbContext db) =>
{
    var item = await db.InvoiceItems.FindAsync(id);
    if (item == null) return Results.NotFound();

    db.InvoiceItems.Remove(item);
    await db.SaveChangesAsync();
    return Results.Ok(new { success = true });
});

// 4.8b Delete Sale Invoice by RefNo
app.MapDelete("/api/invoices/sales/{refNo}", async (string refNo, string? username, AppDbContext db) =>
{
    var query = db.Invoices.Where(i => i.InvoiceRefNo == refNo && i.InvoiceType == "Sale");
    if (!string.IsNullOrWhiteSpace(username))
        query = query.Where(i => i.Username == username);

    var invoice = await query.FirstOrDefaultAsync();
    if (invoice == null)
        return Results.NotFound(new { error = "Invoice not found." });

    // Also delete related line items
    var items = db.InvoiceItems.Where(it => it.InvoiceRefNo == refNo);
    db.InvoiceItems.RemoveRange(items);
    db.Invoices.Remove(invoice);
    await db.SaveChangesAsync();

    return Results.Ok(new { success = true, message = $"Invoice {refNo} deleted." });
});

// 4.8c Delete Purchase Invoice by RefNo
app.MapDelete("/api/invoices/purchases/{refNo}", async (string refNo, string? username, AppDbContext db) =>
{
    var query = db.Invoices.Where(i => i.InvoiceRefNo == refNo && i.InvoiceType == "Purchase");
    if (!string.IsNullOrWhiteSpace(username))
        query = query.Where(i => i.Username == username);

    var invoice = await query.FirstOrDefaultAsync();
    if (invoice == null)
        return Results.NotFound(new { error = "Invoice not found." });

    db.Invoices.Remove(invoice);
    await db.SaveChangesAsync();

    return Results.Ok(new { success = true, message = $"Purchase invoice {refNo} deleted." });
});

// 4.9 Get Debit Notes
app.MapGet("/api/debitnotes", async (string? username, AppDbContext db) =>
{
    if (!string.IsNullOrWhiteSpace(username))
    {
        var userRefs = await db.Invoices.Where(i => i.Username == username && i.InvoiceType == "Sale").Select(i => i.InvoiceRefNo).ToListAsync();
        var notes = await db.DebitNotes.Where(d => userRefs.Contains(d.OriginalInvoiceRefNo)).ToListAsync();
        return Results.Ok(notes);
    }
    var allNotes = await db.DebitNotes.ToListAsync();
    return Results.Ok(allNotes);
});

// 4.10 Create Debit Note
app.MapPost("/api/debitnotes", async (HttpContext context, AppDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(context.Request.Body);
    var root = doc.RootElement;

    var note = new DebitNote
    {
        NoteRefNo = root.GetProperty("noteRefNo").GetString() ?? "",
        OriginalInvoiceRefNo = root.GetProperty("originalInvoiceRefNo").GetString() ?? "",
        Date = DateTime.TryParse(root.GetProperty("date").GetString(), out var dateVal) ? dateVal : DateTime.Now,
        BusinessName = root.GetProperty("businessName").GetString() ?? "",
        NTN = root.GetProperty("ntn").GetString() ?? "",
        Province = root.GetProperty("province").GetString() ?? "",
        Reason = root.GetProperty("reason").GetString() ?? "",
        Amount = root.GetProperty("amount").GetDouble(),
        Status = "Approved"
    };

    if (await db.DebitNotes.AnyAsync(d => d.NoteRefNo == note.NoteRefNo))
        return Results.Json(new { error = "This debit note number already exists." }, statusCode: 409);

    db.DebitNotes.Add(note);

    if (root.TryGetProperty("items", out var itemsElement) && itemsElement.ValueKind == JsonValueKind.Array)
    {
        var itemsList = itemsElement.EnumerateArray().Select(el => new InvoiceItem
        {
            InvoiceRefNo = note.NoteRefNo,
            ItemName = el.GetProperty("itemName").GetString() ?? "",
            HSCode = el.GetProperty("hsCode").GetString() ?? "",
            Quantity = el.GetProperty("quantity").GetInt32(),
            Price = el.GetProperty("price").GetDouble(),
            TaxRate = 18,
            Discount = el.TryGetProperty("discount", out var dProp) ? dProp.GetDouble() : 0.0,
            FurtherTax = el.TryGetProperty("furtherTax", out var fProp) ? fProp.GetDouble() : 0.0
        }).ToList();
        
        db.InvoiceItems.AddRange(itemsList);
    }

    await db.SaveChangesAsync();
    return Results.Ok(note);
});

// 4.11 Legal validation rules (JSON for frontend)
app.MapGet("/api/validation/rules", async (AppDbContext db) =>
{
    var rules = await db.ErrorCodes
        .Select(e => new { code = e.MessageCode, type = e.MessageType, description = e.MessageDesc })
        .ToListAsync();
    return Results.Ok(new { rules, source = "FBR ErrorCodes JSON" });
});

// 4.12 View Transactions — Aggregation from Record
app.MapGet("/api/transactions/aggregate", async (string? username, AppDbContext db) =>
{
    var query = db.Invoices.AsQueryable();
    if (!string.IsNullOrWhiteSpace(username))
        query = query.Where(i => i.Username == username);

    var list = await query.OrderByDescending(i => i.Date).ToListAsync();

    var transactions = list.Select(i => new
    {
        i.InvoiceRefNo,
        i.InvoiceType,
        i.Date,
        i.BusinessName,
        i.Status,
        i.GrandTotal,
        i.NTN,
        i.Username
    }).ToList();

    return Results.Ok(new
    {
        totalCount = list.Count,
        saleCount = list.Count(i => i.InvoiceType == "Sale"),
        purchaseCount = list.Count(i => i.InvoiceType == "Purchase"),
        totalSalesAmount = list.Where(i => i.InvoiceType == "Sale").Sum(i => i.GrandTotal),
        totalPurchaseAmount = list.Where(i => i.InvoiceType == "Purchase").Sum(i => i.GrandTotal),
        draftCount = list.Count(i => i.Status == "Draft"),
        submittedCount = list.Count(i => i.Status == "Submitted"),
        approvedCount = list.Count(i => i.Status == "Approved"),
        byMonth = list
            .GroupBy(i => new { i.Date.Year, i.Date.Month })
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
            .Select(g => new
            {
                label = $"{g.Key.Year}-{g.Key.Month:D2}",
                sales = g.Where(x => x.InvoiceType == "Sale").Sum(x => x.GrandTotal),
                purchases = g.Where(x => x.InvoiceType == "Purchase").Sum(x => x.GrandTotal),
                count = g.Count()
            }),
        transactions
    });
});

// 4.13 View Transaction Details — Query Record
app.MapGet("/api/transactions/details", async (string refNo, string? username, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(refNo))
        return Results.BadRequest(new { error = "Invoice reference required." });

    var inv = await db.Invoices.FirstOrDefaultAsync(i =>
        i.InvoiceRefNo == refNo &&
        (string.IsNullOrWhiteSpace(username) || i.Username == username));

    if (inv == null)
        return Results.NotFound(new { error = "Transaction not found in database." });

    var items = await db.InvoiceItems.Where(x => x.InvoiceRefNo == refNo).ToListAsync();

    var jsonPayload = new
    {
        inv.InvoiceRefNo,
        inv.Date,
        inv.Username,
        inv.InvoiceType,
        inv.BusinessName,
        inv.NTN,
        inv.CNIC,
        inv.Province,
        inv.Address,
        inv.Status,
        inv.Subtotal,
        inv.GST,
        inv.FurtherTax,
        inv.GrandTotal,
        inv.IRN,
        items = items.Select(x => new { x.ItemName, x.HSCode, x.Quantity, x.Price, x.TaxRate, x.Discount, x.FurtherTax })
    };

    return Results.Ok(new { invoice = inv, items, jsonPayload });
});

// SPA fallback — must be after all /api routes
app.MapFallbackToFile("index.html");

try
{
    app.Run();
}
catch (Exception ex) when (ex.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
    || (ex.InnerException?.Message?.Contains("address already in use", StringComparison.OrdinalIgnoreCase) ?? false))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine();
    Console.WriteLine("ERROR: Port 5000 is already in use.");
    Console.WriteLine("Fix: Double-click STOP-SERVER.bat, wait 3 seconds, then F5 again.");
    Console.WriteLine("     Or close other FbrInvoicing / dotnet windows.");
    Console.ResetColor();
    Environment.Exit(1);
}