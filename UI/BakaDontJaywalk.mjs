/*!
 * Cities: Skylines II UI Module
 *
 * Id: BakaDontJaywalk
 * Author: citiesmods
 * Version: 0.2.5
 * Dependencies:
 */
const icon = "coui://ui-mods/images/BakaDontJaywalk-Pedestre.svg";
const name = "Baka! Don't Jaywalk!";
const row = { display: "flex", flexDirection: "row", alignItems: "center" };
const panel = {
    position: "absolute", top: "100%", left: 0, width: "290rem", marginTop: "6rem",
    color: "#f4f7fa", backgroundColor: "rgba(30,44,55,0.98)", borderRadius: "6rem",
    fontSize: "14rem", overflow: "hidden", pointerEvents: "auto"
};
const control = {
    color: "white", backgroundColor: "#394e5e", borderRadius: "4rem", padding: "5rem 7rem"
};
const muted = { color: "#c6d5de", fontSize: "12rem" };
const english = {
    segment: "Road segment",
    crossing: "Intersection crosswalk",
    noTarget: "Point at a road",
    selectTarget: "Point at a crosswalk or the road segment between two intersections.",
    oneConnection: "1 crossing connection",
    connections: " crossing connections",
    noSegmentCrossing: "No crossing here. Point at a crosswalk to edit it.",
    noConnection: "No crossing connection found.",
    close: "Close",
    blockedCrossing: "● Blocked",
    blockedSegment: "● Blocked",
    open: "○ Open",
    leftClick: "Left-click action",
    inspect: "Inspect",
    block: "Block",
    allow: "Allow",
    more: "More actions",
    moreRestore: "More actions · Restore",
    restore: "Restore segment and both ends",
    restoreHint: "Click the segment to allow crossings along the road and at both ends.",
    hint: "Right-click to allow · Esc to exit"
};
const portuguese = {
    segment: "Trecho de rua",
    crossing: "Faixa do cruzamento",
    noTarget: "Aponte para uma via",
    selectTarget: "Aponte para uma faixa ou para o trecho entre dois cruzamentos.",
    oneConnection: "1 conexão de travessia",
    connections: " conexões de travessia",
    noSegmentCrossing: "Nenhuma travessia aqui. Para editar a faixa, aponte para ela.",
    noConnection: "Nenhuma conexão de travessia identificada.",
    close: "Fechar",
    blockedCrossing: "● Bloqueada",
    blockedSegment: "● Bloqueado",
    open: "○ Livre",
    leftClick: "Ação do clique esquerdo",
    inspect: "Visualizar",
    block: "Bloquear",
    allow: "Permitir",
    more: "Mais ações",
    moreRestore: "Mais ações · Restaurar",
    restore: "Restaurar trecho e pontas",
    restoreHint: "Clique no trecho para liberar a rua e as duas extremidades.",
    hint: "Clique direito para liberar · Esc para sair"
};

export default function register(registry) {
    const React = window.React || window.react;
    const api = window["cs2/api"] || window.cs2.api;
    const ui = window["cs2/ui"];
    const h = React.createElement;
    const bind = key => api.bindValue("BakaDontJaywalk", key);
    const send = (key, ...args) => api.trigger("BakaDontJaywalk", key, ...args);
    const active = bind("active"), mode = bind("mode"), part = bind("part");
    const blocked = bind("blocked"), connections = bind("connections");

    const activeLocale = api.bindValue("app", "activeLocale", "en-US");

    function Editor() {
        const locale = api.useValue(activeLocale);
        const labels = /^pt(?:[-_]|$)/i.test(locale) ? portuguese : english;
        const operation = api.useValue(mode);
        const target = api.useValue(part), closed = api.useValue(blocked), count = api.useValue(connections);
        const [expanded, setExpanded] = React.useState(false);
        const segment = target === 1, crossing = target === 2 || target === 4;
        const valid = segment || crossing;
        const heading = segment ? labels.segment : crossing ? labels.crossing : labels.noTarget;
        let detail = labels.selectTarget;
        if (valid && count > 0) detail = count === 1 ? labels.oneConnection : count + labels.connections;
        if (valid && !count) detail = segment ? labels.noSegmentCrossing : labels.noConnection;
        function action(label, value, fullWidth = false) {
            const selected = operation === value;
            return h("button", { key: value, type: "button", title: label, "aria-pressed": selected,
                onClick: () => send("setMode", value),
                style: { ...control, flexGrow: 1, marginRight: value < 2 ? "3rem" : 0,
                    width: fullWidth ? "100%" : undefined, backgroundColor: selected ? "#116e93" : "#394e5e" }
            }, label);
        }
        return h("div", { style: panel, role: "region", "aria-label": name },
            h("div", { style: { ...row, padding: "7rem 10rem", backgroundColor: "#182a36" } },
                h("img", { src: icon, alt: "", style: { width: "19rem", height: "19rem", marginRight: "7rem" } }),
                h("strong", { style: { flexGrow: 1 } }, name),
                h("button", { type: "button", title: labels.close, "aria-label": labels.close, onClick: () => send("toggle"),
                    style: { color: "white", backgroundColor: "transparent", fontSize: "21rem", width: "26rem" } }, "×")),
            h("div", { style: { padding: "10rem" } },
                h("div", { style: row },
                    h("strong", { style: { flexGrow: 1, fontSize: "16rem" } }, heading),
                    valid && h("span", { style: { color: closed ? "#ff9288" : "#9ad8aa", fontSize: "13rem" } },
                        closed ? (crossing ? labels.blockedCrossing : labels.blockedSegment) : labels.open)),
                h("div", { style: { ...muted, marginTop: "3rem", marginBottom: "11rem" } }, detail),
                h("div", { role: "group", "aria-label": labels.leftClick, style: row },
                    action(labels.inspect, 0), action(labels.block, 1), action(labels.allow, 2)),
                h("button", { type: "button", title: labels.more, "aria-expanded": expanded,
                    onClick: () => setExpanded(!expanded),
                    style: { color: "#dbeaf2", backgroundColor: "transparent", marginTop: "7rem", padding: "4rem 0" } },
                    (expanded ? "▾ " : "▸ ") + (operation === 3 && !expanded ? labels.moreRestore : labels.more)),
                expanded && h("div", null, action(labels.restore, 3, true),
                    h("div", { style: { ...muted, marginTop: "4rem" } }, labels.restoreHint))),
            h("div", { style: { ...muted, backgroundColor: "#192b37", padding: "6rem 10rem" } },
                labels.hint));
    }
    function Launcher() {
        const editing = api.useValue(active);
        return h("div", { style: { position: "relative", alignSelf: "flex-start", pointerEvents: "auto" } },
            h(ui.Tooltip, { tooltip: name },
                h(ui.Button, { variant: "floating", src: icon, selected: editing,
                    "aria-label": name, "aria-expanded": editing, onSelect: () => send("toggle") })),
            editing && h(Editor));
    }
    registry.append("GameTopLeft", Launcher);
}
