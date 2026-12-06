using Microsoft.EntityFrameworkCore;
using TandisWebApp.Data;
using TandisWebApp.DTOs;
using TandisWebApp.Helpers;
using TandisWebApp.Models;

namespace TandisWebApp.Services
{
    /// <summary>عضو پیدا‌شده در میز خدمات</summary>
    public class DeskMemberDto
    {
        public int MemberID { get; set; }
        public string FullName { get; set; } = "";
        public string NationalCode { get; set; } = "";
        public short ShiftID { get; set; }
        public long SportCredit { get; set; }
        public long ShopCredit { get; set; }
        public long ServiceCredit { get; set; }
    }

    /// <summary>
    /// میز خدمات (کاربران Sec_Users با IsAdmin=false):
    ///  ۱) افزایش اعتبار  ۲) خرید بلیت  ۳) تک جلسه  ۴) ثبت‌نام  ۵) تمدید دوره
    /// همهٔ پرداخت‌ها با همان صف POS موجود (PosPaymentService) انجام می‌شود.
    /// </summary>
    public class DeskService
    {
        private const short WEB_USER_ID = 1;
        private const short CREDIT_SPORT = CommonHelperService.CR_RIALI;   // 11
        private const short CREDIT_SHOP = CommonHelperService.CR_PAY_SHOP; // 2
        private const short CREDIT_SERVICE = CommonHelperService.CR_PAY_SERVICE; // 3

        /// <summary>مالک تراکنش‌های POS میز خدمات (منفی، تا با اعضا قاطی نشود)</summary>
        public static int OwnerId(short deskUserID) => -(500000 + deskUserID);

        private readonly FullSportDbContext _db;
        private readonly CommonHelperService _helper;
        private readonly PosPaymentService _pos;
        private readonly RegisterService _register;
        private readonly ILogger<DeskService> _logger;

        public DeskService(FullSportDbContext db, CommonHelperService helper, PosPaymentService pos,
                           RegisterService register, ILogger<DeskService> logger)
        {
            _db = db;
            _helper = helper;
            _pos = pos;
            _register = register;
            _logger = logger;
        }

        // ============================================================
        //  پیدا کردن عضو
        // ============================================================

        public async Task<(bool ok, string message, DeskMemberDto? data)> FindMemberAsync(string? nationalCode, string? password, bool requirePassword)
        {
            var nc = NormalizeDigits((nationalCode ?? "").Trim());
            if (nc.Length != 10 || !nc.All(char.IsDigit))
                return (false, "کد ملی باید دقیقاً ۱۰ رقم باشد", null);

            var row = await (
                from m in _db.Gen_Members
                join p in _db.Gen_Persons on m.PersonID equals p.PersonID
                where p.NationalCode == nc
                select new { m, p }
            ).FirstOrDefaultAsync();

            if (row == null)
                return (false, "عضوی با این کد ملی یافت نشد", null);

            if (requirePassword &&
                !string.Equals(row.m.KioskPass ?? "", password ?? "", StringComparison.Ordinal))
                return (false, "رمز عبور صحیح نیست", null);

            var dto = new DeskMemberDto
            {
                MemberID = row.m.MemberID,
                FullName = row.p.FullName ?? $"{row.p.FirstName} {row.p.LastName}",
                NationalCode = nc,
                ShiftID = row.m.ShiftID ?? 1,
                SportCredit = await _helper.GetSportCreditAmountAsync(row.m.MemberID),
                ShopCredit = await _helper.GetBuffetCreditAmountAsync(row.m.MemberID),
                ServiceCredit = await _helper.GetServiceCreditAmountAsync(row.m.MemberID)
            };

            return (true, "", dto);
        }

        // ============================================================
        //  ۱) افزایش اعتبار
        // ============================================================

