// homeguard-timeline.js
// Self-contained pan/zoom timeline — no external charting library.
// One instance per host element; state lives in a closure per instance (see _createInstance).

window.homeGuardTimeline = {
    _instances: {},

    LW: 170,          // label column width
    LW_NARROW: 104,   // ... on a phone, where 170 would take half the screen
    NARROW: 520,
    DRAG_START: 5,    // px a pointer must travel before a press becomes a pan
    RH: 50,    // row height
    BTN: 28,   // event button size (square)
    MS: 86400000,
    MIN_MPP: 86400000 / 8,
    MAX_MPP: 400 * 86400000,
    ZOOM_FACTOR: 1.2,

    // Язык и подписи приходят из Blazor: строки лежат в resx, а не здесь, и формат
    // дат/чисел должен совпадать с остальным приложением.
    _locale: 'en-GB',
    _labels: {},
    _statuses: {},

    _lbl(key, fallback) {
        return this._labels[key] || fallback;
    },

    create(elementId, rowsJson, dotNetRef, optionsJson) {
        const host = document.getElementById(elementId);
        if (!host) return;

        if (optionsJson) {
            const opts = JSON.parse(optionsJson);
            this._locale = opts.locale || this._locale;
            this._labels = opts.labels || {};
            this._statuses = opts.statuses || {};
        }

        const inst = this._buildInstance(host);
        inst.dotNetRef = dotNetRef;
        inst.rows = this._parseRows(rowsJson);
        this._instances[elementId] = inst;
        this._fitToData(inst);
        inst.render();
    },

    update(elementId, rowsJson) {
        const inst = this._instances[elementId];
        if (!inst) return;
        inst.rows = this._parseRows(rowsJson);

        // The card describes an event that may have changed or gone (a prediction just
        // turned into a planned record): point it at the new data, or close it.
        if (inst.selEv) {
            const id = inst.selEv.ev.id;
            const row = inst.rows.find(r => r.events.some(e => e.id === id));
            inst.selEv = row ? { ev: row.events.find(e => e.id === id), row } : null;
            inst.updateCard();
        }
        inst.render();
    },

    // factor > 1 zooms in, around the middle of the visible range.
    zoom(elementId, factor) {
        const inst = this._instances[elementId];
        if (!inst) return;
        this._zoomAt(inst, inst.tw / 2, 1 / factor);
        inst.render();
    },

    fit(elementId) {
        const inst = this._instances[elementId];
        if (!inst) return;
        this._fitToData(inst);
        inst.render();
    },

    focusToday(elementId) {
        const inst = this._instances[elementId];
        if (!inst) return;
        inst.vs = Date.now() - inst.tw * inst.mpp * 0.65;
        inst.render();
    },

    destroy(elementId) {
        const inst = this._instances[elementId];
        if (!inst) return;
        inst.resizeObserver.disconnect();
        cancelAnimationFrame(inst.frame);
        window.removeEventListener('pointermove', inst.onPointerMove);
        window.removeEventListener('pointerup', inst.onPointerEnd);
        window.removeEventListener('pointercancel', inst.onPointerEnd);
        inst.host.innerHTML = '';
        delete this._instances[elementId];
    },

    // ── Data ─────────────────────────────────────────────────────────────────

    _parseRows(json) {
        return JSON.parse(json).map(r => ({
            ...r,
            events: r.events
                .map(e => ({ ...e, dateObj: this._parseDate(e.date) }))
                .sort((a, b) => a.dateObj - b.dateObj),
            marks: (r.marks || []).map(m => ({ ...m, dateObj: this._parseDate(m.date) })),
        }));
    },

    _parseDate(iso) {
        const [y, m, d] = iso.split('-').map(Number);
        return new Date(y, m - 1, d);
    },

    _fitToData(inst) {
        this._measure(inst);
        const dates = inst.rows.flatMap(r => r.events.map(e => e.dateObj.getTime()));
        if (dates.length === 0) {
            inst.vs = new Date().getTime() - 365 * this.MS;
            inst.mpp = (730 * this.MS) / Math.max(1, inst.tw);
            return;
        }
        const mn = Math.min(...dates), mx = Math.max(...dates);
        const pad = Math.max((mx - mn) * 0.08, 30 * this.MS);
        const span = Math.max(mx - mn + pad * 2, this.MS);
        inst.mpp = Math.max(this.MIN_MPP, Math.min(this.MAX_MPP, span / Math.max(1, inst.tw)));
        inst.vs = mn - pad;
    },

    // ── HTML helpers ─────────────────────────────────────────────────────────

    _esc(s) {
        if (s === null || s === undefined) return '';
        return String(s)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    },

    _fmtSpan(days) {
        if (days <= 0) return '';
        if (days < 7) return this._fmtUnit(days, 'day');
        if (days < 30) return this._fmtUnit(Math.round(days / 7), 'week');
        // Rounding the month count can itself hit 12 (e.g. a 2-years-minus-a-day warranty
        // span) — that must carry into a year rather than ever displaying "12mo".
        const months = days < 365 ? Math.round(days / 30) : Math.round((days % 365) / 30);
        const years = Math.floor(days / 365) + (months >= 12 ? 1 : 0);
        return [
            years ? this._fmtUnit(years, 'year') : '',
            months % 12 ? this._fmtUnit(months, 'month') : '',
        ].filter(Boolean).join(' ');
    },

    _fmtUnit(n, unit) {
        return new Intl.NumberFormat(this._locale, { style: 'unit', unit, unitDisplay: 'narrow' }).format(n);
    },

    _fmtDate(d) {
        return d.toLocaleDateString(this._locale, { day: 'numeric', month: 'short', year: 'numeric' });
    },

    _fmtNum(n, digits) {
        return Number(n).toLocaleString(this._locale, digits ? { minimumFractionDigits: digits, maximumFractionDigits: digits } : {});
    },

    // ── Instance construction ───────────────────────────────────────────────

    _buildInstance(host) {
        host.classList.add('hg-tl');
        host.innerHTML = `
            <div class="hg-tl-grid">
                <div class="hg-tl-axis-row">
                    <div class="hg-tl-label-header"></div>
                    <div class="hg-tl-axis-area"></div>
                </div>
                <div class="hg-tl-rows"></div>
                <div class="hg-tl-cursor-overlay">
                    <div class="hg-tl-cursor-line"></div>
                    <div class="hg-tl-date-badge"></div>
                </div>
            </div>
            <div class="hg-tl-card">
                <div class="hg-tl-card-hdr">
                    <div class="hg-tl-card-hdr-text">
                        <div class="hg-tl-card-title"></div>
                        <div class="hg-tl-card-sub"></div>
                    </div>
                    <button type="button" class="hg-tl-card-close">✕</button>
                </div>
                <div class="hg-tl-card-body">
                    <div class="hg-tl-card-fields"></div>
                    <div class="hg-tl-card-actions"></div>
                </div>
            </div>`;

        const inst = {
            host,
            grid: host.querySelector('.hg-tl-grid'),
            labelHeader: host.querySelector('.hg-tl-label-header'),
            axisArea: host.querySelector('.hg-tl-axis-area'),
            rowsContainer: host.querySelector('.hg-tl-rows'),
            cursorOverlay: host.querySelector('.hg-tl-cursor-overlay'),
            cursorLine: host.querySelector('.hg-tl-cursor-line'),
            dateBadge: host.querySelector('.hg-tl-date-badge'),
            card: host.querySelector('.hg-tl-card'),
            cardTitle: host.querySelector('.hg-tl-card-title'),
            cardSub: host.querySelector('.hg-tl-card-sub'),
            cardFields: host.querySelector('.hg-tl-card-fields'),
            cardActions: host.querySelector('.hg-tl-card-actions'),
            cardClose: host.querySelector('.hg-tl-card-close'),
            rows: [],
            vs: 0, mpp: 1, tw: 900, lw: this.LW,
            selEv: null, hovId: null, mousePos: null, frame: 0,
            pointers: new Map(),   // pressed pointers: id -> clientX
            gesture: null,         // the pan or pinch in progress
        };

        // A drag fires far more events than the screen has frames; one render per frame is enough.
        inst.render = () => {
            if (inst.frame) return;
            inst.frame = requestAnimationFrame(() => {
                inst.frame = 0;
                this._render(inst);
            });
        };
        inst.updateOverlay = () => this._updateOverlay(inst);
        inst.updateBadge = () => this._updateBadge(inst);
        inst.updateCard = () => this._updateCard(inst);

        inst.resizeObserver = new ResizeObserver(() => inst.render());
        inst.resizeObserver.observe(inst.grid);

        // ── Pan and pinch: mouse, touch and pen alike ────────────────────────
        // CSS leaves vertical swipes to the page (touch-action: pan-y); when the browser
        // takes one over it says so with pointercancel.
        const startGesture = () => {
            const xs = [...inst.pointers.values()];
            inst.gesture = xs.length === 0 ? null : {
                active: false,
                x: this._mid(xs), spread: this._spread(xs),
                vs: inst.vs, mpp: inst.mpp,
            };
        };

        inst.rowsContainer.addEventListener('pointerdown', e => {
            if (e.pointerType === 'mouse' && e.button !== 0) return;
            if (e.clientX - inst.rowsContainer.getBoundingClientRect().left < inst.lw) return;
            inst.pointers.set(e.pointerId, e.clientX);
            startGesture();
        });

        inst.onPointerMove = e => {
            const rect = inst.rowsContainer.getBoundingClientRect();

            // A finger has no hover: the cursor line is for the mouse only.
            if (e.pointerType === 'mouse') {
                const tx = e.clientX - rect.left - inst.lw;
                const inGrid = tx >= 0 && tx <= inst.tw && e.clientY >= rect.top && e.clientY <= rect.bottom;
                inst.mousePos = inGrid ? { tx } : null;
            }

            // Released where nobody told us, e.g. outside the window before the pan began.
            if (e.pointerType === 'mouse' && !e.buttons) inst.onPointerEnd(e);

            if (!inst.pointers.has(e.pointerId)) {
                if (e.pointerType === 'mouse' && !inst.hovId) inst.updateOverlay();
                return;
            }

            inst.pointers.set(e.pointerId, e.clientX);
            const g = inst.gesture;
            const xs = [...inst.pointers.values()];
            const x = this._mid(xs), spread = this._spread(xs);

            if (!g.active) {
                if (Math.max(Math.abs(x - g.x), Math.abs(spread - g.spread)) < this.DRAG_START) return;
                g.active = true;
                inst.rowsContainer.style.cursor = 'grabbing';
                // Rendering replaces the element under the finger; the container stays.
                inst.pointers.forEach((_, id) => inst.rowsContainer.setPointerCapture(id));
            }

            // The date that was under the fingers stays under them.
            const at = g.vs + (g.x - rect.left - inst.lw) * g.mpp;
            if (xs.length > 1) inst.mpp = this._clampMpp(g.mpp * Math.max(g.spread, 20) / Math.max(spread, 20));
            inst.vs = at - (x - rect.left - inst.lw) * inst.mpp;
            inst.render();
        };
        window.addEventListener('pointermove', inst.onPointerMove);

        inst.onPointerEnd = e => {
            if (!inst.pointers.delete(e.pointerId)) return;
            inst.rowsContainer.style.cursor = '';
            startGesture();                      // the finger left on screen goes on panning
        };
        window.addEventListener('pointerup', inst.onPointerEnd);
        window.addEventListener('pointercancel', inst.onPointerEnd);

        inst.rowsContainer.addEventListener('mouseleave', () => {
            inst.mousePos = null;
            inst.updateOverlay();
        });

        // The plain wheel belongs to the page. Ctrl/Cmd + wheel zooms, which is also what a
        // touchpad pinch arrives as; a sideways wheel pans.
        inst.grid.addEventListener('wheel', e => {
            const tx = e.clientX - inst.rowsContainer.getBoundingClientRect().left - inst.lw;
            if (tx < 0 || tx > inst.tw) return;

            const sideways = e.shiftKey ? (e.deltaX || e.deltaY) : e.deltaX;
            if (e.ctrlKey || e.metaKey)
                this._zoomAt(inst, tx, e.deltaY > 0 ? this.ZOOM_FACTOR : 1 / this.ZOOM_FACTOR);
            else if (e.shiftKey || Math.abs(sideways) > Math.abs(e.deltaY))
                inst.vs += sideways * inst.mpp;
            else
                return;

            e.preventDefault();
            inst.render();
        }, { passive: false });

        inst.cardClose.addEventListener('click', () => {
            inst.selEv = null;
            inst.updateCard();
            inst.render();
        });

        return inst;
    },

    _mid(xs) { return xs.reduce((sum, x) => sum + x, 0) / xs.length; },
    _spread(xs) { return Math.max(...xs) - Math.min(...xs); },
    _clampMpp(mpp) { return Math.max(this.MIN_MPP, Math.min(this.MAX_MPP, mpp)); },

    _zoomAt(inst, tx, factor) {
        const anchor = inst.vs + tx * inst.mpp;
        inst.mpp = this._clampMpp(inst.mpp * factor);
        inst.vs = anchor - tx * inst.mpp;
    },

    _measure(inst) {
        const width = inst.grid.clientWidth;
        inst.lw = width < this.NARROW ? this.LW_NARROW : this.LW;
        inst.tw = width - inst.lw;
        inst.labelHeader.style.width = inst.labelHeader.style.minWidth = inst.lw + 'px';
    },

    // ── Rendering ────────────────────────────────────────────────────────────

    _toX(inst, date) {
        return (date.getTime() - inst.vs) / inst.mpp;
    },

    _adjPos(inst, events) {
        const pos = events.map(ev => this._toX(inst, ev.dateObj));
        for (let i = 1; i < pos.length; i++)
            if (pos[i] < pos[i - 1] + this.BTN + 1) pos[i] = pos[i - 1] + this.BTN + 1;
        return pos;
    },

    // Steps of the axis, finest first. Weeks start on Monday, the rest on the 1st.
    TICK_STEPS: [
        { days: 7, minPx: 54 }, { days: 14, minPx: 54 },
        { months: 1, minPx: 48 }, { months: 2, minPx: 48 }, { months: 3, minPx: 48 }, { months: 6, minPx: 48 },
        { months: 12, minPx: 48 }, { months: 24, minPx: 48 }, { months: 60, minPx: 48 }, { months: 120, minPx: 48 },
    ],

    _getTicks(inst) {
        const step = this.TICK_STEPS.find(s =>
            (s.days || s.months * 30.4) * this.MS / inst.mpp >= s.minPx) || this.TICK_STEPS.at(-1);
        const first = new Date(inst.vs), end = inst.vs + inst.mpp * inst.tw;

        // Calendar arithmetic rather than milliseconds: months differ in length, and so do
        // the days on which the clocks change.
        let at;
        if (step.days) {
            const monday = new Date(2024, 0, 1);
            const weeks = step.days / 7;
            const n = Math.floor(Math.round((first - monday) / this.MS) / step.days);
            at = i => new Date(2024, 0, 1 + (n + i) * 7 * weeks);
        } else {
            const n = Math.floor((first.getFullYear() * 12 + first.getMonth()) / step.months);
            at = i => new Date(0, (n + i) * step.months - 1900 * 12, 1);
        }

        const dates = [];
        for (let i = 0; at(i).getTime() <= end; i++)
            if (at(i).getTime() >= inst.vs) dates.push(at(i));
        return { step, dates };
    },

    _fmtTick(step, d) {
        if (step.days) return d.toLocaleDateString(this._locale, { day: 'numeric', month: 'short' });
        if (d.getMonth() === 0) return String(d.getFullYear());
        return d.toLocaleDateString(this._locale, { month: 'short' });
    },

    _render(inst) {
        const BTN = this.BTN, RH = this.RH;
        this._measure(inst);
        if (inst.tw <= 0) return;

        // Every element is about to be replaced, so the hovered one will never say goodbye.
        inst.hovId = null;

        const { step, dates: ticks } = this._getTicks(inst);
        const y1 = new Date(inst.vs).getFullYear(), y2 = new Date(inst.vs + inst.tw * inst.mpp).getFullYear();
        inst.labelHeader.textContent = y1 === y2 ? y1 : `${y1} – ${y2}`;
        const today = new Date();
        const todayX = this._toX(inst, today);

        // axis
        inst.axisArea.innerHTML = '';
        ticks.forEach(t => {
            const x = this._toX(inst, t);
            const el = document.createElement('div');
            el.className = 'hg-tl-axis-tick';
            el.style.left = x + 'px';
            el.innerHTML = `<span>${this._fmtTick(step, t)}</span><div></div>`;
            inst.axisArea.appendChild(el);
        });
        if (todayX >= 0 && todayX <= inst.tw) {
            const td = document.createElement('div');
            td.className = 'hg-tl-today-line';
            td.style.left = todayX + 'px';
            inst.axisArea.appendChild(td);
        }

        // rows
        inst.rowsContainer.innerHTML = '';

        inst.rows.forEach(row => {
            const rowEl = document.createElement('div');
            rowEl.className = 'hg-tl-row' + (row.group ? ' hg-tl-row-gstart' : '');

            const lc = document.createElement('div');
            lc.className = 'hg-tl-label-cell';
            lc.style.cssText = `width:${inst.lw}px;min-width:${inst.lw}px`;
            if (row.group) {
                const g = document.createElement('div');
                g.className = 'hg-tl-lgroup';
                g.textContent = row.group;
                lc.appendChild(g);
            }
            const n = document.createElement('div');
            n.className = 'hg-tl-lname';
            n.textContent = row.label;
            lc.appendChild(n);
            rowEl.appendChild(lc);

            const cell = document.createElement('div');
            cell.className = 'hg-tl-tcell';

            ticks.forEach(t => {
                const x = this._toX(inst, t);
                if (x < 0 || x > inst.tw) return;
                const tl = document.createElement('div');
                tl.className = 'hg-tl-tick-line';
                tl.style.left = x + 'px';
                cell.appendChild(tl);
            });
            if (todayX >= 0 && todayX <= inst.tw) {
                const td = document.createElement('div');
                td.className = 'hg-tl-today-line hg-tl-today-line-row';
                td.style.left = todayX + 'px';
                cell.appendChild(td);
            }

            // meter-reading ticks — thin marks along the bottom edge of the row
            row.marks.forEach((mk, mi) => {
                const x = this._toX(inst, mk.dateObj);
                if (x < -2 || x > inst.tw + 2) return;

                const mkEl = document.createElement('div');
                mkEl.className = 'hg-tl-meter-mark';
                mkEl.style.left = (x - 2) + 'px';
                mkEl.addEventListener('mouseenter', () => {
                    inst.hovId = `mk-${row.id}-${mi}`;
                    mkEl.classList.add('hg-tl-meter-mark-hov');
                    const src = mk.source ? ` · ${this._statuses[mk.source] || mk.source}` : '';
                    inst.dateBadge.textContent =
                        `${this._fmtDate(mk.dateObj)} · ${this._fmtNum(mk.value)}${mk.unit ? ' ' + mk.unit : ''}${src}`;
                    inst.dateBadge.style.display = 'block';
                });
                mkEl.addEventListener('mouseleave', () => {
                    inst.hovId = null;
                    mkEl.classList.remove('hg-tl-meter-mark-hov');
                    inst.updateBadge();
                });
                cell.appendChild(mkEl);
            });

            // Planned records are informational markers, not visits: they don't join the
            // interval chain, so the block between Completed and Predicted stays unbroken.
            const anchors = row.events.filter(ev => ev.status !== 'Planned');
            const plannedEvents = row.events.filter(ev => ev.status === 'Planned');

            const pos = this._adjPos(inst, anchors);

            // interval blocks — strictly between consecutive anchor buttons
            anchors.slice(0, -1).forEach((ev, i) => {
                const nev = anchors[i + 1];
                const x1 = pos[i] + BTN, x2 = pos[i + 1];
                const cx = Math.max(0, x1), ce = Math.min(inst.tw, x2), cw = ce - cx;
                if (cw < 1) return;

                const days = Math.round((nev.dateObj - ev.dateObj) / this.MS);   // a clock change makes it uneven
                const ts = this._fmtSpan(days);
                const delta = (ev.meterReading != null && nev.meterReading != null && nev.meterReading > ev.meterReading)
                    ? `+${this._fmtNum(nev.meterReading - ev.meterReading)}${nev.meterUnit ? ' ' + nev.meterUnit : ''}`
                    : null;
                const label = [ts, delta].filter(Boolean).join(' · ');
                const pred = nev.isPredicted;

                const ib = document.createElement('div');
                ib.className = 'hg-tl-iblock';
                ib.style.cssText = `left:${cx}px;width:${cw}px;top:${(RH - BTN) / 2}px;height:${BTN}px;`;
                const getBg = h => pred ? (h ? '#bbb' : '#e0e0e0') : (h ? row.color + '88' : row.color + '28');
                ib.style.background = getBg(false);

                if (cw > 44) {
                    const sp = document.createElement('span');
                    sp.className = 'hg-tl-ilabel';
                    sp.textContent = label;
                    ib.appendChild(sp);
                }
                ib.addEventListener('mouseenter', e => {
                    e.stopPropagation();
                    ib.style.background = getBg(true);
                    const sp = ib.querySelector('span');
                    if (sp) sp.style.fontWeight = '600';
                });
                ib.addEventListener('mouseleave', () => {
                    ib.style.background = getBg(false);
                    const sp = ib.querySelector('span');
                    if (sp) sp.style.fontWeight = '400';
                });
                cell.appendChild(ib);
            });

            // event buttons (anchors: completed services, warranty points, predictions)
            anchors.forEach((ev, i) => {
                const x = pos[i];
                if (x + BTN < -4 || x > inst.tw + 4) return;

                const isExpiry = ev.isExpiry;
                const isPredicted = ev.isPredicted;
                const isSel = inst.selEv && inst.selEv.ev.id === ev.id;
                const base = isPredicted ? '#aaa' : isExpiry ? '#ef4444' : row.color;

                const btn = document.createElement('div');
                btn.className = 'hg-tl-evbtn' + (isPredicted ? ' hg-tl-evbtn-pred' : '');
                btn.style.cssText = `left:${x}px;top:${(RH - BTN) / 2}px;width:${BTN}px;height:${BTN}px;border-color:${base};`;
                const fillAlpha = isSel ? '' : (isPredicted ? '88' : 'cc');
                btn.style.background = base + fillAlpha;
                if (isSel) {
                    btn.style.outline = '2px solid white';
                    btn.style.boxShadow = `0 0 0 3px ${base}55`;
                    btn.style.transform = 'scale(1.1)';
                }
                if (isExpiry) btn.textContent = '✕';

                btn.addEventListener('mouseenter', e => {
                    e.stopPropagation();
                    inst.hovId = ev.id;
                    btn.style.background = base;
                    btn.style.transform = 'scale(1.15)';
                    btn.style.boxShadow = `0 2px 8px ${base}66`;
                    inst.dateBadge.textContent = this._fmtDate(ev.dateObj) +
                        (ev.meterReading != null ? ` · ${this._fmtNum(ev.meterReading)}${ev.meterUnit ? ' ' + ev.meterUnit : ''}` : '');
                    inst.dateBadge.style.display = 'block';
                });
                btn.addEventListener('mouseleave', () => {
                    inst.hovId = null;
                    btn.style.background = isSel ? base : base + fillAlpha;
                    btn.style.transform = isSel ? 'scale(1.1)' : 'scale(1)';
                    btn.style.boxShadow = isSel ? `0 0 0 3px ${base}55` : 'none';
                    inst.updateBadge();
                });
                btn.addEventListener('click', () => {
                    inst.hovId = null;
                    inst.selEv = (inst.selEv && inst.selEv.ev.id === ev.id) ? null : { ev, row };
                    inst.updateCard();
                    inst.render();
                });
                cell.appendChild(btn);
            });

            // Planned markers — small, faded, sitting ON the interval line: info, not a visit.
            plannedEvents.forEach(ev => {
                const PB = 14;
                const x = this._toX(inst, ev.dateObj) - PB / 2;
                if (x + PB < -4 || x > inst.tw + 4) return;

                const isSel = inst.selEv && inst.selEv.ev.id === ev.id;
                const base = row.color;

                const btn = document.createElement('div');
                btn.className = 'hg-tl-evbtn hg-tl-evbtn-planned';
                btn.style.cssText = `left:${x}px;top:${(RH - PB) / 2}px;width:${PB}px;height:${PB}px;border-color:${base}aa;`;
                btn.style.background = isSel ? base : base + '44';
                if (isSel) {
                    btn.style.outline = '2px solid white';
                    btn.style.boxShadow = `0 0 0 3px ${base}55`;
                }

                btn.addEventListener('mouseenter', e => {
                    e.stopPropagation();
                    inst.hovId = ev.id;
                    btn.style.background = base;
                    btn.style.transform = 'scale(1.25)';
                    inst.dateBadge.textContent = `${this._statuses.Planned || 'Planned'} · ${this._fmtDate(ev.dateObj)}` +
                        (ev.meterReading != null ? ` · ${this._fmtNum(ev.meterReading)}${ev.meterUnit ? ' ' + ev.meterUnit : ''}` : '');
                    inst.dateBadge.style.display = 'block';
                });
                btn.addEventListener('mouseleave', () => {
                    inst.hovId = null;
                    btn.style.background = isSel ? base : base + '44';
                    btn.style.transform = 'scale(1)';
                    inst.updateBadge();
                });
                btn.addEventListener('click', () => {
                    inst.hovId = null;
                    inst.selEv = (inst.selEv && inst.selEv.ev.id === ev.id) ? null : { ev, row };
                    inst.updateCard();
                    inst.render();
                });
                cell.appendChild(btn);
            });

            rowEl.appendChild(cell);
            inst.rowsContainer.appendChild(rowEl);
        });

        this._updateOverlay(inst);
    },

    _updateOverlay(inst) {
        const h = inst.rowsContainer.offsetHeight;
        inst.cursorOverlay.style.height = h + 'px';
        if (inst.mousePos && !inst.hovId) {
            inst.cursorLine.style.left = (inst.lw + inst.mousePos.tx) + 'px';
            inst.cursorLine.style.height = h + 'px';
            inst.cursorLine.style.display = 'block';
        } else {
            inst.cursorLine.style.display = 'none';
        }
        this._updateBadge(inst);
    },

    _updateBadge(inst) {
        if (inst.hovId) return;
        if (inst.mousePos) {
            inst.dateBadge.style.display = 'block';
            inst.dateBadge.textContent = this._fmtDate(new Date(inst.vs + inst.mousePos.tx * inst.mpp));
        } else {
            inst.dateBadge.style.display = 'none';
        }
    },

    _updateCard(inst) {
        if (!inst.selEv) {
            inst.card.style.display = 'none';
            return;
        }
        const { ev, row } = inst.selEv;
        inst.card.style.display = 'block';
        inst.cardTitle.textContent = ev.title || row.label;
        inst.cardSub.textContent = ev.equipmentName || row.group || '';
        inst.cardSub.style.borderLeftColor = row.color;

        const items = [
            [this._lbl('date', 'Date'), this._fmtDate(ev.dateObj)],
        ];
        if (ev.isPredicted) items.push([this._lbl('status', 'Status'), this._lbl('predicted', 'Predicted')]);
        else if (ev.status) items.push([this._lbl('status', 'Status'), this._statuses[ev.status] || ev.status]);
        if (ev.meterReading != null) items.push([this._lbl('meterReading', 'Meter reading'), this._fmtNum(ev.meterReading) + (ev.meterUnit ? ' ' + ev.meterUnit : '')]);
        if (ev.cost != null) items.push([this._lbl('cost', 'Cost'), this._fmtNum(ev.cost, 2) + ' ' + (ev.currency || '€')]);
        if (ev.serviceProvider) items.push([this._lbl('provider', 'Provider'), ev.serviceProvider]);
        if (ev.isStart) items.push([this._lbl('event', 'Event'),
            ev.contractId ? this._lbl('contractStart', 'Contract starts') : this._lbl('warrantyStart', 'Warranty start')]);
        if (ev.isExpiry) items.push([this._lbl('event', 'Event'),
            ev.contractId ? this._lbl('contractEnd', 'Contract ends') : this._lbl('warrantyExpiry', 'Warranty expiry')]);
        if (ev.notes) items.push([this._lbl('notes', 'Notes'), ev.notes]);

        inst.cardFields.innerHTML = items.map(([k, v]) =>
            `<div class="hg-tl-cf"><div class="hg-tl-cf-lbl">${this._esc(k)}</div><div class="hg-tl-cf-val">${this._esc(v)}</div></div>`
        ).join('');

        inst.cardActions.innerHTML = '';

        if (ev.isPredicted && ev.ruleId) {
            this._addCardAction(inst, '⚡', this._lbl('materializeNow', 'Materialize now'), () => {
                if (inst.dotNetRef) inst.dotNetRef.invokeMethodAsync('NotifyMaterializeRequested', ev.ruleId);
            });
            if (ev.equipmentId) {
                this._addCardAction(inst, '↻', this._lbl('openRule', 'Open recurring rule'), `/equipment/${ev.equipmentId}?editRule=${ev.ruleId}`);
            }
        } else if (ev.recordId && ev.equipmentId) {
            this._addCardAction(inst, '✎', this._lbl('editRecord', 'Edit record'), `/equipment/${ev.equipmentId}?editService=${ev.recordId}`);
        } else if (ev.contractId) {
            this._addCardAction(inst, '✎', this._lbl('openContract', 'Open contract'), `/contracts/${ev.contractId}`);
        }
    },

    // hrefOrClick: a URL string (renders an <a>) or a click handler function (renders a <button>).
    _addCardAction(inst, glyph, tooltip, hrefOrClick) {
        const isLink = typeof hrefOrClick === 'string';
        const el = document.createElement(isLink ? 'a' : 'button');
        if (isLink) el.href = hrefOrClick;
        else { el.type = 'button'; el.addEventListener('click', hrefOrClick); }
        el.className = 'hg-tl-card-action';
        el.title = tooltip;
        el.setAttribute('aria-label', tooltip);
        el.textContent = glyph;
        inst.cardActions.appendChild(el);
    },
};
