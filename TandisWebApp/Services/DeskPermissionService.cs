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
        /// <summary>کارت‌های نمایش‌داده‌شده در پنل همین کاربر</summary>
        public List<string> DeskCards { get; set; } = new();
        /// <summary>بخش‌هایی که فیش آن‌ها برای همین کاربر چاپ می‌شود</summary>
        public List<string> DeskPrint { get; set; } = new();
        /// <summary>مدت نشست عضو برای همین کاربر (ثانیه)</summary>
        public int SessionSeconds { get; set; } = PanelSettingsService.DefaultUserSessionSeconds;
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
        private readonly PanelSettingsService _panel;
        private readonly ILogger<DeskPermissionService> _logger;
        private static bool _tableReady;

        public DeskPermissionService(FullSportDbContext db, PanelSettingsService panel, ILogger<DeskPermissionService> logger)
        {
            _db = db;
            _panel = panel;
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
END
IF COL_LENGTH(N'dbo.Sec_DeskSettings', N'DeskCards') IS NULL
    ALTER TABLE dbo.Sec_DeskSettings ADD DeskCards nvarchar(500) NULL;
IF COL_LENGTH(N'dbo.Sec_DeskSettings', N'DeskPrint') IS NULL
    ALTER TABLE dbo.Sec_DeskSettings ADD DeskPrint nvarchar(500) NULL;
IF COL_LENGTH(N'dbo.Sec_DeskSettings', N'SessionSeconds') IS NULL
    ALTER TABLE dbo.Sec_DeskSettings ADD SessionSeconds int NULL;");
                _tableReady = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ساخت جدول Sec_DeskSettings ناموفق بود");
                throw;
            }
        }

        private static List<string> ParseKeys(string? raw, IEnumerable<string> universe)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
            var set = universe as ICollection<string> ?? universe.ToList();
            return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                      .Where(k => set.Contains(k, StringComparer.OrdinalIgnoreCase))
                      .Select(k => k.ToLowerInvariant())
                      .Distinct(StringComparer.OrdinalIgnoreCase)
                      .ToList();
        }

        private static List<string> ParseOps(string? raw) => ParseKeys(raw, Ops);

        public async Task<DeskPermissionDto> GetAsync(short userID)
        {
            await EnsureTableAsync();
            var row = await _db.Sec_DeskSettings.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserID == userID);

            var defaults = _panel.Get();

            if (row == null)
                return new DeskPermissionDto
                {
                    UserID = userID,
                    AllowedOps = Ops.ToList(),
                    DeskCards = ParseKeys(string.Join(",", defaults.DeskCards), Ops),
                    DeskPrint = ParseKeys(string.Join(",", defaults.DeskPrint), Ops),
                    SessionSeconds = PanelSettingsService.ClampSeconds(defaults.UserSessionSeconds),
                    IsDefault = true
                };

            var ops = ParseOps(row.AllowedOps);

            // هر ستون که برای این کاربر ذخیره نشده باشد، از پیش‌فرض عمومی (صفحهٔ تنظیمات قبلی) می‌آید
            var cards = row.DeskCards == null
                ? ops
                : ParseKeys(row.DeskCards, Ops).Where(k => ops.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
            var print = row.DeskPrint == null
                ? ParseKeys(string.Join(",", defaults.DeskPrint), Ops)
                : ParseKeys(row.DeskPrint, Ops);

            return new DeskPermissionDto
            {
                UserID = row.UserID,
                AllowedOps = ops,
                DeskCards = cards,
                DeskPrint = print,
                SessionSeconds = PanelSettingsService.ClampSeconds(row.SessionSeconds ?? defaults.UserSessionSeconds),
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

        public async Task<(bool ok, string message)> SaveAsync(short userID, IEnumerable<string>? allowedOps, byte? posID,
            IEnumerable<string>? deskCards = null, IEnumerable<string>? deskPrint = null, int? sessionSeconds = null)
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

            // کارت‌های نمایش همان عملیات مجاز هستند؛ کارتی که دسترسی ندارد نمایش هم داده نمی‌شود
            var cards = (deskCards ?? clean)
                .Where(k => Ops.Contains(k, StringComparer.OrdinalIgnoreCase) && clean.Contains(k, StringComparer.OrdinalIgnoreCase))
                .Select(k => k.ToLowerInvariant())
                .Distinct()
                .ToList();

            var print = (deskPrint ?? Enumerable.Empty<string>())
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
            row.DeskCards = string.Join(",", cards);
            row.DeskPrint = string.Join(",", print);
            row.SessionSeconds = PanelSettingsService.ClampSeconds(sessionSeconds ?? PanelSettingsService.DefaultUserSessionSeconds);
            row.UpdateDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            await _db.SaveChangesAsync();

            return (true, "تنظیمات دسترسی ذخیره شد");
        }
    }
}
