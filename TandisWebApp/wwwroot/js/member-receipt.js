/* ============================================================================
   فیش تراکنش پنل عضو
   - بعد از هر خرید موفق (بلیت، تک جلسه، تمدید/ثبت‌نام، خدمات، فروشگاه و بوفه)
     فیش روی صفحه نمایش داده می‌شود؛ همان چیدمان فیش حرارتی میز خدمت.
   - این فیش فقط نمایشی است و به هیچ پرینتری ارسال نمی‌شود.
   ============================================================================ */
(function () {
    'use strict';
    if (window.MemberReceipt) return;

    var STYLE_ID = 'member-receipt-style';
    var overlay = null, lastData = null, onCloseCb = null;
    var memberName = null, nameReq = null;

    function injectCss() {
        if (document.getElementById(STYLE_ID)) return;
        var st = document.createElement('style');
        st.id = STYLE_ID;
        st.textContent = [
            '.mr-overlay{position:fixed;inset:0;z-index:1400;display:flex;align-items:center;justify-content:center;padding:14px;',
            '  background:color-mix(in srgb,#000 34%,transparent);-webkit-backdrop-filter:blur(5px);backdrop-filter:blur(5px);}',
            '.mr-card{width:100%;max-width:360px;max-height:92vh;overflow:auto;border-radius:20px;padding:14px 14px 12px;',
            '  background:var(--g-card-solid,#fff);color:var(--g-text,#111);border:1px solid color-mix(in srgb,var(--g-text,#111) 16%,transparent);',
            '  box-shadow:0 24px 60px rgba(0,0,0,.28);font-family:inherit;}',
            '.mr-head{text-align:center;margin-bottom:10px;}',
            '.mr-ok{width:40px;height:40px;margin:0 auto 6px;border-radius:50%;display:flex;align-items:center;justify-content:center;',
            '  font-size:1.3rem;color:#fff;background:linear-gradient(135deg,var(--g-primary,#3F5F8E),color-mix(in srgb,var(--g-primary,#3F5F8E) 62%,#0b2c4d));}',
            '.mr-title{font-size:.92rem;font-weight:800;margin:0;}',
            '.mr-paper{background:#fff;color:#111;border:1px solid #cfcfcf;border-radius:6px;padding:12px 11px 10px;',
            '  box-shadow:inset 0 0 0 1px #f3f3f3;font-family:Tahoma,"IRANSans","Segoe UI",sans-serif;}',
            '.mr-club{text-align:center;font-size:.74rem;font-weight:700;color:#333;letter-spacing:.2px;}',
            '.mr-doc{text-align:center;font-size:1.05rem;font-weight:800;margin-top:3px;color:#111;}',
            '.mr-dash{border-top:1px dashed #9e9e9e;margin:9px 0;}',
            '.mr-meta{display:flex;flex-direction:row;align-items:baseline;justify-content:space-between;gap:10px;flex-wrap:nowrap;}',
            '.mr-meta div{display:flex;align-items:baseline;gap:5px;font-size:.82rem;font-weight:700;color:#111;white-space:nowrap;}',
            '.mr-meta span{font-size:.72rem;font-weight:700;opacity:.85;}',
            '.mr-name{display:flex;justify-content:space-between;gap:10px;font-size:.76rem;color:#111;padding:2px 0;word-break:break-word;}',
            '.mr-name b{font-weight:800;}',
            '.mr-tbl{width:100%;border-collapse:collapse;border:1px solid #333;font-size:.7rem;color:#111;}',
            '.mr-tbl th{border-bottom:1px solid #333;padding:5px 3px;font-weight:800;text-align:center;background:#f7f7f7;}',
            '.mr-tbl td{border-bottom:1px dotted #a8a8a8;padding:5px 3px;text-align:center;font-weight:600;',
            '  font-variant-numeric:tabular-nums;direction:ltr;}',
            '.mr-tbl tr:last-child td{border-bottom:0;}',
            '.mr-tbl td.nm{text-align:right;direction:rtl;font-weight:700;}',
            '.mr-sum{border:1px solid #333;border-radius:4px;margin-top:8px;padding:7px 9px;display:flex;flex-direction:column;gap:4px;}',
            '.mr-sum div{display:flex;justify-content:space-between;align-items:baseline;gap:10px;font-size:.84rem;font-weight:800;color:#111;}',
            '.mr-sum span{font-size:.76rem;font-weight:700;opacity:.85;}',
            '.mr-note{text-align:center;font-size:.72rem;color:#333;margin:8px 0 6px;line-height:1.7;}',
            '.mr-footbox{border:1px solid #333;border-radius:4px;padding:7px 8px;text-align:center;font-size:.64rem;',
            '  line-height:1.8;color:#222;}',
            '.mr-actions{display:flex;margin-top:10px;}',
            '.mr-btn{flex:1;border:1px solid color-mix(in srgb,var(--g-text,#111) 26%,transparent);border-radius:14px;',
            '  padding:11px;font-size:.84rem;font-weight:800;background:transparent;color:inherit;cursor:pointer;}',
            '.mr-btn.primary{border-color:transparent;color:#fff;background:linear-gradient(135deg,var(--g-primary,#3F5F8E),color-mix(in srgb,var(--g-primary,#3F5F8E) 70%,#0b2c4d));}'
        ].join('');
        document.head.appendChild(st);
    }

    function esc(v) {
        return String(v == null ? '' : v)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    function money(n) { return Number(n || 0).toLocaleString('en-US'); }

    function faDate() {
        try {
            return new Date().toLocaleDateString('fa-IR', { year: 'numeric', month: '2-digit', day: '2-digit' });
        } catch (e) { return ''; }
    }

    function faTime() {
        try {
            return new Date().toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
        } catch (e) { return ''; }
    }

    // نام عضو فقط یک‌بار از سرور خوانده می‌شود (اختیاری)
    function loadName(cb) {
        if (memberName !== null) { cb(memberName); return; }
        if (!nameReq) {
            nameReq = fetch('/api/Profile/GetProfile', { credentials: 'same-origin' })
                .then(function (r) { return r.json(); })
                .then(function (res) {
                    memberName = (res && res.success && res.data && res.data.fullName) ? res.data.fullName : '';
                })
                .catch(function () { memberName = ''; });
        }
        nameReq.then(function () { cb(memberName || ''); });
    }

    function build(data, name) {
        var rows = data.rows || [];
        var body = '';
        rows.forEach(function (r) {
            var qty = Number(r.qty || 1) || 1;
            var unit = Number(r.amount || 0);
            body += '<tr>' +
                        '<td class="nm">' + esc(r.name) + '</td>' +
                        '<td>' + money(unit) + '</td>' +
                        '<td>' + money(qty) + '</td>' +
                        '<td>' + money(unit * qty) + '</td>' +
                    '</tr>';
        });

        var table = body
            ? '<table class="mr-tbl"><thead><tr><th>کالا</th><th>فی</th><th>تعداد</th><th>مبلغ</th></tr></thead><tbody>' +
              body + '</tbody></table>'
            : '';

        var totalLabel = data.totalLabel ? String(data.totalLabel).replace(/:$/, '') : 'مبلغ کل';
        var sum = '<div><span>' + esc(totalLabel) + ':</span><b>' + money(data.total) + ' ریال</b></div>';
        if (data.refNo) sum += '<div><span>شماره سند:</span><b>' + esc(data.refNo) + '</b></div>';
        if (data.paymentMethod) sum += '<div><span>روش پرداخت:</span><b>' + esc(data.paymentMethod) + '</b></div>';

        var party = data.party || name || '';
        var who = '';
        if (party) who += '<div class="mr-name"><b>نام:</b><span>' + esc(party) + '</span></div>';
        if (data.partySub) who += '<div class="mr-name"><span>' + esc(data.partySub) + '</span></div>';

        var club = data.club || window.CLUB || 'ایمن تردد تندیس';

        var html =
            '<div class="mr-card" role="dialog" aria-modal="true" aria-label="فیش تراکنش">' +
                '<div class="mr-head">' +
                    '<div class="mr-ok"><i class="bi bi-check-lg"></i></div>' +
                    '<p class="mr-title">تراکنش با موفقیت انجام شد</p>' +
                '</div>' +
                '<div class="mr-paper">' +
                    '<div class="mr-club">' + esc(club) + '</div>' +
                    '<div class="mr-doc">' + esc(data.title || 'فیش خرید') + '</div>' +
                    '<div class="mr-dash"></div>' +
                    '<div class="mr-meta">' +
                        '<div><span>ساعت:</span><b>' + esc(faTime()) + '</b></div>' +
                        '<div><span>تاریخ:</span><b>' + esc(faDate()) + '</b></div>' +
                    '</div>' +
                    (who ? '<div class="mr-dash"></div>' + who : '') +
                    (table ? '<div class="mr-dash"></div>' + table : '') +
                    '<div class="mr-sum">' + sum + '</div>' +
                    (data.note ? '<div class="mr-note">' + esc(data.note) + '</div>' : '<div class="mr-dash"></div>') +
                    '<div class="mr-footbox">' +
                        'ایمن تردد تندیس مرکز تخصصی<br>' +
                        'هوشمندسازی اماکن ورزشی<br>' +
                        'www.ittandis.com<br>' +
                        '۰۲۱-۳۷۵۴۹۰۰۰' +
                    '</div>' +
                '</div>' +
                '<div class="mr-actions">' +
                    '<button type="button" class="mr-btn primary" id="mrClose">پایان</button>' +
                '</div>' +
            '</div>';

        overlay.innerHTML = html;
        overlay.querySelector('#mrClose').addEventListener('click', close);
    }

    function onKey(e) { if (e.key === 'Escape') close(); }

    function close() {
        document.removeEventListener('keydown', onKey);
        if (overlay) { overlay.remove(); overlay = null; }
        lastData = null;
        var cb = onCloseCb;
        onCloseCb = null;
        if (typeof cb === 'function') cb();
    }

    function show(data, onClose) {
        injectCss();
        lastData = data || {};
        onCloseCb = onClose || null;

        if (overlay) { overlay.remove(); overlay = null; }
        overlay = document.createElement('div');
        overlay.className = 'mr-overlay';
        document.body.appendChild(overlay);

        overlay.addEventListener('click', function (e) { if (e.target === overlay) close(); });
        document.addEventListener('keydown', onKey);

        build(lastData, '');
        loadName(function (name) {
            if (overlay && lastData) build(lastData, name);
        });
    }

    window.MemberReceipt = { show: show, close: close };
})();
