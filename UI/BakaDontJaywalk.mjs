/*!
 * Cities: Skylines II UI Module
 *
 * Id: BakaDontJaywalk
 * Author: citiesmods
 * Version: 0.2.4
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
export default function register(registry) {
    const React = window.React || window.react;
    const api = window["cs2/api"] || window.cs2.api;
    const ui = window["cs2/ui"];
    const h = React.createElement;
    const bind = key => api.bindValue("BakaDontJaywalk", key);
    const send = (key, ...args) => api.trigger("BakaDontJaywalk", key, ...args);
    const active = bind("active"), mode = bind("mode"), part = bind("part");
    const blocked = bind("blocked"), connections = bind("connections");

    function Editor() {
        const operation = api.useValue(mode);
        const target = api.useValue(part), closed = api.useValue(blocked), count = api.useValue(connections);
        const [expanded, setExpanded] = React.useState(false);
        const segment = target === 1, crossing = target === 2 || target === 4;
        const valid = segment || crossing;
        const heading = segment ? "Trecho de rua" : crossing ? "Faixa do cruzamento" : "Aponte para uma via";
        let detail = "Aponte para uma faixa ou para o trecho entre dois cruzamentos.";
        if (valid && count > 0) detail = count === 1 ? "1 conexão de travessia" : count + " conexões de travessia";
        if (valid && !count) detail = segment ? "Nenhuma travessia aqui. Para editar a faixa, aponte para ela." : "Nenhuma conexão de travessia identificada.";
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
                h("button", { type: "button", title: "Fechar", "aria-label": "Fechar", onClick: () => send("toggle"),
                    style: { color: "white", backgroundColor: "transparent", fontSize: "21rem", width: "26rem" } }, "×")),
            h("div", { style: { padding: "10rem" } },
                h("div", { style: row },
                    h("strong", { style: { flexGrow: 1, fontSize: "16rem" } }, heading),
                    valid && h("span", { style: { color: closed ? "#ff9288" : "#9ad8aa", fontSize: "13rem" } },
                        closed ? (crossing ? "● Bloqueada" : "● Bloqueado") : "○ Livre")),
                h("div", { style: { ...muted, marginTop: "3rem", marginBottom: "11rem" } }, detail),
                h("div", { role: "group", "aria-label": "Ação do clique esquerdo", style: row },
                    action("Visualizar", 0), action("Bloquear", 1), action("Permitir", 2)),
                h("button", { type: "button", title: "Mais ações", "aria-expanded": expanded,
                    onClick: () => setExpanded(!expanded),
                    style: { color: "#dbeaf2", backgroundColor: "transparent", marginTop: "7rem", padding: "4rem 0" } },
                    (expanded ? "▾ " : "▸ ") + (operation === 3 && !expanded ? "Mais ações · Restaurar" : "Mais ações")),
                expanded && h("div", null, action("Restaurar trecho e pontas", 3, true),
                    h("div", { style: { ...muted, marginTop: "4rem" } }, "Clique no trecho para liberar a rua e as duas extremidades."))),
            h("div", { style: { ...muted, backgroundColor: "#192b37", padding: "6rem 10rem" } },
                "Clique direito para liberar · Esc para sair"));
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
