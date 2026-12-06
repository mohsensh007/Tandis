using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IO.Compression;
using System.Text;
using TandisWebApp.Data;
using TandisWebApp.Services;

var builder = WebApplication.CreateBuilder(args);

// ============================================================
// 0) فشرده‌سازی پاسخ (Brotli + Gzip)
// ============================================================
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
    {
        "text/html", "text/css", "text/javascript", "application/javascript",
        "application/json", "text/xml", "application/xml",
        "image/svg+xml", "font/woff2"
    });
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.SmallestSize);
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.SmallestSize);

// ============================================================
// 1) Database Context
// ============================================================.

// ✅ رشته اتصال از تنظیمات محیط خوانده می‌شود:
//    - لوکال (Development): همان دیتابیس کاری خودت در appsettings.json
//    - هاست (Production): appsettings.Production.json یا متغیر محیطی ConnectionStrings__FullSportDB
//      (نام دیتابیس همان FullSportDB است؛ فقط سرور/کاربر/رمز روی هاست فرق می‌کند)
var fullSportConnection = builder.Configuration.GetConnectionString("FullSportDB");
if (string.IsNullOrWhiteSpace(fullSportConnection) || fullSportConnection.Contains("CHANGE_ME"))
{
    throw new InvalidOperationException(
        "Connection string is not configured. For production set the environment variable ConnectionStrings__FullSportDB " +
        "(example: Server=localhost;Database=FullSportDB;User Id=USER;Password=PASS;TrustServerCertificate=True;Encrypt=False).");

}

builder.Services.AddDbContext<FullSportDbContext>(options =>
    options.UseSqlServer(
        fullSportConnection,
        sql => sql.CommandTimeout(60)
    ));

// ============================================================
// 2) JWT Authentication
// ============================================================
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var configuredSecretKey = jwtSettings["SecretKey"];
var secretKey = string.IsNullOrWhiteSpace(configuredSecretKey)
    ? builder.Environment.IsDevelopment()
        ? JwtService.DevelopmentSecretKey
        : throw new InvalidOperationException("JwtSettings:SecretKey must be provided through environment configuration in production")
    : configuredSecretKey;
var issuer = jwtSettings["Issuer"] ?? "TandisWebApp";
var audience = jwtSettings["Audience"] ?? "TandisWebAppUsers";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
        ClockSkew = TimeSpan.Zero
    };

    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var adminToken = ctx.Request.Cookies["X-Admin-Token"];
            if (!string.IsNullOrEmpty(adminToken))
            {
                ctx.Token = adminToken;
                return Task.CompletedTask;
            }
            var memberToken = ctx.Request.Cookies["X-Access-Token"];
            if (!string.IsNullOrEmpty(memberToken))
                ctx.Token = memberToken;
            return Task.CompletedTask;
        },
        OnChallenge = async ctx =>
        {
            ctx.HandleResponse();
            var request = ctx.Request;
            var isAjax = request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
                         request.Headers["Accept"].ToString().Contains("application/json") ||
                         request.Path.StartsWithSegments("/api");

            if (isAjax)
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsJsonAsync(new { success = false, message = "نشست منقضی شده است. لطفاً مجدداً وارد شوید.", redirectTo = "/Account/Login" });
            }
            else
            {
                var returnUrl = request.Path + request.QueryString;
                ctx.Response.Redirect($"/Account/Login?returnUrl={Uri.EscapeDataString(returnUrl)}");
            }
        }
    };
});

builder.Services.AddAuthorization();

// ============================================================
// 3) Business Services
// ============================================================
builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<MemberAuthService>();
builder.Services.AddScoped<DeskPermissionService>();
builder.Services.AddScoped<RegisterService>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<ShopService>();
builder.Services.AddScoped<ServicePurchaseService>();
builder.Services.AddScoped<AccountingService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<CommonHelperService>();
builder.Services.AddScoped<PosPaymentService>();
builder.Services.AddScoped<TandisWebApp.Services.QrService>();
builder.Services.AddScoped<CoachProgramService>();

builder.Services.AddScoped<IAdminUserProvider, DbAdminUserProvider>();
builder.Services.AddScoped<AdminAuthService>();
builder.Services.AddScoped<AdminReportService>();
builder.Services.AddScoped<MessageService>();
builder.Services.AddScoped<CoachService>();
builder.Services.AddScoped<ClubRuleService>();
builder.Services.AddScoped<MemberRegistrationService>();
// ✅ میز خدمات: کاربران Sec_Users با IsAdmin=false (۵ کارت خدمات)
builder.Services.AddScoped<DeskService>();
// ✅ چاپ فیش تراکنش‌های میز خدمات روی پرینتر حرارتی POS (POS-80/80C/58/58C)
builder.Services.AddScoped<ReceiptPrintService>();
// ✅ تنظیمات پنل (نمایش کارت‌های میز خدمات و بخش‌های دارای چاپ فیش) — فایل JSON
builder.Services.AddSingleton<PanelSettingsService>();
// ✅ نشست موقت عضو در پنل میز خدمات (در حافظه، جدا برای هر کارشناس)
builder.Services.AddSingleton<DeskSessionService>();
builder.Services.AddScoped<FaceDeviceService>();
// ✅ گوشه «ورزشکاران»: ثبت ورود/خروج، دفترچه تمرین و باز کردن کمد (ارتباط با کنترلر)
builder.Services.AddScoped<AthleteService>();
builder.Services.AddScoped<LockerService>();
// ✅ تحلیل بدن عضو: BMI / BMR / TDEE / پروتئین / کالری هدف / نمودار تغییرات
builder.Services.AddScoped<BodyAnalysisService>();
// ✅ احراز هویت بیومتریک (اثر انگشت / چهره) — WebAuthn
builder.Services.AddScoped<BiometricService>();
builder.Services.AddHttpContextAccessor();

