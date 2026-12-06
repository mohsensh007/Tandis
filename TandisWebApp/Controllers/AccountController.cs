using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using TandisWebApp.DTOs;
using TandisWebApp.Services;

namespace TandisWebApp.Controllers
{
    public class AccountController : Controller
    {
        private readonly MemberAuthService _auth;
        private readonly CommonHelperService _helper;
        private readonly MessageService _messages;
        private readonly ClubRuleService _rules;
        private readonly MemberRegistrationService _register;
        private readonly FaceDeviceService _face;
        private readonly DeskPermissionService _deskPerms;

        public AccountController(MemberAuthService auth, CommonHelperService helper, MessageService messages, ClubRuleService rules, MemberRegistrationService register, FaceDeviceService face, DeskPermissionService deskPerms)
        {
            _auth = auth;
            _helper = helper;
            _messages = messages;
            _rules = rules;
            _register = register;
            _face = face;
            _deskPerms = deskPerms;
        }

        /// <summary>ثبت‌نام از میز خدمات فقط اگر «ثبت‌نام» برای همان کارشناس مجاز باشد</summary>
        private async Task<bool> DeskRegisterDeniedAsync()
        {
            if (User.FindFirstValue("DeskAccess") != "true") return false;
            if (!short.TryParse(User.FindFirstValue("UserID"), out var uid)) return true;
            return !await _deskPerms.IsAllowedAsync(uid, "register");
        }

        // ============================================================
        // Views
        // ============================================================

        /// <summary>صفحه لاگین</summary>
        [EnableRateLimiting("login")]
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl ?? "/Home";

            // PWA (افزودن به صفحهٔ اصلی) با /Account/Login باز می‌شود؛ اگر کوکی معتبر
            // روی دستگاه هست، کاربر مستقیم به پنل خودش می‌رود و صفحهٔ ورود دوباره نشان داده نمی‌شود.
            if (string.IsNullOrEmpty(returnUrl) && User.Identity?.IsAuthenticated == true)
            {
                if (User.FindFirstValue("IsAdmin") == "true")
                    return Redirect("/Admin");

                var memberId = User.FindFirstValue("MemberID");
                if (!string.IsNullOrEmpty(memberId) && memberId != "0")
                {
                    var roleId = User.FindFirstValue("RoleID");
                    return Redirect(roleId == "2" ? "/Coach" : "/Home");
                }
            }

            return View();
        }

        /// <summary>خروج</summary>
        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Logout()
        {
            // حذف هر دو کوکی تا session کاملاً پاک شود
            Response.Cookies.Delete("X-Access-Token");
            Response.Cookies.Delete("X-Admin-Token");
            Response.Cookies.Delete("X-Session-Exp");
            return RedirectToAction("Login");
        }

        // ============================================================
        // API
        // ============================================================

        /// <summary>ورود با کد ملی و رمز</summary>
        [HttpPost]
        [Route("api/Account/Login")]
        public async Task<IActionResult> LoginApi([FromBody] LoginRequest req, string? returnUrl = null)
        {
            var result = await _auth.LoginAsync(req);
            if (!result.Success)
                // اعتبارنامه نادرست یک نتیجه معمولی در جریان ورود است؛
                // ۲۰۰ برگردان تا frontend بتواند پیام واقعی result را نمایش دهد
                // و خطای کاذب 400 در console ایجاد نشود.
                return Ok(result);

            // حذف کوکی ادمین (اگر کاربر قبلاً به‌عنوان مدیر وارد شده بوده)
            // تا توکن عضو اولویت پیدا کند و Session مدیر با عضو تداخل نکند.
            Response.Cookies.Delete("X-Admin-Token");

            // ورود عادی (کوکی ۲۴ ساعته) — نشست موقت/شمارنده مخصوص پنل میز خدمات است، نه پنل عضو
            Response.Cookies.Delete("X-Session-Exp");
            Response.Cookies.Append("X-Access-Token", result.Data!.Token, new CookieOptions
            {
                HttpOnly = true,
                Secure = false, // در production true کنید
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddHours(24)
            });

            // ✅ ریدایرکت پیش‌فرض بر اساس نقش: مربی → پنل مربی، بقیه → پنل عضو
            // (returnUrl واقعی مثل لینک QR یا صفحه محافظت‌شده، اولویت داره)
            var defaultUrl = result.Data!.RoleID == 2 ? "/Coach" : "/Home";
            result.Data.ReturnUrl = string.IsNullOrEmpty(returnUrl) || returnUrl == "/Home"
                ? defaultUrl
                : returnUrl;
            return Ok(result);
        }

        /// <summary>
        /// صفحه ثبت‌نام عضو جدید (ویزارد)
        /// desk=1 → ثبت‌نام از «میز خدمات»؛ بعد از پایان به همان پنل ۵ کارتی برمی‌گردد (نه لاگین).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Register(string? desk = null)
        {
            // ?desk=1 یعنی ثبت‌نام از میز خدمات → «بازگشت» باید به /Desk برود، نه صفحهٔ ورود
            var deskMode = !string.IsNullOrWhiteSpace(desk)
                && (desk == "1" || string.Equals(desk, "true", StringComparison.OrdinalIgnoreCase));

            if (deskMode && await DeskRegisterDeniedAsync())
                return Redirect("/Desk");

            ViewData["DeskMode"] = deskMode;
            return View();
        }

