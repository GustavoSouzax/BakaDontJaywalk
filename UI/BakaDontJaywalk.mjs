/*!
 * Cities: Skylines II UI Module
 *
 * Id: BakaDontJaywalk
 * Author: citiesmods
 * Version: 0.3.0
 * Dependencies:
 */
const icon = "coui://ui-mods/images/BakaDontJaywalk-Pedestre.svg";
const name = "Baka! Don't Jaywalk!";
const positionKey = "BakaDontJaywalk.panelPosition.v1";
const row = { display: "flex", flexDirection: "row", alignItems: "center" };
const panel = {
    position: "absolute", width: "344rem", maxWidth: "100vw", display: "flex", flexDirection: "column",
    color: "#f4f7fa", backgroundColor: "rgba(30,44,55,0.98)", borderRadius: "6rem",
    fontSize: "14rem", maxHeight: "80vh", pointerEvents: "auto"
};
const control = {
    color: "white", backgroundColor: "#394e5e", borderRadius: "4rem", padding: "5rem 7rem", whiteSpace: "normal", minWidth: 0, overflowWrap: "anywhere"
};
const muted = { color: "#c6d5de", fontSize: "12rem" };
const full = { width: "100%", boxSizing: "border-box", marginTop: "6rem" };
const half = { flexGrow: 1, flexBasis: 0 };
const left = { ...half, marginRight: "5rem" };

function loadPosition() {
    try {
        const p = JSON.parse(window.localStorage.getItem(positionKey));
        if (p && [p.x, p.y].every(n => Number.isFinite(n) && n >= 0 && n <= 1)) return p;
    } catch { /* Storage may be unavailable in the UI host. */ }
    return null;
}

// Use the same embedded translations as the native settings screen.
function connectionCount(labels, count) {
    if (count === 1) return labels.oneConnection;
    let format = labels.connections;
    if (labels.connectionsFew) {
        const units = count % 10, teens = count % 100;
        if (units >= 2 && units <= 4 && (teens < 12 || teens > 14)) format = labels.connectionsFew;
        else if (labels.locale !== "ru-RU" || units !== 1 || teens === 11) format = labels.connectionsMany;
    }
    return format.replace("{n}", String(count));
}