// ✅ ایجنت POS: ارسال تراکنش‌های «در انتظار وب‌اپ» به دستگاه کارخوان و ثبت جواب در DB
builder.Services.AddHostedService<PosAgentService>();

// ============================================================
// 4) CORS - خواندن از appsettings (متناسب با محیط)
// ============================================================
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        // ✅ اولویت ۱: لیست Current (که توی Development گذاشتی)
        var origins = builder.Configuration
            .GetSection("AllowedOrigins:Current")
            .Get<string[]>()
            ?? Array.Empty<string>();

        // ✅ اولویت ۲: اگه Current نبود، از Development یا Production بخون
        if (origins.Length == 0)
        {
            var env = builder.Environment.IsDevelopment() ? "Development" : "Production";
            origins = builder.Configuration
                .GetSection($"AllowedOrigins:{env}")
                .Get<string[]>()
                ?? Array.Empty<string>();
        }

        // ✅ اعمال policy
        if (origins.Length > 0)
        {
            policy.WithOrigins(origins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
        else if (builder.Environment.IsDevelopment())
        {
            // Fallback اضطراری فقط در development
            policy.WithOrigins("http://localhost:5104", "http://localhost:5500")
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
    });
});

// ============================================================
// 5) MVC + API + کش + Rate Limiting
// ============================================================
builder.Services.AddControllersWithViews();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 10 * 1024 * 1024;
});

builder.Services.AddMemoryCache();

builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("login", opt =>
    {
        opt.PermitLimit = 5;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueLimit = 0;
    });

    options.OnRejected = (ctx, _) =>
    {
        ctx.HttpContext.Response.StatusCode = 429;
        ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "تعداد درخواست‌ها زیاد است. لطفاً ۱ دقیقه صبر کنید."
        });
        return ValueTask.CompletedTask;
    };
});

var app = builder.Build();

// ============================================================
// 6) Middleware Pipeline
// ============================================================
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// ✅ فشرده‌سازی
app.UseResponseCompression();

// ✅ فایل‌های استاتیک با کش ۱ ساله
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var path = ctx.Context.Request.Path.Value ?? "";
        if (ctx.Context.Request.Path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/manifest.json", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase))
        {
            // ✅ مانیفست و سرویس‌ورکر هرگز immutable کش نمی‌شوند؛ وگرنه گوشی‌ها
            // نسخهٔ قدیمی مانیفست را نگه می‌دارند و آیکن/حالت «اپ» به‌روز نمی‌شود.
            ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        }
        else
        {
            ctx.Context.Response.Headers.Append("Cache-Control", "public,max-age=31536000,immutable");
        }
        ctx.Context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    }
});

// ✅ سرو پوشه «Fonts» پروژه در /fonts (فونت‌های برنامه — Sahel و...)
var fontsPath = Path.Combine(builder.Environment.ContentRootPath, "Fonts");
if (Directory.Exists(fontsPath))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(fontsPath),
        RequestPath = "/fonts",
        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers.Append("Cache-Control", "public,max-age=31536000,immutable");
            ctx.Context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
        }
    });
}

// ✅ سیاست کش:
//    - فایل‌های استاتیک (css/js/lib/fonts/images) بالا با max-age یک‌ساله و immutable
//      سرو می‌شوند + asp-append-version هش نسخه را به آدرس می‌افزاید ⇒ سریع و بدون تداخل.
//    - پاسخ‌های پویا (HTML و API) هرگز کش نمی‌شوند تا دادهٔ کاربر قبلی (عکس چهره،
//      اعتبار، سانس‌ها) در مرورگر باقی نماند و باعث نمایش اطلاعات نفر قبلی نشود.
//    این middleware بعد از UseStaticFiles قرار دارد، پس فایل‌های استاتیک را لمس نمی‌کند.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    if (!headers.ContainsKey("Cache-Control"))
        headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
    headers["Pragma"] = "no-cache";
    await next();
});

app.UseRouting();
app.UseCors("AllowAll");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// ✅ Security Headers
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Frame-Options", "SAMEORIGIN");
    context.Response.Headers.Append("X-XSS-Protection", "1; mode=block");
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    await next();
});

// ============================================================
// 7) Routes
// ============================================================
app.MapGet("/", () => Results.Redirect("/Account/Login"));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller}/{action=Index}/{id?}");

app.Run();
