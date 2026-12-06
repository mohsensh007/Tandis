/* ============================================================
   لایهٔ نشست عضو در پنل میز خدمات
   - عکس، نام و کد عضویت عضو را نشان می‌دهد
   - شمارندهٔ دایره‌ای قرمز دارد و با هر کلیک/لمس/اسکرول صفر می‌شود
   - تا وقتی نشست فعال است، هیچ صفحه‌ای کد ملی و رمز نمی‌پرسد
   ============================================================ */
(function () {
    'use strict';

    var host = document.getElementById('dkSessionHost');
    if (!host) return;

    var CIRC = 2 * Math.PI * 24;

    var card = document.createElement('div');
    card.className = 'dk-session-layer';
    card.id = 'dkSessionCard';
    card.setAttribute('aria-live', 'polite');
    card.innerHTML =
        '<div class="dk-session-photo">' +
            '<img id="dkSessionPhoto" alt="عکس عضو" />' +
            '<i class="bi bi-person-fill" id="dkSessionPhotoFallback" style="display:none"></i>' +
        '</div>' +
        '<div class="dk-session-info">' +
            '<b id="dkSessionName">—</b>' +
            '<span id="dkSessionMeta">—</span>' +
        '</div>' +
        '<div class="dk-session-timer" title="زمان باقی‌ماندهٔ نشست">' +
            '<svg viewBox="0 0 56 56" aria-hidden="true">' +
                '<circle class="dk-session-ring-bg" cx="28" cy="28" r="24"></circle>' +
                '<circle class="dk-session-ring-fg" id="dkSessionRing" cx="28" cy="28" r="24"></circle>' +
            '</svg>' +
            '<b id="dkSessionLeft">۰</b>' +
        '</div>' +
        '<button type="button" class="dk-session-close" id="dkSessionClose" title="بستن نشست عضو" aria-label="بستن نشست عضو">×</button>';
    host.appendChild(card);

    var nameEl = document.getElementById('dkSessionName');
    var metaEl = document.getElementById('dkSessionMeta');
    var photoEl = document.getElementById('dkSessionPhoto');
    var photoFallbackEl = document.getElementById('dkSessionPhotoFallback');
    var ringEl = document.getElementById('dkSessionRing');
    var leftEl = document.getElementById('dkSessionLeft');

    ringEl.style.strokeDasharray = String(CIRC);
    ringEl.style.strokeDashoffset = '0';

    var current = null;
    var suppressed = false;   // ✅ در حالت مهمان لایهٔ نشست باز نمی‌شود
    var total = 60;
    var left = 0;
    var lastTouch = 0;
    var listeners = [];

    function faNum(n) {
        try { return Number(n || 0).toLocaleString('fa-IR'); }
        catch (e) { return String(n || 0); }
    }

    function paint() {
        var span = Math.max(1, total);
        var ratio = Math.max(0, Math.min(1, left / span));
        ringEl.style.strokeDashoffset = String(CIRC * (1 - ratio));
        leftEl.textContent = left > 99 ? '۹۹+' : faNum(left);
    }

    function hide() {
        current = null;
        card.classList.remove('show');
        document.body.classList.remove('has-desk-session');
        notify();
    }

    function apply(data) {
        if (suppressed || !data || !data.active) { hide(); return; }

        var changedMember = !current || current.memberID !== data.memberID;
        current = {
            memberID: data.memberID,
            fullName: data.fullName || '',
            nationalCode: data.nationalCode || '',
            remaining: data.remaining,
            seconds: data.seconds || total
        };
        total = current.seconds || 60;
        left = current.remaining;

        card.classList.add('show');
        document.body.classList.add('has-desk-session');
        nameEl.textContent = current.fullName || current.nationalCode || '—';
        metaEl.textContent = 'کد عضویت: ' + faNum(current.memberID) + '  •  کد ملی: ' + faNum(current.nationalCode);

        if (changedMember) {
            photoEl.style.display = 'none';
            photoFallbackEl.style.display = '';
            photoEl.onload = function () {
                photoEl.style.display = 'block';
                photoFallbackEl.style.display = 'none';
            };
            photoEl.onerror = function () {
                photoEl.style.display = 'none';
                photoFallbackEl.style.display = '';
            };
            photoEl.src = '/api/Desk/MemberSession/Photo?v=' + current.memberID;
        }

        paint();
        notify();
    }

    function notify() {
        for (var i = 0; i < listeners.length; i++) {
            try { listeners[i](current); } catch (e) { }
        }
    }

    function post(path) {
        return fetch(path, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json' },
            body: '{}'
        }).then(function (r) { return r.json(); });
    }

    function refresh() {
        if (suppressed) return;
        post('/api/Desk/MemberSession').then(function (r) {
            if (!r || !r.success || !r.active) return hide();
            apply({
                active: true,
                memberID: r.data.memberID,
                fullName: r.data.fullName,
                nationalCode: r.data.nationalCode,
                remaining: r.data.remaining,
                seconds: r.data.seconds
            });
        }).catch(function () { });
    }

    function touch() {
        if (!current) return;
        var now = Date.now();
        if (now - lastTouch < 1200) return;
        lastTouch = now;
        post('/api/Desk/MemberSession/Touch').then(function (r) {
            if (!r || !r.success || !r.active) { hide(); return; }
            total = r.seconds || total;
            left = r.remaining;
            paint();
        }).catch(function () { });
    }

    document.getElementById('dkSessionClose').addEventListener('click', function () {
        post('/api/Desk/MemberSession/Close').then(function () { hide(); });
    });

    ['pointerdown', 'mousedown', 'touchstart', 'keydown', 'wheel', 'scroll'].forEach(function (ev) {
        document.addEventListener(ev, touch, { passive: true });
    });

    setInterval(function () {
        if (!current) return;
        left = Math.max(0, left - 1);
        if (left <= 0) { hide(); return; }
        paint();
    }, 1000);

    refresh();
    setInterval(refresh, 5000);

    window.DeskSession = {
        get: function () { return current; },
        onChange: function (fn) {
            if (typeof fn !== 'function') return;
            listeners.push(fn);
            fn(current);
        },
        refresh: refresh,
        suppress: function (on) {
            on = !!on;
            if (on === suppressed) return;
            suppressed = on;
            if (suppressed) hide(); else refresh();
        }
    };
})();