        public async Task<SimpleResponse> ChargeCreditAsync(short deskUserID, int memberID, long amount,
                                                            short creditTypeId, long? posTxnId, string? label = null)
        {
            if (amount <= 0)
                return new SimpleResponse { Success = false, Message = "مبلغ را صحیح وارد کنید" };

            if (creditTypeId != CREDIT_SPORT && creditTypeId != CREDIT_SHOP && creditTypeId != CREDIT_SERVICE)
                return new SimpleResponse { Success = false, Message = "نوع اعتبار نامعتبر است" };

            // ✅ «بوفه» و «فروشگاه» هر دو از یک اعتبار (کد ۲) استفاده می‌کنند؛
            // برچسب فقط برای متن رسید/پیام است تا کارشناس بداند بابت چه چیزی شارژ شده.
            var typeName = !string.IsNullOrWhiteSpace(label) ? label!.Trim()
                         : creditTypeId == CREDIT_SHOP ? "فروشگاه"
                         : creditTypeId == CREDIT_SERVICE ? "خدمات" : "ورزشی";

            // ---- مرحله ۱: ارسال مبلغ به دستگاه ----
            if (posTxnId == null)
            {
                var intent = await _pos.CreateIntentAsync(memberID, amount, PosPaymentService.REF_CHARGE);
                if (!intent.Success)
                    return new SimpleResponse { Success = false, Message = intent.Message };

                return new SimpleResponse
                {
                    Success = true,
                    PaymentPending = true,
                    PosTxnId = intent.Data,
                    PosAmount = amount,
                    PosAmountDisplay = _helper.SetSeprator(amount) + " ریال",
                    Message = "مبلغ روی دستگاه POS ارسال شد"
                };
            }

            // ---- مرحله ۲: کارت کشیده شد → ثبت اعتبار ----
            using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                var claimed = await _pos.ClaimAsync(posTxnId.Value, memberID, amount, PosPaymentService.REF_CHARGE);
                if (!claimed)
                    return new SimpleResponse { Success = false, Message = "تراکنش پرداخت معتبر نیست یا قبلاً استفاده شده است" };

                await _pos.AddPosCreditAsync(memberID, (byte)creditTypeId, amount,
                    $"افزایش اعتبار {typeName} از میز خدمات (کارشناس {deskUserID})");

                await _pos.SettleRefAsync(posTxnId.Value, memberID);
                await tx.CommitAsync();

                return new SimpleResponse
                {
                    Success = true,
                    Message = $"مبلغ {_helper.SetSeprator(amount)} ریال به اعتبار {typeName} اضافه شد"
                };
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "خطا در افزایش اعتبار میز خدمات برای عضو {MemberID}", memberID);
                return new SimpleResponse { Success = false, Message = "خطا در ثبت اعتبار" };
            }
        }

        // ============================================================
        //  بررسی رمز عبور کاربر میز خدمات (برای خروج امن)
        // ============================================================
        public async Task<(bool ok, string message, string userName)> VerifyDeskPasswordAsync(short deskUserID, string? password)
        {
            if (string.IsNullOrEmpty(password))
                return (false, "رمز عبور را وارد کنید", "");

            var user = await _db.Sec_Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.UserID == deskUserID);

            if (user == null)
                return (false, "کاربر یافت نشد", "");

            if (user.IsActive == false)
                return (false, "حساب کاربری شما غیرفعال است", user.UserName ?? "");

            // 🔐 رمز کاربران Sec_Users رمزنگاری‌شده است؛ مثل خود صفحهٔ ورود بررسی می‌شود
            if (!SecurityHelper.VerifyPassword(password, user.UPassword ?? ""))
                return (false, "رمز عبور صحیح نیست", user.UserName ?? "");

            return (true, "", user.UserName ?? "");
        }

        // ============================================================
        //  ۳) تک جلسهٔ مهمان — بدون کد ملی، فقط نام و موبایل
        // ============================================================
        /// <summary>
        /// مهمان (بدون عضویت) یک سانس تک‌جلسه می‌خرد: نام و شمارهٔ موبایل گرفته می‌شود،
        /// پرداخت با کارت‌خوان انجام می‌شود و بعد از پرداخت موفق، یک رکورد تردد با IsGuest = true
        /// در ACC_Traffic ثبت می‌شود (بدون MemberID).
        /// </summary>
        public async Task<SimpleResponse> SellGuestSingleSessionAsync(short deskUserID, short shiftID, int sportSanseID,
                                                                      string? guestName, string? guestMobile, long? posTxnId)
        {
            var name = (guestName ?? "").Trim();
            var mobile = NormalizeDigits((guestMobile ?? "").Trim());

            if (name.Length < 3)
                return new SimpleResponse { Success = false, Message = "نام و نام خانوادگی مهمان را وارد کنید" };

            if (mobile.Length != 11 || !mobile.StartsWith("09") || !mobile.All(char.IsDigit))
                return new SimpleResponse { Success = false, Message = "شمارهٔ موبایل باید با 09 شروع شده و ۱۱ رقم باشد" };

            var sanse = await _db.Gen_SportSanses.AsNoTracking()
                .FirstOrDefaultAsync(s => s.SportSanseID == sportSanseID);

            if (sanse == null)
                return new SimpleResponse { Success = false, Message = "سانس یافت نشد" };

            if (sanse.SessionAmount == null || sanse.SessionAmount <= 0)
                return new SimpleResponse { Success = false, Message = "این سانس تک‌جلسه ندارد" };

            var targetLatin = DateTime.Now.DayOfWeek.ToString();
            var hasSession = await (
                from d in _db.Gen_SportSanseDetails
                join w in _db.Gen_DayOfWeeks on d.DayID equals w.DayID
                where d.SportSanseID == sanse.SportSanseID && d.IsActive == true && w.LatinName == targetLatin
                select d
            ).AsNoTracking().AnyAsync();

            if (!hasSession)
                return new SimpleResponse { Success = false, Message = "این سانس امروز جلسه ندارد" };

            long amount = sanse.SessionAmount.Value;
            int owner = OwnerId(deskUserID);

            if (amount > 0 && posTxnId == null)
            {
                var intent = await _pos.CreateIntentAsync(owner, amount, PosPaymentService.REF_ONESESSION);
                if (!intent.Success)
                    return new SimpleResponse { Success = false, Message = intent.Message };

                return new SimpleResponse
                {
                    Success = true,
                    PaymentPending = true,
                    PosTxnId = intent.Data,
                    PosAmount = amount,
                    PosAmountDisplay = _helper.SetSeprator(amount) + " ریال",
                    Message = "مبلغ روی دستگاه POS ارسال شد"
                };
            }

            using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                if (posTxnId != null)
                {
                    var claimed = await _pos.ClaimAsync(posTxnId.Value, owner, amount, PosPaymentService.REF_ONESESSION);
                    if (!claimed)
                        return new SimpleResponse { Success = false, Message = "تراکنش پرداخت معتبر نیست یا قبلاً استفاده شده است" };
                }

                var now = DateTime.Now;
                var traffic = new ACC_Traffic
                {
                    MemberID = null,
                    TrafficStatus = 1,               // 1 = ورود
                    EntryDesc = $"تک جلسهٔ مهمان — موبایل {mobile} — سانس {sanse.SportSanseID}",
                    ShiftID = shiftID,
                    UserID = deskUserID,
                    PersonName = name,
                    EntryDateTime = now,
                    EntryDate = _helper.GetToday(),
                    EntryTime = _helper.GetThisTime(),
                    IsManual = false,
                    IsGuest = true,
                    IsPos = true,
                    Amount = amount
                };

                // ✅ تردد مهمان: بدون MemberID، با IsGuest=true و مبلغ پرداخت‌شده
                _db.ACC_Traffics.Add(traffic);
                await _db.SaveChangesAsync();

                if (posTxnId != null)
                    await _pos.SettleRefAsync(posTxnId.Value, traffic.TrafficID);
                await tx.CommitAsync();

                return new SimpleResponse
                {
                    Success = true,
                    Message = $"تک جلسهٔ مهمان برای {name} ثبت شد — {_helper.SetSeprator(amount)} ریال"
                };
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "خطا در ثبت تک جلسه مهمان (میز خدمات)");
                return new SimpleResponse { Success = false, Message = "خطا در ثبت تک جلسه مهمان" };
            }
        }

        // ============================================================
        //  ۲) خرید بلیت (بدون نیاز به شناسه عضو)
        // ============================================================

        public Task<List<TicketTarefeDto>> GetTarefeAsync(short shiftID) => GetTarefeListAsync(shiftID);

        public async Task<List<TicketTarefeDto>> GetTarefeListAsync(short shiftID)
        {
            var list = await (
                from t in _db.Gen_Tarefes.AsNoTracking()
                where t.IsActive == true && t.ShiftID == shiftID
                orderby t.SansID, t.TarefeID
                select new TicketTarefeDto
                {
                    TarefeID = t.TarefeID,
                    Sans = t.Gen_San != null ? t.Gen_San.Sans : "",
                    Tarefe = t.Tarefe ?? "",
                    Amount = (long)(t.Amount ?? 0)
                }
            ).ToListAsync();

            foreach (var t in list)
                t.AmountDisplay = _helper.SetSeprator(t.Amount) + " ریال";

            return list;
        }

        public async Task<SimpleResponse> SellTicketAsync(short deskUserID, short shiftID, short tarefeID, long? posTxnId, int qty = 1)
        {
            var tarefe = await _db.Gen_Tarefes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.TarefeID == tarefeID && t.IsActive == true && t.ShiftID == shiftID);

            if (tarefe == null)
                return new SimpleResponse { Success = false, Message = "تعرفه بلیت یافت نشد" };

            // ✅ تعداد بلیت: هر خرید می‌تواند چند بلیت باشد (۱ تا ۵۰)
            qty = Math.Clamp(qty, 1, 50);
            long unitAmount = tarefe.Amount ?? 0;
            long amount = unitAmount * qty;
            int owner = OwnerId(deskUserID);

            if (amount > 0 && posTxnId == null)
            {
                var intent = await _pos.CreateIntentAsync(owner, amount, PosPaymentService.REF_TICKET);
                if (!intent.Success)
                    return new SimpleResponse { Success = false, Message = intent.Message };

                return new SimpleResponse
                {
                    Success = true,
                    PaymentPending = true,
                    PosTxnId = intent.Data,
                    PosAmount = amount,
                    PosAmountDisplay = _helper.SetSeprator(amount) + " ریال",
                    Message = "مبلغ روی دستگاه POS ارسال شد"
                };
            }

            using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                if (posTxnId != null)
                {
                    var claimed = await _pos.ClaimAsync(posTxnId.Value, owner, amount, PosPaymentService.REF_TICKET);
                    if (!claimed)
                        return new SimpleResponse { Success = false, Message = "تراکنش پرداخت معتبر نیست یا قبلاً استفاده شده است" };
                }

                int nextTicketNo = (await _db.ACC_Tickets.MaxAsync(x => (int?)x.TicketNo) ?? 0) + 1;

                // ✅ به تعداد خرید، بلیت جداگانه با شمارهٔ مستقل صادر می‌شود (هر بلیت یک ورود)
                var tickets = new List<ACC_Ticket>();
                for (int i = 0; i < qty; i++)
                {
                    var ticket = new ACC_Ticket
                    {
                        TicketNo = nextTicketNo + i,
                        SansID = tarefe.SansID,
                        TarefeID = tarefe.TarefeID,
                        PersonCount = 1,
                        KidCount = 0,
                        Amount = unitAmount,
                        CardTypeID = 1,
                        CardCount = 0,
                        UserID = deskUserID,
                        FullName = "فروش بلیت (میز خدمات)",
                        IsPos = true,
                        PosID = _pos.EffectivePosId,
                        TicketDesc = qty > 1 ? $"خرید {qty} بلیت از میز خدمات" : "خرید از میز خدمات",
                        ShiftID = shiftID,
                        CreationDate = _helper.GetToday(),
                        CreationTime = DateTime.Now
                    };
                    _db.ACC_Tickets.Add(ticket);
                    tickets.Add(ticket);
                }
                await _db.SaveChangesAsync();

                foreach (var ticket in tickets)
                {
                    _db.ACC_Traffics.Add(new ACC_Traffic
                    {
                        Amount = 0,
                        FreeSportSansID = tarefe.SportSanseID,
                        EntryDesc = "صدور بلیط از میز خدمات",
                        TicketID = ticket.TicketID,
                        IsGuest = true,
                        TrafficStatus = 1,
                        UserID = deskUserID,
                        ShiftID = shiftID,
                        EntryDate = _helper.GetToday(),
                        EntryTime = DateTime.Now.TimeOfDay.ToString().Substring(0, 8),
                        EntryDateTime = DateTime.Now,
                        IsManual = true
                    });
                }
                await _db.SaveChangesAsync();

                if (posTxnId != null)
                    await _pos.SettleRefAsync(posTxnId.Value, tickets[0].TicketID);
                await tx.CommitAsync();

                var first = tickets[0].TicketNo;
                var last = tickets[tickets.Count - 1].TicketNo;
                var label = qty > 1 ? $"{qty} بلیت (شماره {first} تا {last})" : $"بلیت شماره {first}";
                return new SimpleResponse
                {
                    Success = true,
                    Message = $"{label} صادر شد — مبلغ {_helper.SetSeprator(amount)} ریال"
                };
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "خطا در فروش بلیت میز خدمات");
                return new SimpleResponse { Success = false, Message = "خطا در ثبت بلیت" };
            }
        }

        // ============================================================
        //  ۳) تک جلسه امروز
        // ============================================================

        public async Task<List<SingleSessionSanseDto>> GetTodaySessionsAsync(short shiftID)
        {
            var dayMap = new List<(string Latin, string Shamsi)>();
            var dt = DateTime.Now;
            dayMap.Add((dt.DayOfWeek.ToString(), _helper.GetToday()));
            var latins = dayMap.Select(x => x.Latin).ToList();

            var list = await (
                from s in _db.Gen_SportSanses
                join d in _db.Gen_SportSanseDetails on s.SportSanseID equals d.SportSanseID
                join w in _db.Gen_DayOfWeeks on d.DayID equals w.DayID
                join cat in _db.Gen_Sport_Categories on s.SportCatID equals cat.SportCatID into catJoin
                from cat in catJoin.DefaultIfEmpty()
                join coachM in _db.Gen_Members on s.CoachMemberID equals coachM.MemberID into coachJoin
                from coachM in coachJoin.DefaultIfEmpty()
                join coachP in _db.Gen_Persons on coachM.PersonID equals coachP.PersonID into cpJoin
                from coachP in cpJoin.DefaultIfEmpty()
                where s.IsActive == true
                   && s.ShowInKiosk == true
                   && s.ShiftID == shiftID
                   && s.SessionAmount != null && s.SessionAmount > 0
                   && d.IsActive == true
                   && latins.Contains(w.LatinName ?? "")
                orderby d.StartTime
                select new SingleSessionSanseDto
                {
                    SportSanseID = s.SportSanseID,
                    SportName = cat != null ? (cat.SportName ?? "") : "",
                    SanseName = s.SanseName ?? "",
                    CoachName = coachP != null ? coachP.FullName : "",
                    SessionAmount = s.SessionAmount ?? 0,
                    StartTime = d.StartTime.HasValue ? d.StartTime.GetValueOrDefault().ToString(@"hh\:mm") : "",
                    EndTime = d.EndTime.HasValue ? d.EndTime.GetValueOrDefault().ToString(@"hh\:mm") : "",
                    DayName = w.DayName ?? "",
                    LatinName = w.LatinName ?? ""
                }
            ).AsNoTracking().ToListAsync();

            foreach (var s in list)
            {
                s.SessionDateShamsi = _helper.GetToday();
                s.SessionAmountDisplay = _helper.SetSeprator(s.SessionAmount) + " ریال";
            }

            return list.OrderBy(x => x.StartTime).ToList();
        }

        public async Task<SimpleResponse> SellSingleSessionAsync(short deskUserID, short shiftID, int sportSanseID,
                                                                 string nationalCode, long? posTxnId)
        {
            var (ok, msg, member) = await FindMemberAsync(nationalCode, null, false);
            if (!ok || member == null)
                return new SimpleResponse { Success = false, Message = msg };

            var sanse = await _db.Gen_SportSanses.AsNoTracking()
                .FirstOrDefaultAsync(s => s.SportSanseID == sportSanseID);

            if (sanse == null)
                return new SimpleResponse { Success = false, Message = "سانس یافت نشد" };

            if (sanse.SessionAmount == null || sanse.SessionAmount <= 0)
                return new SimpleResponse { Success = false, Message = "این سانس تک‌جلسه ندارد" };

            var targetLatin = DateTime.Now.DayOfWeek.ToString();
            var hasSession = await (
                from d in _db.Gen_SportSanseDetails
                join w in _db.Gen_DayOfWeeks on d.DayID equals w.DayID
                where d.SportSanseID == sanse.SportSanseID && d.IsActive == true && w.LatinName == targetLatin
                select d
            ).AsNoTracking().AnyAsync();

            if (!hasSession)
                return new SimpleResponse { Success = false, Message = "این سانس امروز جلسه ندارد" };

            long amount = sanse.SessionAmount.Value;
            string today = _helper.GetToday();
            int owner = OwnerId(deskUserID);

            if (amount > 0 && posTxnId == null)
            {
                var intent = await _pos.CreateIntentAsync(owner, amount, PosPaymentService.REF_ONESESSION);
                if (!intent.Success)
                    return new SimpleResponse { Success = false, Message = intent.Message };

                return new SimpleResponse
                {
                    Success = true,
                    PaymentPending = true,
                    PosTxnId = intent.Data,
                    PosAmount = amount,
                    PosAmountDisplay = _helper.SetSeprator(amount) + " ریال",
                    Message = "مبلغ روی دستگاه POS ارسال شد"
                };
            }

            using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                if (posTxnId != null)
                {
                    var claimed = await _pos.ClaimAsync(posTxnId.Value, owner, amount, PosPaymentService.REF_ONESESSION);
                    if (!claimed)
                        return new SimpleResponse { Success = false, Message = "تراکنش پرداخت معتبر نیست یا قبلاً استفاده شده است" };
                }

                await _db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO Acc_MemberSports (MemberID, SportSanseID, MembershipTypeID, ContractID, SessionCount,
Amount, Tax, DiscountAmount, RegDiscountPercent, RegDiscountAmount, FinalPayment,
CoachPercent, CoachAmount, CoachPercentForRevival, CoachRevivalAmount,
PeriodID, StartDate, EndDate, IsActive, IsRevival, CommentText, UserID, CreationDate, CreationTime)
VALUES ({member.MemberID}, {sanse.SportSanseID}, {sanse.MembershipTypeID}, 1, 1,
{amount}, 0, 0, 0, 0, {amount}, {sanse.CoachMoneyPercent ?? 0}, 0, {sanse.CoachPercentForRevival ?? 0}, 0,
1, {today}, {today}, 1, 0, {"تک جلسه از میز خدمات"}, {deskUserID}, {_helper.GetToday()}, {_helper.GetThisTime()})");

                var insertedId = await _db.Acc_MemberSports.AsNoTracking()
                    .Where(x => x.MemberID == member.MemberID && x.StartDate == today && x.CommentText == "تک جلسه از میز خدمات")
                    .OrderByDescending(x => x.SportMemberID)
                    .Select(x => x.SportMemberID)
                    .FirstOrDefaultAsync();

                // خنثی‌سازی بدهیِ Trigger با سند بستانکار POS (مثل کیوسک)
                await _pos.AddPosCreditAsync(member.MemberID, (byte)CommonHelperService.CR_PAY_SHAHRIE, amount,
                    "پرداخت POS بابت تک جلسه (میز خدمات)");

                if (posTxnId != null)
                    await _pos.SettleRefAsync(posTxnId.Value, insertedId);
                await tx.CommitAsync();

                return new SimpleResponse
                {
                    Success = true,
                    Message = $"تک جلسه امروز برای {member.FullName} ثبت شد — {_helper.SetSeprator(amount)} ریال"
                };
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "خطا در فروش تک جلسه میز خدمات");
                return new SimpleResponse { Success = false, Message = "خطا در ثبت تک جلسه" };
            }
        }

        // ============================================================
        //  ۵) تمدید دوره
        // ============================================================

        /// <summary>رشته‌های ورزشی فعال شیفت (برای انتخاب رشته در ثبت‌نام/تمدید میز خدمات)</summary>
        public Task<List<SportCategoryDto>> GetSportCategoriesAsync(short shiftID)
            => _register.GetSportCategoriesAsync(shiftID);

        public Task<List<SportSanseDto>> GetPeriodsAsync(int memberID, short shiftID, int? sportCatID = null)
            => _register.GetSansesForRenewAsync(memberID, shiftID, sportCatID);

        /// <summary>ثبت‌نام یا تمدید دوره از میز خدمات (با پرداخت اعتباری یا کارت‌خوان)</summary>
        public Task<ApiResponse<RegisterResponse>> RegisterCourseAsync(int memberID, int sportSanseID, string method,
                                                                      long? posTxnId, short shiftID)
        {
            var req = new RegisterRequest
            {
                SportSanseID = sportSanseID,
                Method = string.IsNullOrWhiteSpace(method) ? "credit" : method,
                PosTxnId = posTxnId
            };
            return _register.RenewRegisterAsync(memberID, req, shiftID);
        }

        public Task<ApiResponse<RegisterResponse>> RenewAsync(int memberID, int sportSanseID, string method,
                                                              long? posTxnId, short shiftID)
        {
            var req = new RegisterRequest
            {
                SportSanseID = sportSanseID,
                Method = method,
                PosTxnId = posTxnId
            };
            return _register.RenewRegisterAsync(memberID, req, shiftID);
        }

        // ============================================================
        //  کمکی
        // ============================================================

        // ============================================================
        //  ✅ فروشگاه / بوفه / خدمات — جستجوی سریع عضو (کد ملی یا موبایل)
        // ============================================================
        public async Task<(bool ok, string message, DeskMemberDto? data)> QuickFindMemberAsync(string? query)
        {
            var q = NormalizeDigits((query ?? "").Trim());
            if (q.Length < 10)
                return (false, "کد ملی یا شماره موبایل را کامل (۱۰ یا ۱۱ رقم) وارد کنید", null);

            var row = await (
                from m in _db.Gen_Members
                join p in _db.Gen_Persons on m.PersonID equals p.PersonID
                where p.NationalCode == q
                   || (p.Mobile != null && p.Mobile.Trim() == q)
                   || (p.Tel != null && p.Tel.Trim() == q)
                select new { m, p }
            ).FirstOrDefaultAsync();

            if (row == null)
                return (false, "عضوی با این کد ملی یا شماره موبایل یافت نشد", null);

            return (true, "", await BuildMemberCardAsync(row.m, row.p));
        }

        /// <summary>کارت عضو (نام + اعتبارها) برای صفحهٔ خرید میز خدمات</summary>
        public async Task<DeskMemberDto?> GetMemberCardAsync(int memberID)
        {
            if (memberID <= 0) return null;

            var row = await (
                from m in _db.Gen_Members
                join p in _db.Gen_Persons on m.PersonID equals p.PersonID
                where m.MemberID == memberID
                select new { m, p }
            ).FirstOrDefaultAsync();

            return row == null ? null : await BuildMemberCardAsync(row.m, row.p);
        }

        /// <summary>عکس عضو (برای لایهٔ نشست میز خدمات)</summary>
        public async Task<byte[]?> GetMemberImageAsync(int memberID)
        {
            if (memberID <= 0) return null;

            var row = await (
                from m in _db.Gen_Members
                join p in _db.Gen_Persons on m.PersonID equals p.PersonID
                where m.MemberID == memberID
                select new { p.PersonImage, p.ThumbnailImage }
            ).FirstOrDefaultAsync();

            if (row == null) return null;
            if (row.PersonImage != null && row.PersonImage.Length > 0) return row.PersonImage;
            return (row.ThumbnailImage != null && row.ThumbnailImage.Length > 0) ? row.ThumbnailImage : null;
        }

        private async Task<DeskMemberDto> BuildMemberCardAsync(Models.Gen_Member m, Models.Gen_Person p)
        {
            return new DeskMemberDto
            {
                MemberID = m.MemberID,
                FullName = p.FullName ?? $"{p.FirstName} {p.LastName}".Trim(),
                NationalCode = p.NationalCode ?? "",
                ShiftID = m.ShiftID ?? 1,
                SportCredit = await _helper.GetSportCreditAmountAsync(m.MemberID),
                ShopCredit = await _helper.GetBuffetCreditAmountAsync(m.MemberID),
                ServiceCredit = await _helper.GetServiceCreditAmountAsync(m.MemberID)
            };
        }

        private static string NormalizeDigits(string value)
        {
            return value.Replace('۰', '0').Replace('۱', '1').Replace('۲', '2')
                .Replace('۳', '3').Replace('۴', '4').Replace('۵', '5')
                .Replace('۶', '6').Replace('۷', '7').Replace('۸', '8')
                .Replace('۹', '9').Replace('٠', '0').Replace('١', '1')
                .Replace('٢', '2').Replace('٣', '3').Replace('٤', '4')
                .Replace('٥', '5').Replace('٦', '6').Replace('٧', '7')
                .Replace('٨', '8').Replace('٩', '9');
        }
    }
}
