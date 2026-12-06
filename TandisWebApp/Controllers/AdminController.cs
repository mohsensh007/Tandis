using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TandisWebApp.Attributes;
using TandisWebApp.DTOs;
using TandisWebApp.Services;

namespace TandisWebApp.Controllers
{
    public class AdminController : Controller
    {
        private readonly AdminAuthService _auth;
        private readonly AdminReportService _reports;
        private readonly MessageService _messages;
        private readonly ProfileService _profile;
        private readonly ClubRuleService _rules;
        private readonly PanelSettingsService _panel;
        private readonly DeskPermissionService _deskPerms;

        private short? CurrentAdminUserID
        {
            get
            {
                var value = User.FindFirst("UserID")?.Value
                         ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                return short.TryParse(value, out var id) ? id : (short?)null;
            }
        }

        public AdminController(AdminAuthService auth, AdminReportService reports, MessageService message, ProfileService profile,
                               ClubRuleService rules, PanelSettingsService panel, DeskPermissionService deskPerms)
        {
            _auth = auth;
            _reports = reports;
            _messages = message;
            _profile = profile;
            _rules = rules;
            _panel = panel;
            _deskPerms = deskPerms;
        }

        private short AdminShiftID => User.GetAdminShiftID();

        // ============================================================
        //  Views - need admin auth
        // ============================================================

        [AdminAuthorize]
        [HttpGet]
        public IActionResult Index() => View();

        // ✅ بخش «QR باشگاه شما» — QR دائمی، فقط برای مدیر
        [AdminAuthorize]
        [HttpGet]
        public IActionResult ClubQr()
        {
            ViewData["Title"] = "QR باشگاه شما";
            return View("~/Views/QRCode/QrDisplay.cshtml");
        }

        // ============================================================
        //  تنظیمات پنل: نمایش کارت‌ها و بخش‌های چاپ فیش در میز خدمات
        // ============================================================
        // ✅ «تنظیمات»: صفحهٔ فهرست تنظیمات — از اینجا به هر بخش تنظیمات می‌رود
        [AdminAuthorize]
        [HttpGet]
        public IActionResult Settings()
        {
            ViewData["Title"] = "تنظیمات";
            return View();
        }

        /// <summary>صفحهٔ تنظیمات پنل حذف شده و تنظیمات به «دسترسی پرسنل میز خدمات» منتقل شده است.</summary>
        [AdminAuthorize]
        [HttpGet]
        public IActionResult PanelSettings() => RedirectToAction("DeskStaff");

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/PanelSettings")]
        public IActionResult PanelSettingsApi()
        {
            var settings = _panel.Get();
            return Ok(new
            {
                success = true,
                data = settings,
                items = PanelSettingsService.Items.Select(i => new { i.Key, i.Title, i.Icon })
            });
        }

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/PanelSettings")]
        public IActionResult SavePanelSettings([FromBody] PanelSettings? req)
        {
            if (req == null)
                return Ok(new { success = false, message = "درخواست نامعتبر است" });

            _panel.Save(req);
            return Ok(new { success = true, message = "تنظیمات پنل ذخیره شد" });
        }

