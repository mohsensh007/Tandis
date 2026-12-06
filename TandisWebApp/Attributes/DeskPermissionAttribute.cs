using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TandisWebApp.Services;

namespace TandisWebApp.Attributes
{
    /// <summary>
    /// اجبار دسترسی سرور‌ی برای عملیات میز خدمات.
    /// اگر کاربر هیچ‌کدام از عملیات‌های داده‌شده را نداشته باشد، درخواست رد می‌شود
    /// (پاسخ 403 برای API و ریدایرکت برای صفحات).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public class DeskPermissionAttribute : Attribute, IAsyncAuthorizationFilter
    {
        private readonly string[] _ops;

        public DeskPermissionAttribute(params string[] ops)
        {
            _ops = ops ?? Array.Empty<string>();
        }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var user = context.HttpContext.User;
            if (user.Identity?.IsAuthenticated != true)
                return; // [Authorize] پایه پاسخ می‌دهد

            if (user.FindFirstValue("DeskAccess") != "true")
                return; // DeskAuthorize پایه پاسخ می‌دهد

            if (!short.TryParse(user.FindFirstValue("UserID"), out var userId))
            {
                Deny(context);
                return;
            }

            var svc = context.HttpContext.RequestServices.GetRequiredService<DeskPermissionService>();
            foreach (var op in _ops)
            {
                if (await svc.IsAllowedAsync(userId, op))
                    return;
            }

            Deny(context);
        }

        private static void Deny(AuthorizationFilterContext context)
        {
            var isApi = context.HttpContext.Request.Path.StartsWithSegments("/api") ||
                        context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
                        context.HttpContext.Request.Headers["Accept"].ToString().Contains("application/json");

            context.Result = isApi
                ? new ObjectResult(new { success = false, message = "دسترسی به این عملیات برای شما غیرفعال است" })
                { StatusCode = StatusCodes.Status403Forbidden }
                : new RedirectResult("/Desk");
        }
    }
}