        /// <summary>متن شرایط باشگاه (عمومی — برای صفحه ثبت‌نام)</summary>
        [HttpGet]
        [Route("api/Account/ClubRules")]
        public async Task<IActionResult> ClubRulesApi()
        {
            var text = await _rules.GetActiveRulesAsync();
            return Ok(new { success = true, data = text });
        }
        /// <summary>ثبت‌نام عضو جدید (مرحله نهایی)</summary>
        [HttpPost]
        [Route("api/Account/Register")]
        public async Task<IActionResult> RegisterApi([FromBody] RegisterMemberRequest req)
        {
            if (await DeskRegisterDeniedAsync())
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "دسترسی به ثبت‌نام برای شما غیرفعال است" });

            var result = await _register.RegisterAsync(req);
            return Ok(new { success = result.Success, message = result.Message, data = result.Data });
        }

        /// <summary>ارسال دستور «ثبت چهره» به دستگاه تشخیص چهره (مرحله بعد از ثبت‌نام)</summary>
        [HttpPost]
        [Route("api/Account/SendFaceCommand")]
        public async Task<IActionResult> SendFaceCommandApi([FromBody] FaceCommandRequest req)
        {
            var result = await _face.SendFaceCaptureAsync(req.MemberID);
            return Ok(new { success = result.Success, message = result.Message, data = result.Data });
        }

        /// <summary>بررسی وضعیت ثبت چهره عضو (برای اطمینان از ثبت موفق چهره)</summary>
        [HttpGet]
        [Route("api/Account/FaceStatus")]
        public async Task<IActionResult> FaceStatusApi(int memberID)
        {
            var result = await _face.GetFaceStatusAsync(memberID);
            return Ok(new { success = result.Success, message = result.Message, data = result.Data });
        }

        /// <summary>تغییر رمز عبور</summary>
        [Authorize]
        [HttpPost]
        [Route("api/Account/ChangePassword")]
        public async Task<IActionResult> ChangePasswordApi([FromBody] ChangePasswordRequest req)
        {
            var memberID = int.Parse(User.FindFirstValue("MemberID") ?? "0");
            var result = await _auth.ChangePasswordAsync(memberID, req);
            if (!result.Success)
                return BadRequest(result);
            return Ok(result);
        }
        private Task<(int memberID, int roleID)> GetCurrentMemberAsync()
        => _messages.ResolveCurrentMemberAsync(
        User.FindFirst("MemberID")?.Value
            ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
        User.Identity?.Name);


        [Authorize]
        [HttpGet]
        [Route("api/Account/Messages")]
        public async Task<IActionResult> MyMessagesApi()
        {
            var (memberID, roleID) = await GetCurrentMemberAsync();
            if (memberID == 0) return Ok(new { success = false, message = "عضو پیدا نشد" });
            return Ok(new { success = true, data = await _messages.GetAllMemberMessagesAsync(memberID, roleID) });
        }

        [Authorize]
        [HttpGet]
        [Route("api/Account/Messages/UnreadCount")]
        public async Task<IActionResult> MyUnreadApi()
        {
            var (memberID, roleID) = await GetCurrentMemberAsync();
            if (memberID == 0) return Ok(new { success = true, count = 0 });
            return Ok(new { success = true, count = await _messages.GetMemberUnreadCountAsync(memberID, roleID) });
        }

        [Authorize]
        [HttpPost]
        [Route("api/Account/Messages/Read")]
        public async Task<IActionResult> MarkReadApi([FromBody] long messageID)
        {
            var (memberID, _) = await GetCurrentMemberAsync();
            if (memberID == 0) return Ok(new { success = false });
            await _messages.MarkReadAsync(messageID, memberID);
            return Ok(new { success = true });
        }

        /// <summary>
        /// ارسال پیام عضو به مدیریت
        /// ⛔ محدودسازی پیام‌رسانی (غیرفعال شده — فقط کامنت شده، حذف نشده):
        /// فقط ادمین اجازه‌ی ارسال پیام دارد؛ عضو دیگر نمی‌تواند به مدیریت پیام بفرستد.
        /// برای فعال‌سازی دوباره کافی است کامنت /* */ زیر برداشته شود.
        /// </summary>
        /*
        [Authorize]
        [HttpPost]
        [Route("api/Account/Messages/Send")]
        public async Task<IActionResult> SendToAdminApi([FromBody] SendMessageRequest req)
        {
            var (memberID, _) = await GetCurrentMemberAsync();
            if (memberID == 0) return Ok(new { success = false, message = "عضو پیدا نشد" });
            if (string.IsNullOrWhiteSpace(req.Body))
                return Ok(new { success = false, message = "متن پیام خالی است" });
            await _messages.SendFromMemberAsync(memberID, req.Title, req.Body);
            return Ok(new { success = true, message = "پیام شما برای مدیریت ارسال شد" });
        }
        */
    }
}