        // ============================================================
        //  دسترسی کاربران میز خدمات + تخصیص POS
        // ============================================================
        [AdminAuthorize]
        [HttpGet]
        public IActionResult DeskStaff()
        {
            ViewData["Title"] = "دسترسی پرسنل میز خدمات";
            return View();
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/DeskStaff")]
        public async Task<IActionResult> DeskStaffApi()
        {
            var staff = await _deskPerms.GetStaffAsync();
            var rows = new List<object>();
            foreach (var s in staff)
            {
                var p = await _deskPerms.GetAsync(s.UserID);
                rows.Add(new
                {
                    s.UserID,
                    s.UserName,
                    s.FullName,
                    s.IsActive,
                    s.ShiftID,
                    allowedOps = p.AllowedOps,
                    deskCards = p.DeskCards,
                    deskPrint = p.DeskPrint,
                    sessionSeconds = p.SessionSeconds,
                    posId = p.PosID,
                    isDefault = p.IsDefault
                });
            }

            return Ok(new
            {
                success = true,
                staff = rows,
                operations = PanelSettingsService.Items.Select(i => new { i.Key, i.Title, i.Icon }),
                posDevices = await _deskPerms.GetPosDevicesAsync(),
                sessionSeconds = new
                {
                    min = PanelSettingsService.MinUserSessionSeconds,
                    max = PanelSettingsService.MaxUserSessionSeconds,
                    @default = _panel.Get().UserSessionSeconds
                }
            });
        }

        public class DeskStaffSaveReq
        {
            public short UserID { get; set; }
            public List<string>? AllowedOps { get; set; }
            public List<string>? DeskCards { get; set; }
            public List<string>? DeskPrint { get; set; }
            public int? SessionSeconds { get; set; }
            public byte? PosID { get; set; }
        }

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/DeskStaff/Save")]
        public async Task<IActionResult> SaveDeskStaffApi([FromBody] DeskStaffSaveReq? req)
        {
            if (req == null || req.UserID <= 0)
                return Ok(new { success = false, message = "درخواست نامعتبر است" });

            var (ok, msg) = await _deskPerms.SaveAsync(req.UserID, req.AllowedOps, req.PosID,
                req.DeskCards ?? req.AllowedOps, req.DeskPrint, req.SessionSeconds);
            return Ok(new { success = ok, message = msg });
        }

        [AdminAuthorize]
        [HttpGet]
        public IActionResult TrafficReport() => View();

        [AdminAuthorize]
        [HttpGet]
        public IActionResult RegisterReport() => View();


        [AdminAuthorize]
        [HttpGet]
        public IActionResult FinanceReport() => View();

        [AdminAuthorize]
        [HttpGet]
        public IActionResult TicketSalesReport() => View();

        [AdminAuthorize]
        [HttpGet]
        public IActionResult ServicesReport() => View();

        [AdminAuthorize]
        [HttpGet]
        public IActionResult GuestSessionReport() => View();

        [AdminAuthorize]
        [HttpGet]
        public IActionResult ExpenseReport() => View();

        // ============================================================
        //  صفحه نمودارها (سبک Twitch) + API سری‌زمانی
        // ============================================================

        [AdminAuthorize]
        [HttpGet]
        [Route("Admin/Charts")]
        public IActionResult Charts()
        {
            ViewData["Title"] = "نمودارها";
            return View();
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/ChartSeries")]
        public async Task<IActionResult> ChartSeriesApi(string period = "day", int offset = 0)
        {
            var data = await _reports.GetChartSeriesAsync(AdminShiftID, period, offset);
            return Ok(new { success = true, data });
        }

        // ============================================================
        //  API — احراز هویت مدیر (با قفل + پیام عمومی)
        // ============================================================

        [HttpPost]
        [Route("api/Admin/Login")]
        [AllowAnonymous]
        public async Task<IActionResult> LoginApi([FromBody] AdminLoginRequest req)
        {
            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
            var result = await _auth.LoginAsync(req, ip);

            if (!result.Success)
                return Ok(result);

            Response.Cookies.Delete("X-Access-Token");

            Response.Cookies.Append("X-Admin-Token", result.Data!.Token, new CookieOptions
            {
                HttpOnly = true,
                Secure = false,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddHours(24)
            });

            return Ok(result);
        }

        // ============================================================
        //  تغییر رمز عبور ادمین (با DTO خودت: OldPassword + ConfirmPassword)
        // ============================================================

      

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/ChangePassword")]
        public async Task<IActionResult> ChangePasswordApi([FromBody] ChangePasswordRequest req)
        {
            if (req == null || string.IsNullOrWhiteSpace(req.OldPassword) ||
                string.IsNullOrWhiteSpace(req.NewPassword))
            {
                return Ok(new { success = false, message = "رمز قدیم و جدید را وارد کنید." });
            }

            // ✅ چک کردن مطابقت رمز جدید و تکرار (علاوه بر [Compare] که روی ModelState کار می‌کنه)
            if (req.NewPassword != req.ConfirmPassword)
            {
                return Ok(new { success = false, message = "رمز جدید و تکرار آن مطابقت ندارد." });
            }

            var uid = CurrentAdminUserID;
            if (uid == null)
                return Ok(new { success = false, message = "شناسه کاربر یافت نشد." });

            var (ok, msg) = await _auth.ChangePasswordAsync(uid.Value, req.OldPassword, req.NewPassword, req.ConfirmPassword);
            return Ok(new { success = ok, message = msg });
        }

        // ============================================================
        //  خروج مدیر
        // ============================================================

        [AdminAuthorize]
        [HttpGet]
        [Route("Admin/Logout")]
        public IActionResult Logout()
        {
            Response.Cookies.Delete("X-Admin-Token");
            Response.Cookies.Delete("X-Access-Token");
            return RedirectToAction("Login", "Account");
        }

        // ============================================================
        //  API — گزارش‌ها
        // ============================================================

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/TrafficReport")]
        public async Task<IActionResult> TrafficReportApi(
            string? from,
            string? to,
            int page = 1,
            int pageSize = 50,
            string? search = null,
            string? sort = null,
            string? direction = "desc")
        {
            var response = await _reports.GetTrafficReportAsync(
                AdminShiftID,
                from,
                to,
                page,
                pageSize,
                search,
                sort,
                direction,
                HttpContext.RequestAborted);

            return Ok(new
            {
                success = true,
                data = response.Data,
                summary = response.Summary,
                page = response.Page,
                pageSize = response.PageSize,
                totalPages = response.TotalPages,
                hasPrevious = response.HasPrevious,
                hasNext = response.HasNext
            });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/TrafficReport/Export")]
        public async Task<IActionResult> TrafficReportExportApi(
            string? from,
            string? to,
            string? search = null,
            string? sort = null,
            string? direction = "desc")
        {
            Response.ContentType = "text/csv; charset=utf-8";
            Response.Headers["Content-Disposition"] = "attachment; filename*=UTF-8''traffic-report.csv";

            await Response.WriteAsync("\uFEFF");
            await Response.WriteAsync(string.Join(",", new[]
            {
                Csv("نام"), Csv("کد عضویت"), Csv("تاریخ ورود"), Csv("ساعت ورود"),
                Csv("تاریخ خروج"), Csv("ساعت خروج"), Csv("کمد"), Csv("نوع"), Csv("توضیحات")
            }) + "\r\n");

            await foreach (var row in _reports.StreamTrafficReportAsync(
                AdminShiftID,
                from,
                to,
                search,
                sort,
                direction,
                HttpContext.RequestAborted))
            {
                await Response.WriteAsync(string.Join(",", new[]
                {
                    Csv(row.PersonName),
                    Csv(row.MemberCode),
                    Csv(row.EntryDate),
                    Csv(row.EntryTime),
                    Csv(row.ExitDate),
                    Csv(row.ExitTime),
                    Csv(row.BoxID?.ToString()),
                    Csv(row.IsGuest == true ? "مهمان" : "ورزشکار"),
                    Csv(row.EntryDesc)
                }) + "\r\n");
            }

            return new EmptyResult();
        }

        private static string Csv(string? value)
            => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/RegisterReport")]
        public async Task<IActionResult> RegisterReportApi(string? from, string? to, string mode = "both")
        {
            var response = await _reports.GetRegisterReportAsync(AdminShiftID, from, to, mode);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }


        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/FinanceReport")]
        public async Task<IActionResult> FinanceReportApi(string? from, string? to)
        {
            var response = await _reports.GetFinanceReportAsync(AdminShiftID, from, to);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/TicketSalesReport")]
        public async Task<IActionResult> TicketSalesReportApi(string? from, string? to)
        {
            var response = await _reports.GetTicketSalesReportAsync(AdminShiftID, from, to);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/ServicesReport")]
        public async Task<IActionResult> ServicesReportApi(string? from, string? to)
        {
            var response = await _reports.GetServicesReportAsync(AdminShiftID, from, to);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/GuestSessionReport")]
        public async Task<IActionResult> GuestSessionReportApi(string? from, string? to)
        {
            var response = await _reports.GetGuestSessionReportAsync(AdminShiftID, from, to);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/ExpenseReport")]
        public async Task<IActionResult> ExpenseReportApi(string? from, string? to)
        {
            var response = await _reports.GetExpenseReportAsync(AdminShiftID, from, to);
            return Ok(new { success = true, data = response.Data, summary = response.Summary });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/DashboardStats")]
        public async Task<IActionResult> DashboardStatsApi(string period = "day")
        {
            var stats = await _reports.GetDashboardStatsAsync(AdminShiftID, period);
            return Ok(new { success = true, data = stats });
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/InsideList")]
        public async Task<IActionResult> InsideListApi()
        {
            var list = await _reports.GetInsideListAsync(AdminShiftID);
            return Ok(new { success = true, data = list });
        }

        // ============================================================
        //  API — پیام‌ها
        // ============================================================

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/Messages/Inbox")]
        public async Task<IActionResult> MessagesInboxApi()
            => Ok(new { success = true, data = await _messages.GetAdminInboxAsync(AdminShiftID) });

        /// <summary>✅ لیست پیام‌های ارسال‌شده توسط ادمین — جایگزین اینباکس (چون عضو فعلاً نمی‌تواند پیامی به ادمین بفرستد)</summary>
        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/Messages/Sent")]
        public async Task<IActionResult> MessagesSentApi()
            => Ok(new { success = true, data = await _messages.GetAdminSentAsync() });

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/Messages/UnreadCount")]
        public async Task<IActionResult> MessagesUnreadApi()
            => Ok(new { success = true, count = await _messages.GetAdminUnreadCountAsync(AdminShiftID) });

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Messages/Send")]
        public async Task<IActionResult> MessagesSendApi([FromBody] SendMessageRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Body))
                return Ok(new { success = false, message = "متن پیام خالی است" });
            await _messages.SendFromAdminAsync(CurrentAdminUserID, req);
            return Ok(new { success = true, message = "پیام با موفقیت ارسال شد" });
        }

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Messages/Reply")]
        public async Task<IActionResult> MessagesReplyApi([FromBody] ReplyMessageRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Body))
                return Ok(new { success = false, message = "متن پاسخ خالی است" });
            await _messages.ReplyAsync(CurrentAdminUserID, req);
            return Ok(new { success = true, message = "پاسخ ارسال شد" });
        }

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Messages/MarkSeen")]
        public async Task<IActionResult> MessagesMarkSeenApi([FromBody] long messageID)
        {
            await _messages.MarkSeenAsync(messageID);
            return Ok(new { success = true });
        }

        [AdminAuthorize]
        [Route("Admin/Messages")]
        public IActionResult Messages()
        {
            ViewData["Title"] = "پیام‌ها";
            return View();
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/Roles")]
        public async Task<IActionResult> RolesApi()
            => Ok(new { success = true, data = await _messages.GetRoleOptionsAsync() });

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/SportCategories")]
        public async Task<IActionResult> AdminSportCategoriesApi()
            => Ok(new { success = true, data = await _messages.GetSportOptionsAsync(AdminShiftID) });

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/SearchMember")]
        public async Task<IActionResult> SearchMemberApi(string q)
            => Ok(new { success = true, data = await _messages.SearchMembersAsync(AdminShiftID, q) });

        /// <summary>اعضای یک نقش (برای انتخاب گیرنده در مودال ارسال پیام) — صفحه‌ای</summary>
        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/MembersByRole")]
        public async Task<IActionResult> MembersByRoleApi(int roleID, string? q, int skip = 0, int take = 300)
        {
            var page = await _messages.GetMembersByRoleAsync(AdminShiftID, roleID, q, skip, take);
            return Ok(new { success = true, data = page.Items, total = page.Total, skip = page.Skip, hasMore = page.HasMore });
        }

        /// <summary>اعضای چند رشته ورزشی (برای انتخاب گیرنده در مودال ارسال پیام) — صفحه‌ای</summary>
        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/MembersBySports")]
        public async Task<IActionResult> MembersBySportsApi(string? sportIds, string? q, int skip = 0, int take = 300)
        {
            var ids = (sportIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s.Trim(), out var v) ? v : 0)
                .Where(v => v > 0)
                .Distinct()
                .ToList();

            var page = await _messages.GetMembersBySportsAsync(AdminShiftID, ids, q, skip, take);
            return Ok(new { success = true, data = page.Items, total = page.Total, skip = page.Skip, hasMore = page.HasMore });
        }

        /// <summary>ارسال پیام به اعضای تیک‌خورده (لیستی از MemberID)</summary>
        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Messages/SendToMembers")]
        public async Task<IActionResult> MessagesSendToMembersApi([FromBody] SendToManyRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Body))
                return Ok(new { success = false, message = "متن پیام خالی است" });
            if (req.MemberIDs == null || req.MemberIDs.Count == 0)
                return Ok(new { success = false, message = "هیچ گیرنده‌ای انتخاب نشده است" });

            var count = await _messages.SendToManyAsync(CurrentAdminUserID, req.Title, req.Body, req.MemberIDs);
            return Ok(new { success = true, message = $"پیام برای {count} نفر ارسال شد", count });
        }

        /// <summary>✅ ارسال به همهٔ افراد فیلترشده (نقش/رشته/تولد امروز + جستجوی داخل لیست)</summary>
        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Messages/SendToFilter")]
        public async Task<IActionResult> MessagesSendToFilterApi([FromBody] SendToFilterRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Body))
                return Ok(new { success = false, message = "متن پیام خالی است" });

            var count = await _messages.SendToFilterAsync(CurrentAdminUserID, req.Title, req.Body,
                AdminShiftID, req.Mode, req.RoleID, req.SportIDs, req.Q);

            if (count == 0)
                return Ok(new { success = false, message = "هیچ گیرنده‌ای با این فیلتر پیدا نشد" });

            return Ok(new { success = true, message = $"پیام برای {count} نفر ارسال شد", count });
        }

        /// <summary>اعضای متولدشده در روز جاری (برای فیلتر «تولد امروز»)</summary>
        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/MembersBornToday")]
        public async Task<IActionResult> MembersBornTodayApi(string? q, int skip = 0, int take = 300)
        {
            var page = await _messages.GetMembersBornTodayAsync(AdminShiftID, q, skip, take);
            return Ok(new { success = true, data = page.Items, total = page.Total, skip = page.Skip, hasMore = page.HasMore });
        }

        [AdminAuthorize]
        [Route("Admin/Messages/View/{messageID:long}")]
        public async Task<IActionResult> MessageView(long messageID)
        {
            await _messages.MarkSeenAsync(messageID);
            var msg = await _messages.GetMessageDetailAsync(messageID);
            if (msg == null) return RedirectToAction("Messages");
            return View(msg);
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("Admin/Face/{personID:int}")]
        public async Task<IActionResult> Face(int personID)
        {
            var bytes = await _profile.GetPersonFaceAsync(personID);
            if (bytes == null || bytes.Length == 0)
                return NotFound();

            Response.Headers["Cache-Control"] = "public, max-age=86400";
            return File(bytes, ProfileService.DetectImageType(bytes));
        }

        [AdminAuthorize]
        [HttpGet]
        public async Task<IActionResult> CoachMessages(string? from, string? to)
        {
            var shiftID = AdminShiftID;

            if (string.IsNullOrEmpty(from))
            {
                var pc = new System.Globalization.PersianCalendar();
                var thirtyDaysAgo = DateTime.Now.AddDays(-30);
                from = $"{pc.GetYear(thirtyDaysAgo):0000}/{pc.GetMonth(thirtyDaysAgo):00}/{pc.GetDayOfMonth(thirtyDaysAgo):00}";
            }
            if (string.IsNullOrEmpty(to))
            {
                var pc = new System.Globalization.PersianCalendar();
                var now = DateTime.Now;
                to = $"{pc.GetYear(now):0000}/{pc.GetMonth(now):00}/{pc.GetDayOfMonth(now):00}";
            }

            ViewBag.FromDate = from;
            ViewBag.ToDate = to;

            var model = await _reports.GetCoachStudentMessagesReportAsync(shiftID, from, to);
            return View(model);
        }
        [AdminAuthorize]
        [HttpGet]
        [Route("Admin/Reports")]
        public IActionResult Reports()
        {
            ViewData["Title"] = "گزارش‌ها";
            return View();
        }
        // ============================================================
        //  ✅ شرایط و تعهدات باشگاه (تنظیم توسط ادمین)
        // ============================================================

        [AdminAuthorize]
        [Route("Admin/Rules")]
        public IActionResult Rules()
        {
            ViewData["Title"] = "شرایط باشگاه";
            return View();
        }

        [AdminAuthorize]
        [HttpGet]
        [Route("api/Admin/Rules")]
        public async Task<IActionResult> RulesApi()
        {
            var text = await _rules.GetActiveRulesAsync();
            return Ok(new { success = true, data = text });
        }

        [AdminAuthorize]
        [HttpPost]
        [Route("api/Admin/Rules")]
        public async Task<IActionResult> SaveRulesApi([FromBody] AdminSaveRulesRequest req)
        {
            var uid = CurrentAdminUserID;
            var (ok, msg) = await _rules.SaveRulesAsync(req.RulesText ?? "", uid ?? 1);
            return Ok(new { success = ok, message = msg });
        }
    }
}
