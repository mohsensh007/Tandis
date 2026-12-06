using System.Collections.Concurrent;

namespace TandisWebApp.Services
{
    /// <summary>نشست موقت یک عضو روی میز خدمات</summary>
    public class DeskMemberSession
    {
        public int MemberID { get; init; }
        public string NationalCode { get; init; } = "";
        public string FullName { get; init; } = "";
        /// <summary>عکس عضو (برای نمایش در لایهٔ نشست میز)</summary>
        public byte[]? Photo { get; init; }
        public DateTime ExpiresAt { get; set; }
    }

    /// <summary>
    /// نشست موقت عضو در «پنل میز خدمات» — فقط برای همان کارشناس (UserID) و همان دستگاه.
    /// با ورود موفق کد ملی + رمز عضو باز می‌شود، با هر عملیات تمدید می‌شود و پس از
    /// مدت تنظیم‌شده در تنظیمات پنل بسته می‌شود. (فقط در حافظه؛ با ری‌استارت پاک می‌شود)
    /// </summary>
    public class DeskSessionService
    {
        private readonly ConcurrentDictionary<short, DeskMemberSession> _sessions = new();

        public int DefaultSeconds { get; set; } = 60;

        private static int Clamp(int seconds) => Math.Max(10, seconds > 0 ? seconds : 60);

        public void Open(short deskUserID, int memberID, string nationalCode, string fullName, int seconds, byte[]? photo = null)
        {
            _sessions[deskUserID] = new DeskMemberSession
            {
                MemberID = memberID,
                NationalCode = (nationalCode ?? "").Trim(),
                FullName = fullName ?? "",
                Photo = photo,
                ExpiresAt = DateTime.UtcNow.AddSeconds(Clamp(seconds))
            };
        }

        public DeskMemberSession? Get(short deskUserID)
        {
            if (!_sessions.TryGetValue(deskUserID, out var s)) return null;
            if (s.ExpiresAt <= DateTime.UtcNow)
            {
                _sessions.TryRemove(deskUserID, out _);
                return null;
            }
            return s;
        }

        /// <summary>تمدید نشست فعال (با هر تعامل کارشناس)</summary>
        public DeskMemberSession? Touch(short deskUserID, int seconds)
        {
            var s = Get(deskUserID);
            if (s == null) return null;
            s.ExpiresAt = DateTime.UtcNow.AddSeconds(Clamp(seconds));
            return s;
        }

        public void Close(short deskUserID) => _sessions.TryRemove(deskUserID, out _);

        public int RemainingSeconds(short deskUserID)
        {
            var s = Get(deskUserID);
            return s == null ? 0 : (int)Math.Max(0, Math.Ceiling((s.ExpiresAt - DateTime.UtcNow).TotalSeconds));
        }
    }
}
