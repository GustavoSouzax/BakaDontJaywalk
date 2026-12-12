import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import register from "../UI/BakaDontJaywalk.mjs";

function host(state) {
    const messages = [];
    let expanded, render;
    const api = {
        bindValue(group, name) {
            if (group === "app" && name === "activeLocale") return "locale";
            assert.equal(group, "BakaDontJaywalk");
            assert.ok(Object.hasOwn(state, name), name);
            return name;
        },
        useValue: name => state[name],
        trigger: (...args) => messages.push(args)
    };
    globalThis.window = {
        React: {
            createElement: (tag, props, ...children) => ({ tag, props: props || {}, children }),
            useState: initial => [expanded ?? initial, value => { expanded = value; }]
        },
        "cs2/ui": { Button: "launcher", Tooltip: "tooltip" }, "cs2/api": api
    };
    register({ append(slot, view) { assert.equal(slot, "GameTopLeft"); render = view; } });
    function read() {
        const buttons = new Map(), text = [], images = [];
        function visit(e) {
            if (typeof e === "string") { text.push(e); return; }
            if (!e || typeof e !== "object") return;
            if (typeof e.tag === "function") { visit(e.tag(e.props)); return; }
            if (e.tag === "launcher") buttons.set("launcher", e.props);
            if (e.tag === "img") images.push(e.props.src);
            if (e.tag === "button") buttons.set(e.props.title, e.props);
            e.children.forEach(visit);
        }
        visit(render());
        return { buttons, images, text: text.join("\n") };
    }
    return { read, messages };
}
const initial = { locale: "pt-BR", active: true, mode: 0, part: 0, blocked: false, connections: 0 };
test("ícone fixo e fechar pelo cabeçalho", () => {
    const state = { ...initial, active: false }, panel = host(state);
    const controls = panel.read().buttons;
    assert.deepEqual([...controls.keys()], ["launcher"]);
    const icon = controls.get("launcher").src;
    assert.equal(icon, "coui://ui-mods/images/BakaDontJaywalk-Pedestre.svg");
    const svg = readFileSync(new URL("../" + icon.slice("coui://ui-mods/".length), import.meta.url), "utf8");
    assert.match(svg, /id="pedestre"/);
    assert.match(svg, /id="faixa"/);
    controls.get("launcher").onSelect();
    state.active = true;
    assert.deepEqual(panel.read().images, [icon]);
    panel.read().buttons.get("Fechar").onClick();
    assert.deepEqual(panel.messages, Array(2).fill(["BakaDontJaywalk", "toggle"]));
});
test("alvo vazio, trecho sem faixa e os dois lados de cruzamento", () => {
    const state = { ...initial }, panel = host(state);
    assert.match(panel.read().text, /Aponte para uma via/);
    assert.doesNotMatch(panel.read().text, /○ Livre|● Bloquead/);
    Object.assign(state, { part: 1, blocked: true });
    assert.match(panel.read().text, /Trecho de rua\n● Bloqueado\nNenhuma travessia aqui/);
    Object.assign(state, { part: 2, blocked: false, connections: 1 });
    assert.match(panel.read().text, /Faixa do cruzamento\n○ Livre\n1 conexão de travessia/);
    Object.assign(state, { part: 4, blocked: true, connections: 2 });
    assert.match(panel.read().text, /Faixa do cruzamento\n● Bloqueada\n2 conexões de travessia/);
});
test("restaurar fica em Mais ações e explica o alcance", () => {
    const state = { ...initial }, panel = host(state);
    assert.equal(panel.read().buttons.has("Restaurar trecho e pontas"), false);
    panel.read().buttons.get("Mais ações").onClick();
    assert.match(panel.read().text, /duas extremidades/);
    panel.read().buttons.get("Restaurar trecho e pontas").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "setMode", 3]]);
    state.mode = 3;
    panel.read().buttons.get("Mais ações").onClick();
    assert.match(panel.read().text, /Mais ações · Restaurar/);
});
test("os três modos mantêm comandos e seleção distintos", () => {
    const state = { ...initial }, panel = host(state);
    for (const [i, label] of ["Visualizar", "Bloquear", "Permitir"].entries()) {
        state.mode = i;
        const buttons = panel.read().buttons;
        assert.equal(buttons.get(label)["aria-pressed"], true);
        buttons.get(label).onClick();
    }
    assert.deepEqual(panel.messages, [0, 1, 2].map(i => ["BakaDontJaywalk", "setMode", i]));
});

test("panel follows the game locale and falls back to English", () => {
    const state = { ...initial, locale: "en-US", part: 4, blocked: true, connections: 2 };
    const panel = host(state);
    assert.match(panel.read().text, /Intersection crosswalk\n● Blocked\n2 crossing connections/);
    panel.read().buttons.get("Allow").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "setMode", 2]]);
    state.locale = "pt-BR";
    assert.ok(panel.read().buttons.has("Permitir"));
    state.locale = "ja-JP";
    assert.ok(panel.read().buttons.has("Allow"));
});
