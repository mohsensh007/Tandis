using Microsoft.EntityFrameworkCore;
using TandisWebApp.Data;
using TandisWebApp.Models;

namespace TandisWebApp.Services
{
    public class DeskStaffDto
    {
        public short UserID { get; set; }
        public string UserName { get; set; } = "";
        public string FullName { get; set; } = "";
        public bool IsActive { get; set; }
        public short? ShiftID { get; set; }
    }

    public class DeskPermissionDto
    {
        public short UserID { get; set; }
        public List<string> AllowedOps { get; set; } = new();
        public byte? PosID { get; set; }
        /// <summary>true یعنی هنوز تنظیمی ذخیره نشده و پیش‌فرض «همه مجاز» اعمال است</summary>
        public bool IsDefault { get; set; }
    }

    public class PosDeviceDto
    {
        public byte PosID { get; set; }
        public string PosName { get; set; } = "";
        public string? PosIPaddrss { get; set; }
        public string? Psp { get; set; }
    }

    /// <summary>
    /// مدیریت متمرکز دسترسی کاربران میز خدمات و تخصیص دستگاه POS.
    /// ذخیره در جدول دیتابیس Sec_DeskSettings (پایدار پس از ری‌استارت).
    /// </summary>
    public class DeskPermissionService
    {
        /// <summary>کلیدهای عملیات = همان کلیدهای کارت‌های میز خدمات</summary>
        public static readonly string[] Ops = PanelSettingsService.Items.Select(i => i.Key).ToArray();

        private readonly FullSportDbContext _db;
        private readonly ILogger<DeskPermissionService> _logger;
        private static bool _tableReady;

        public DeskPermissionService(FullSportDbContext db, ILogger<DeskPermissionService> logger)
        {
            _db = db;
            _logger = logger;
        }

        /// <summary>ساخت جدول تنظیمات در اولین استفاده (idempotent، بدون نیاز به migration)</summary>
        public async Task EnsureTableAsync()
        {
            if (_tableReady) return;
            try
            {
                await _db.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.Sec_DeskSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Sec_DeskSettings
    (
        UserID     smallint      NOT NULL CONSTRAINT PK_Sec_DeskSettings PRIMARY KEY,
        PosID      tinyint       NULL,
        AllowedOps nvarchar(500) NULL,
        UpdateDate nvarchar(20)  NULL
    );
END");
                _tableReady = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ساخت جدول Sec_DeskSettings ناموفق بود");
                throw;
            }
        }

        private static List<string> ParseOps(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
            return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                      .Where(k => Ops.Contains(k, StringComparer.OrdinalIgnoreCase))
                      .Distinct(StringComparer.OrdinalIgnoreCase)
                      .ToList();
        }

        public async Task<DeskPermissionDto> GetAsync(short userID)
        {
            await EnsureTableAsync();
            var row = await _db.Sec_DeskSettings.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserID == userID);

            if (row == null)
                return new DeskPermissionDto { UserID = userID, AllowedOps = Ops.ToList(), IsDefault = true };

            return new DeskPermissionDto
            {
                UserID = row.UserID,
                AllowedOps = ParseOps(row.AllowedOps),
                PosID = row.PosID,
                IsDefault = false
            };
        }

        /// <summary>بررسی سرور‌ی دسترسی؛ کاربر بدون تنظیم = همهٔ عملیات مجاز</summary>
        public async Task<bool> IsAllowedAsync(short userID, string op)
        {
            if (string.IsNullOrWhiteSpace(op)) return false;
            var p = await GetAsync(userID);
            return p.AllowedOps.Contains(op, StringComparer.OrdinalIgnoreCase);
        }

        public async Task<byte?> GetPosIdAsync(short userID)
        {
            await EnsureTableAsync();
            return await _db.Sec_DeskSettings.AsNoTracking()
                .Where(x => x.UserID == userID)
                .Select(x => x.PosID)
                .FirstOrDefaultAsync();
        }

        public async Task<List<DeskStaffDto>> GetStaffAsync()
        {
            await EnsureTableAsync();

            var users = await _db.Sec_Users.AsNoTracking()
                .Where(u => u.IsAdmin != true)
                .OrderBy(u => u.UserName)
                .Select(u => new { u.UserID, u.UserName, u.PersonID, u.IsActive, u.ShiftID })
                .ToListAsync();

            var personIds = users.Where(u => u.PersonID != null).Select(u => u.PersonID!.Value).ToList();
            var persons = personIds.Count == 0
                ? new Dictionary<int, string>()
                : await _db.Gen_Persons.AsNoTracking()
                    .Where(p => personIds.Contains(p.PersonID))
                    .ToDictionaryAsync(p => p.PersonID, p => p.FullName ?? ((p.FirstName ?? "") + " " + (p.LastName ?? "")).Trim());

            return users.Select(u => new DeskStaffDto
            {
                UserID = u.UserID,
                UserName = u.UserName ?? ("کاربر " + u.UserID),
                FullName = u.PersonID != null && persons.TryGetValue(u.PersonID.Value, out var n) && !string.IsNullOrWhiteSpace(n)
                           ? n
                           : (u.UserName ?? ("کاربر " + u.UserID)),
                IsActive = u.IsActive == true,
                ShiftID = u.ShiftID
            }).ToList();
        }

        public async Task<List<PosDeviceDto>> GetPosDevicesAsync()
        {
            return await _db.Gen_PosTbls.AsNoTracking()
                .OrderBy(p => p.PosID)
                .Select(p => new PosDeviceDto
                {
                    PosID = p.PosID,
                    PosName = p.PosName ?? ("دستگاه " + p.PosID),
                    PosIPaddrss = p.PosIPaddrss,
                    Psp = p.Psp
                })
                .ToListAsync();
        }

        public async Task<(bool ok, string message)> SaveAsync(short userID, IEnumerable<string>? allowedOps, byte? posID)
        {
            await EnsureTableAsync();

            var exists = await _db.Sec_Users.AsNoTracking().AnyAsync(u => u.UserID == userID && u.IsAdmin != true);
            if (!exists)
                return (false, "کاربر میز خدمات یافت نشد");

            if (posID != null)
            {
                var posExists = await _db.Gen_PosTbls.AsNoTracking().AnyAsync(p => p.PosID == posID.Value);
                if (!posExists)
                    return (false, "دستگاه POS انتخاب‌شده در سیستم ثبت نشده است");
            }

            var clean = (allowedOps ?? Enumerable.Empty<string>())
                .Where(k => Ops.Contains(k, StringComparer.OrdinalIgnoreCase))
                .Select(k => k.ToLowerInvariant())
                .Distinct()
                .ToList();

            var row = await _db.Sec_DeskSettings.FirstOrDefaultAsync(x => x.UserID == userID);
            if (row == null)
            {
                row = new Sec_DeskSetting { UserID = userID };
                _db.Sec_DeskSettings.Add(row);
            }

            row.PosID = posID;
            row.AllowedOps = string.Join(",", clean);
            row.UpdateDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            await _db.SaveChangesAsync();

            return (true, "تنظیمات دسترسی ذخیره شد");
        }
    }
}