export default function register(registry) {
    const React = window.React || window.react;
    const api = window["cs2/api"] || window.cs2.api;
    const ui = window["cs2/ui"];
    const h = React.createElement;
    const bind = (key, initial = false) => api.bindValue("BakaDontJaywalk", key, initial);
    const send = (key, ...args) => api.trigger("BakaDontJaywalk", key, ...args);
    const active = bind("active"), mode = bind("mode", 0), part = bind("part", 0);
    const blocked = bind("blocked"), connections = bind("connections", 0), filtered = bind("filtered", 0);
    const canUndo = bind("canUndo"), hasRules = bind("hasRules"), continuous = bind("continuous");
    const feedback = bind("feedback", 0), translations = bind("labels", "");
    const toggleKey = bind("toggleLabel", ""), undoKey = bind("undoLabel", "");
    let lastText, dictionary;
    let position = loadPosition();

    function savePosition(value) {
        position = value;
        try {
            if (value) window.localStorage.setItem(positionKey, JSON.stringify(value));
            else window.localStorage.removeItem(positionKey);
        } catch { /* Keep the last position for this session. */ }
    }

    function PanelFrame({ anchor, labels, children }) {
        const layer = React.useRef(null), box = React.useRef(null), grip = React.useRef(null);
        React.useLayoutEffect(() => {
            const surface = layer.current, element = box.current, handle = grip.current;
            let drag = null;

            // Client coordinates and the game portal use pixels. Measure the scaled panel
            // instead of assuming that one game rem is always one screen pixel.
            function place(x, y, rect = element.getBoundingClientRect()) {
                const left = Math.max(0, Math.min(x, window.innerWidth - rect.width));
                const top = Math.max(0, Math.min(y, window.innerHeight - rect.height));
                element.style.left = left + "px";
                element.style.top = top + "px";
                return { x: left / Math.max(1, window.innerWidth), y: top / Math.max(1, window.innerHeight) };
            }
            function fit() {
                if (drag) {
                    drag.rect = element.getBoundingClientRect();
                    if (drag.last) drag.last = place(drag.rect.left, drag.rect.top, drag.rect);
                } else if (position) place(position.x * window.innerWidth, position.y * window.innerHeight);
                else if (anchor.current) {
                    const icon = anchor.current.getBoundingClientRect();
                    place(icon.left, icon.bottom + 6);
                }
            }
            function move(event) {
                if (event.buttons === 0) { finish(); return; }
                event.preventDefault();
                event.stopPropagation();
                const x = event.clientX - drag.dx, y = event.clientY - drag.dy;
                if (!drag.last && Math.abs(x - drag.rect.left) < 3 && Math.abs(y - drag.rect.top) < 3) return;
                drag.last = place(x, y, drag.rect);
            }
            function finish() {
                if (!drag) return;
                document.removeEventListener("mousemove", move, true);
                document.removeEventListener("mouseup", release, true);
                window.removeEventListener("blur", finish);
                surface.style.pointerEvents = "none";
                if (drag.last) savePosition(drag.last);
                drag = null;
                fit();
            }
            function release(event) {
                if (event.button !== 0) return;
                event.stopPropagation();
                finish();
            }
            function start(event) {
                if (event.button !== 0 || drag) return;
                event.preventDefault();
                event.stopPropagation();
                const rect = element.getBoundingClientRect();
                drag = { rect, dx: event.clientX - rect.left, dy: event.clientY - rect.top };
                // Keep the pointer over UI even if it travels outside the header.
                surface.style.pointerEvents = "auto";
                document.addEventListener("mousemove", move, true);
                document.addEventListener("mouseup", release, true);
                window.addEventListener("blur", finish);
            }
            function reset(event) {
                if (event.button !== 0) return;
                event.stopPropagation();
                finish();
                savePosition(null);
                fit();
            }
            // The launcher ref can still be pending on the first game UI render.
            if (anchor.current || position) fit();
            const frame = !anchor.current && !position ? window.requestAnimationFrame(fit) : null;
            const observer = window.ResizeObserver && new window.ResizeObserver(fit);
            observer?.observe(element);
            window.addEventListener("resize", fit);
            handle.addEventListener("mousedown", start);
            handle.addEventListener("dblclick", reset);
            return () => {
                if (frame !== null) window.cancelAnimationFrame(frame);
                observer?.disconnect();
                window.removeEventListener("resize", fit);
                handle.removeEventListener("mousedown", start);
                handle.removeEventListener("dblclick", reset);
                finish();
            };
        }, [anchor]);
        return h(ui.Portal, null,
            h("div", { ref: layer, style: { position: "absolute", top: 0, left: 0, width: "100vw", height: "100vh", pointerEvents: "none" } },
                h("div", { ref: box, style: panel, role: "region", "aria-label": name },
                    h("div", { style: { ...row, backgroundColor: "#182a36", flexShrink: 0, paddingRight: "8rem" } },
                        h("div", { ref: grip, title: labels.movePanel, "aria-label": labels.movePanel,
                            style: { ...row, padding: "9rem 10rem", flexGrow: 1, cursor: "move", userSelect: "none" } },
                            h("span", { "aria-hidden": true, style: { ...row, marginRight: "7rem" } },
                                ...[0, 1].map(i => h("span", { key: i, style: { display: "flex", flexDirection: "column" } },
                                    ...[0, 1, 2].map(j => h("span", { key: j, style: { width: "3rem", height: "3rem",
                                        borderRadius: "2rem", margin: "1rem", backgroundColor: "#91aebd" } }))))),
                            h("img", { src: icon, alt: "", draggable: false, style: { width: "19rem", height: "19rem", marginRight: "7rem" } }),
                            h("strong", null, name)),
                        h("button", { type: "button", title: labels.close, "aria-label": labels.close, onClick: () => send("toggle"),
                            style: { color: "white", backgroundColor: "transparent", fontSize: "21rem", width: "26rem" } }, "×")),
                    h("div", { style: { overflowY: "auto", minHeight: 0 } }, children))));
    }

    function button(label, onClick, { title = label, style, pressed, disabled = false } = {}) {
        return h("button", { type: "button", title, disabled, "aria-pressed": pressed,
            onClick: () => { if (!disabled) onClick(); },
            style: { ...control, backgroundColor: pressed ? "#116e93" : control.backgroundColor,
                opacity: disabled ? 0.55 : 1, ...style } }, label);
    }

    function ClearCity({ labels, enabled }) {
        const [confirming, setConfirming] = React.useState(false);
        if (!confirming || !enabled) return button(labels.clearCity, () => setConfirming(true), {
            disabled: !enabled, style: { ...full, color: "#ffc7bb", backgroundColor: "#4a3437" }
        });
        return h("div", { role: "group", "aria-label": labels.clearCity,
            style: { ...full, padding: "8rem", borderRadius: "4rem", backgroundColor: "#4a3437" } },
            h("div", { style: { fontSize: "13rem", marginBottom: "6rem" } }, labels.question),
            h("div", { style: row },
                button(labels.cancel, () => setConfirming(false), { style: { flexGrow: 1, marginRight: "5rem" } }),
                button(labels.confirm, () => { setConfirming(false); send("clearAll"); },
                    { style: { flexGrow: 1, backgroundColor: "#a54637" } })));
    }

    function Editor({ anchor }) {
        const text = api.useValue(translations), undoLabel = api.useValue(undoKey);
        const operation = api.useValue(mode);
        const target = api.useValue(part), closed = api.useValue(blocked), count = api.useValue(connections);
        const submitted = api.useValue(filtered), undoable = api.useValue(canUndo), rules = api.useValue(hasRules);
        const drag = api.useValue(continuous), result = api.useValue(feedback);
        const [expanded, setExpanded] = React.useState(false);
        if (!text) return null;
        if (lastText !== text) {
            dictionary = JSON.parse(text);
            lastText = text;
        }
        const labels = dictionary;
        const message = labels["feedback" + result];
        const segment = target === 1, crossing = target === 2 || target === 4, junction = target === 8;
        const valid = segment || crossing || junction;
        const heading = segment ? labels.segment : crossing ? labels.crossing : junction ? labels.intersection
            : operation === 4 ? labels.selectIntersection : operation === 3 ? labels.selectSegment : labels.noTarget;
        let detail = operation === 4 ? labels.intersectionHint : operation === 3 ? labels.restoreHint : labels.selectTarget;
        if (valid && count > 0) detail = connectionCount(labels, count);
        if (valid && !count) detail = segment ? labels.noSegmentCrossing : labels.noConnection;
        function action(label, value, style) {
            return button(label, () => send("setMode", value), { pressed: operation === value, style });
        }
        const moreTitle = expanded ? labels.more : operation === 3 ? labels.moreRestore
            : operation === 4 ? labels.moreIntersection : labels.more;
        // Unmount the destructive confirmation when the tool, scope or selection changes.
        const clearKey = [operation, target, closed, rules, undoable, drag, labels.locale].join("/");
        return h(PanelFrame, { anchor, labels },
            h("div", { style: { padding: "10rem" } },
                h("div", { style: row },
                    h("strong", { style: { flexGrow: 1, flexShrink: 1, marginRight: "8rem", fontSize: "16rem", whiteSpace: "normal" } }, heading),
                    valid && (!junction || count > 0) && h("span", { style: { whiteSpace: "normal", flexShrink: 1, textAlign: "right", color: closed ? "#ff9288" : "#9ad8aa", fontSize: "13rem" } },
                        closed ? (crossing ? labels.blockedCrossing : labels.blockedSegment) : junction ? labels.someOpen : labels.open)),
                h("div", { style: { ...muted, marginTop: "3rem", marginBottom: "9rem" } }, detail,
                    valid && (closed || (junction && submitted > 0)) && h("div", null, labels.filtered + " · " + submitted)),
                h("div", { role: "group", "aria-label": labels.leftClick, style: row },
                    action(labels.block, 1, left), action(labels.allow, 2, half)),
                h("div", { style: { ...row, marginTop: "5rem", fontSize: "13rem" } },
                    button(labels.drag + " · " + (drag ? labels.on : labels.off), () => send("setContinuous", !drag),
                        { title: labels.dragHint, style: left, pressed: drag, disabled: operation === 3 || operation === 4 }),
                    button(undoLabel ? labels.undo + " · " + undoLabel : labels.undo, () => send("undo"), { title: labels.undo, style: half, disabled: !undoable })),
                message && h("div", { role: "status", style: { ...muted, marginTop: "6rem" } }, message),
                h("div", { style: { ...row, justifyContent: "space-between", marginTop: "7rem", fontSize: "13rem" } },
                    h("button", { type: "button", title: labels.more, "aria-expanded": expanded,
                        onClick: () => setExpanded(!expanded),
                        style: { color: "#dbeaf2", backgroundColor: "transparent", padding: "4rem 0" } },
                        (expanded ? "▾ " : "▸ ") + moreTitle)),
                expanded && h("div", null,
                    action(labels.blockIntersection, 4, full),
                    detail !== labels.intersectionHint && h("div", { style: { ...muted, marginTop: "4rem" } }, labels.intersectionHint),
                    action(labels.restore, 3, full),
                    detail !== labels.restoreHint && h("div", { style: { ...muted, marginTop: "4rem" } }, labels.restoreHint),
                    h(ClearCity, { key: clearKey, labels, enabled: rules }))),
            h("div", { style: { ...muted, backgroundColor: "#192b37", padding: "6rem 10rem" } },
                labels.hint));
    }
    function Launcher() {
        const anchor = React.useRef(null);
        const editing = api.useValue(active), toggleLabel = api.useValue(toggleKey);
        const tooltip = toggleLabel ? name + " (" + toggleLabel + ")" : name;
        return h("div", { ref: anchor, style: { position: "relative", alignSelf: "flex-start", pointerEvents: "auto" } },
            h(ui.Tooltip, { tooltip },
                h(ui.Button, { variant: "floating", src: icon, selected: editing,
                    "aria-label": name, "aria-expanded": editing, onSelect: () => send("toggle") })),
            editing && h(Editor, { anchor }));
    }
    registry.append("GameTopLeft", Launcher);
}
