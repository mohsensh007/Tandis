using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TandisWebApp.Models
{
    /// <summary>
    /// تنظیمات هر کاربر میز خدمات: عملیات مجاز + دستگاه POS تخصیص‌یافته.
    /// اگر برای کاربری ردیفی وجود نداشته باشد، همهٔ عملیات مجاز و POS تخصیص‌نیافته است
    /// (سازگاری کامل با رفتار قبلی سیستم).
    /// </summary>
    [Table("Sec_DeskSettings")]
    public class Sec_DeskSetting
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public short UserID { get; set; }

        /// <summary>شناسهٔ دستگاه POS از Gen_PosTbl — null یعنی تخصیص‌نیافته</summary>
        public byte? PosID { get; set; }

        /// <summary>کلید عملیات مجاز، جدا‌شده با کاما (charge,ticket,...)</summary>
        [MaxLength(500)]
        public string? AllowedOps { get; set; }

        /// <summary>کارت‌هایی که در پنل همین کاربر نمایش داده می‌شوند (null = پیش‌فرض عمومی)</summary>
        [MaxLength(500)]
        public string? DeskCards { get; set; }

        /// <summary>بخش‌هایی که فیش آن‌ها برای همین کاربر چاپ می‌شود (null = پیش‌فرض عمومی)</summary>
        [MaxLength(500)]
        public string? DeskPrint { get; set; }

        /// <summary>مدت نشست عضو برای همین کاربر (ثانیه) — null = پیش‌فرض عمومی</summary>
        public int? SessionSeconds { get; set; }

        [MaxLength(20)]
        public string? UpdateDate { get; set; }
    }
}
