namespace TandisWebApp.Helpers
{
    /// <summary>
    /// کلیدهای موقت فعال/غیرفعال‌سازی بخش‌های پنل.
    /// برای فعال‌کردن مجدد «تحلیل بدن» کافی است مقدار زیر را true کنید؛
    /// کد، ویوها، APIها و داده‌های دیتابیس دست‌نخورده باقی مانده‌اند.
    /// </summary>
    public static class AppFeatures
    {
        /// <summary>بخش «تحلیل بدن» پنل عضو — فعال است؛ فقط کارت‌های محاسبه (BMI و درصد چربی) در ویو کامنت شده‌اند</summary>
        public const bool BodyAnalysisEnabled = true;
    }
}
