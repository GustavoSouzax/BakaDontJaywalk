import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import register from "../UI/BakaDontJaywalk.mjs";

const locales = ["en-US", "pt-BR", "es-ES", "de-DE", "fr-FR", "it-IT", "pl-PL", "ru-RU", "ja-JP", "ko-KR", "zh-CN", "zh-TW"];
const translations = Object.fromEntries(locales.map(locale => {
    const file = new URL("../src/Localization/" + locale + ".json", import.meta.url);
    return [locale, JSON.parse(readFileSync(file, "utf8"))];
}));
const labels = locale => JSON.stringify({ ...translations[locale], locale });

function eventTarget() {
    const listeners = new Map();
    return {
        addEventListener(type, handler) {
            if (!listeners.has(type)) listeners.set(type, new Set());
            listeners.get(type).add(handler);
        },
        removeEventListener(type, handler) { listeners.get(type)?.delete(handler); },
        count(type) { return listeners.get(type)?.size ?? 0; },
        fire(type, data = {}) {
            const event = { button: 0, buttons: 1, ...data,
                preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } };
            for (const handler of listeners.get(type) ?? []) handler(event);
            return event;
        }
    };
}

function host(state, storage = new Map()) {
    const messages = [];
    const dom = { width: 344, height: 240, icon: { left: 64, bottom: 56 } };
    const effects = [];
    // Keep hook state for a mounted component and discard it on close or key change.
    const mounted = new Map();
    let render, hooks, hookIndex;
    const api = {
        bindValue(group, name) {
            assert.equal(group, "BakaDontJaywalk");
            assert.ok(Object.hasOwn(state, name), name);
            return name;
        },
        useValue: name => state[name],
        trigger: (...args) => messages.push(args)
    };
    globalThis.document = eventTarget();
    globalThis.window = {
        ...eventTarget(), innerWidth: 1280, innerHeight: 720,
        localStorage: {
            getItem: key => storage.get(key) ?? null,
            setItem: (key, value) => storage.set(key, value),
            removeItem: key => storage.delete(key)
        },
        ResizeObserver: class {
            constructor(callback) { this.callback = callback; }
            observe(element) { assert.equal(element, dom.box); dom.reflow = this.callback; }
            disconnect() { dom.reflow = null; }
        },
        React: {
            createElement: (tag, props, ...children) => ({ tag, props: props || {}, children }),
            useRef(value) { return hooks[hookIndex++] ??= { current: value }; },
            useLayoutEffect(effect, deps) {
                const current = hooks, slot = hookIndex++, prev = current[slot];
                if (prev && deps.every((v, i) => v === prev.deps[i])) return;
                prev?.cleanup?.();
                effects.push(() => { current[slot] = { deps, cleanup: effect() }; });
            },
            useState(initial) {
                const current = hooks, slot = hookIndex++;
                if (!(slot in current)) current[slot] = initial;
                return [current[slot], value => { current[slot] = value; }];
            }
        },
        "cs2/ui": { Button: "launcher", Tooltip: "tooltip", Portal: "portal" }, "cs2/api": api
    };
    register({ append(slot, view) { assert.equal(slot, "GameTopLeft"); render = view; } });
    function read() {
        const buttons = new Map(), text = [], images = [], seen = new Set();
        let tooltip;
        function visit(e) {
            if (typeof e === "string") { text.push(e); return; }
            if (!e || typeof e !== "object") return;
            if (typeof e.tag === "function") {
                const id = e.tag.name + "/" + (e.props.key ?? "");
                seen.add(id);
                if (!mounted.has(id)) mounted.set(id, []);
                hooks = mounted.get(id);
                hookIndex = 0;
                visit(e.tag({ ...e.props, children: e.children }));
                return;
            }
            if (Array.isArray(e)) { e.forEach(visit); return; }
            if (e.props.ref) {
                const el = e.props.ref.current ??= { ...eventTarget(), style: { ...e.props.style } };
                if (e.props.role === "region") {
                    dom.box = el;
                    el.getBoundingClientRect = () => ({ left: parseFloat(el.style.left), top: parseFloat(el.style.top),
                        width: dom.width, height: dom.height });
                } else if (el.style.cursor === "move") {
                    dom.grip = el;
                    dom.hint = e.props.title;
                } else if (el.style.width === "100vw") dom.layer = el;
                else el.getBoundingClientRect = () => dom.icon;
            }
            if (e.tag === "tooltip") tooltip = e.props.tooltip;
            if (e.tag === "launcher") buttons.set("launcher", e.props);
            if (e.tag === "img") images.push(e.props.src);
            if (e.tag === "button") buttons.set(e.props.title, e.props);
            e.children.forEach(visit);
        }
        visit({ tag: render, props: {}, children: [] });
        for (const [key, slots] of mounted) if (!seen.has(key)) {
            for (const slot of slots) slot?.cleanup?.();
            mounted.delete(key);
        }
        for (const run of effects.splice(0)) run();
        return { buttons, images, tooltip, text: text.join("\n") };
    }
    return { read, messages, dom, storage };
}
const initial = { labels: labels("pt-BR"), active: true, mode: 0, part: 0, blocked: false, connections: 0,
    filtered: 0, canUndo: false, hasRules: false, continuous: false, toggleLabel: "F6", undoLabel: "Ctrl+Z", feedback: 0 };

const coords = dom => [parseFloat(dom.box.style.left), parseFloat(dom.box.style.top)].map(Math.round);
function dragTo(dom, x, y) {
    const [left, top] = coords(dom);
    const down = dom.grip.fire("mousedown", { clientX: left + 27, clientY: top + 9 });
    assert.ok(down.prevented && down.stopped);
    assert.equal(dom.layer.style.pointerEvents, "auto");
    const move = document.fire("mousemove", { clientX: x + 27, clientY: y + 9 });
    assert.ok(move.prevented && move.stopped);
}
test("arrastar pelo título não edita a cidade e lembra a posição ao reabrir ou recarregar", () => {
    const state = { ...initial, mode: 1, continuous: true, part: 1 };
    const { read, dom, storage, messages } = host(state);
    read();
    assert.equal(dom.hint, translations["pt-BR"].movePanel);
    assert.deepEqual(coords(dom), [64, 62]);
    dom.grip.fire("mousedown", { button: 2 });
    assert.equal(document.count("mousemove"), 0);
    dragTo(dom, 400, 300);
    assert.deepEqual(coords(dom), [400, 300]);
    assert.equal(storage.size, 0);
    document.fire("mouseup", { button: 0 });
    assert.equal(dom.layer.style.pointerEvents, "none");
    assert.equal(document.count("mousemove"), 0);
    assert.equal(storage.size, 1);
    state.active = false;
    read();
    state.active = true;
    state.labels = labels("ja-JP");
    read();
    assert.equal(dom.hint, translations["ja-JP"].movePanel);
    assert.deepEqual(coords(dom), [400, 300]);
    assert.deepEqual(messages, []);
    const fresh = host(state, storage);
    fresh.read();
    assert.deepEqual(coords(fresh.dom), [400, 300]);
    fresh.dom.icon = { left: 120, bottom: 72 };
    fresh.dom.grip.fire("dblclick");
    assert.deepEqual(coords(fresh.dom), [120, 78]);
    assert.equal(storage.size, 0);
    assert.deepEqual(fresh.messages, []);
});
test("posição limitada pela tela, resolução e tamanho real do painel expandido", () => {
    const { read, dom, messages } = host({ ...initial });
    read();
    for (const [x, y, expected] of [[-99,-99,[0,0]], [1500,-99,[936,0]], [-50,1000,[0,480]], [2000,1000,[936,480]]]) {
        dragTo(dom, x, y);
        document.fire("mouseup");
        assert.deepEqual(coords(dom), expected);
    }
    read().buttons.get("Mais ações").onClick();
    read();
    dom.height = 455;
    dom.reflow();
    assert.deepEqual(coords(dom), [936, 265]);
    window.innerWidth = 800;
    window.innerHeight = 600;
    dom.width = 390;
    window.fire("resize");
    assert.deepEqual(coords(dom), [410, 145]);
    assert.deepEqual(messages, []);
});
test("pequenos movimentos ao clicar não fixam posição e a janela pode encolher durante o arrasto", () => {
    const { read, dom, storage } = host({ ...initial });
    read();
    dom.grip.fire("mousedown", { clientX: 85, clientY: 75 });
    document.fire("mousemove", { clientX: 86, clientY: 76 });
    document.fire("mouseup");
    assert.deepEqual(coords(dom), [64, 62]);
    assert.equal(storage.size, 0);
    dragTo(dom, 810, 420);
    window.innerWidth = 700;
    window.innerHeight = 450;
    window.fire("resize");
    assert.deepEqual(coords(dom), [356, 210]);
    document.fire("mouseup");
    assert.deepEqual(coords(dom), [356, 210]);
});
test("fim do arrasto ao perder foco, soltar fora da janela ou fechar a ferramenta", () => {
    const state = { ...initial }, { read, dom } = host(state);
    read();
    for (const end of [() => window.fire("blur"), () => document.fire("mousemove", { buttons: 0 }),
        () => { state.active = false; read(); }]) {
        dragTo(dom, 100, 120);
        end();
        assert.equal(document.count("mousemove"), 0);
        assert.equal(document.count("mouseup"), 0);
        assert.equal(window.count("blur"), 0);
        assert.equal(dom.layer.style.pointerEvents, "none");
    }
    assert.equal(window.count("resize"), 0);
    assert.equal(dom.grip.count("mousedown"), 0);
    assert.equal(dom.reflow, null);
});
test("posição inválida ou armazenamento indisponível não impede usar a ferramenta", () => {
    const state = { ...initial };
    for (const value of ["{", '{"x":-1,"y":9}', '{"x":"x","y":null}']) {
        const { read, dom } = host(state, new Map([["BakaDontJaywalk.panelPosition.v1", value]]));
        read();
        assert.deepEqual(coords(dom), [64, 62]);
    }
    const { read, dom } = host(state, null);
    read();
    dragTo(dom, 210, 220);
    document.fire("mouseup");
    state.active = false;
    read();
    state.active = true;
    read();
    assert.deepEqual(coords(dom), [210, 220]);
});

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
    assert.match(panel.read().text, /Trecho de rua\n● Bloqueado\nNenhuma travessia detectada neste trecho/);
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
test("o painel abre sem selecionar uma ação e oferece Bloquear e Permitir", () => {
    const state = { ...initial }, panel = host(state);
    const controls = panel.read().buttons;
    assert.equal(controls.has("Visualizar"), false);
    assert.equal(controls.get("Bloquear")["aria-pressed"], false);
    assert.equal(controls.get("Permitir")["aria-pressed"], false);
    for (const [i, label] of [[1, "Bloquear"], [2, "Permitir"]]) {
        state.mode = i;
        const buttons = panel.read().buttons;
        assert.equal(buttons.get(label)["aria-pressed"], true);
        buttons.get(label).onClick();
    }
    assert.deepEqual(panel.messages, [1, 2].map(i => ["BakaDontJaywalk", "setMode", i]));
});

test("the open panel follows the mod language independently of the game locale", () => {
    const state = { ...initial, labels: "", part: 4, blocked: true, connections: 2 };
    const panel = host(state);
    assert.deepEqual([...panel.read().buttons.keys()], ["launcher"]);
    state.labels = labels("en-US");
    assert.match(panel.read().text, /Intersection crosswalk\n● Blocked\n2 crossing connections/);
    panel.read().buttons.get("Allow").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "setMode", 2]]);
    Object.assign(state, { part: 1, connections: 0 });
    assert.match(panel.read().text, /No crossing detected on this segment/);
    assert.equal(panel.read().buttons.has("Inspect"), false);
    state.labels = labels("pt-BR");
    assert.ok(panel.read().buttons.has("Permitir"));
    state.labels = labels("ja-JP");
    assert.ok(panel.read().buttons.has(translations["ja-JP"].allow));
    assert.ok(!panel.read().buttons.has("Allow"));
});

test("translation files have all panel and setting fields, shortcuts, symbols and placeholders", () => {
    const base = translations["en-US"];
    const tokens = text => text.match(/\{n\}|●|○|Ctrl\+Z|F6|\bEsc\b/g) ?? [];
    for (const locale of locales) {
        const strings = translations[locale];
        const keys = Object.keys(base);
        if (locale === "pl-PL" || locale === "ru-RU") keys.push("connectionsFew", "connectionsMany");
        assert.deepEqual(Object.keys(strings).sort(), keys.sort(), locale);
        for (const key of keys) {
            const value = strings[key], context = locale + " / " + key;
            assert.ok(typeof value === "string" && value.trim() && !value.includes("\uFFFD"), context);
            assert.deepEqual(tokens(value), tokens(base[key] ?? base.connections), context);
        }
    }
});

test("each language renders targets, counts, status, actions and confirmations without reopening", () => {
    const state = { ...initial, hasRules: true, part: 2, blocked: true, filtered: 1 };
    const panel = host(state);
    panel.read().buttons.get("Mais ações").onClick();
    for (const locale of locales) {
        const strings = translations[locale];
        state.labels = labels(locale);
        assert.ok(!panel.read().buttons.has(strings.confirm), locale + " / previous confirmation discarded");
        Object.assign(state, { connections: 1, feedback: 1 });
        let view = panel.read();
        for (const line of [strings.crossing, strings.blockedCrossing, strings.oneConnection, strings.feedback1,
            strings.filtered + " · 1", strings.restoreHint, strings.intersectionHint, strings.hint])
            assert.ok(view.text.includes(line), locale + " / " + line);
        for (const button of ["block", "allow", "close", "undo", "dragHint", "restore", "blockIntersection", "clearCity"])
            assert.ok(view.buttons.has(strings[button]), locale + " / " + button);
        state.connections = 5;
        state.feedback = 4;
        view = panel.read();
        assert.ok(view.text.includes((strings.connectionsMany ?? strings.connections).replace("{n}", 5)), locale);
        assert.ok(view.text.includes(strings.feedback4), locale);
        assert.doesNotMatch(view.text, /undefined|\{n\}/);
        view.buttons.get(strings.clearCity).onClick();
        view = panel.read();
        assert.ok(view.text.includes(strings.question) && view.buttons.has(strings.cancel) && view.buttons.has(strings.confirm), locale);
    }
    assert.deepEqual(panel.messages, []);
});

test("Polish and Russian counts follow the correct plural forms, including teens and repeated units", () => {
    const state = { ...initial, part: 1 }, panel = host(state);
    for (const locale of ["pl-PL", "ru-RU"]) {
        const rules = new Intl.PluralRules(locale), strings = translations[locale];
        state.labels = labels(locale);
        for (const n of [1, 2, 3, 4, 5, 10, 11, 12, 14, 20, 21, 22, 24, 25, 31, 101, 111, 112, 114, 122, 125]) {
            state.connections = n;
            const form = { one: "connections", few: "connectionsFew", many: "connectionsMany" }[rules.select(n)];
            const expected = n === 1 ? strings.oneConnection : strings[form].replace("{n}", n);
            assert.ok(panel.read().text.split("\n").includes(expected), locale + " / " + expected);
        }
    }
});

test("distingue conexões identificadas das enviadas ao filtro, inclusive zero", () => {
    const state = { ...initial, part: 4, connections: 3, blocked: true, filtered: 1 };
    const panel = host(state);
    assert.match(panel.read().text, /3 conexões de travessia identificadas\nEnviadas ao filtro · 1/);
    state.filtered = 0;
    assert.match(panel.read().text, /Enviadas ao filtro · 0/);
    state.blocked = false;
    assert.doesNotMatch(panel.read().text, /Enviadas ao filtro/);
    Object.assign(state, { labels: labels("en-US"), part: 1, connections: 0, blocked: true });
    assert.match(panel.read().text, /No crossing detected on this segment\nSent to the filter · 0/);
});

test("desfazer aparece sempre e só envia o comando se houver histórico", () => {
    const state = { ...initial }, panel = host(state);
    let view = panel.read();
    assert.match(view.text, /Desfazer · Ctrl\+Z/);
    assert.equal(view.buttons.get("Desfazer").disabled, true);
    view.buttons.get("Desfazer").onClick();
    assert.deepEqual(panel.messages, []);
    Object.assign(state, { canUndo: true, labels: labels("en-US") });
    view = panel.read();
    assert.equal(view.buttons.get("Undo").disabled, false);
    view.buttons.get("Undo").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "undo"]]);
    state.feedback = 1;
    assert.match(panel.read().text, /Last change undone/);
});

test("o modo de cruzamento exige clique e exibe dados do conjunto", () => {
    const state = { ...initial }, panel = host(state);
    panel.read().buttons.get("Mais ações").onClick();
    panel.read().buttons.get("Bloquear as faixas do cruzamento").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "setMode", 4]]);
    state.mode = 4;
    panel.read().buttons.get("Mais ações").onClick();
    assert.match(panel.read().text, /Aponte para um cruzamento\nClique uma vez/);
    assert.match(panel.read().text, /Mais ações · Cruzamento/);
    state.feedback = 3;
    assert.match(panel.read().text, /Nenhum cruzamento encontrado/);
    Object.assign(state, { part: 8, feedback: 0, connections: 6, filtered: 2 });
    assert.match(panel.read().text, /Cruzamento\n○ Há faixas livres\n6 conexões de travessia identificadas\nEnviadas ao filtro · 2/);
    Object.assign(state, { labels: labels("en-US"), blocked: true, feedback: 4 });
    assert.match(panel.read().text, /Intersection\n● Blocked\n6 crossing connections detected\nSent to the filter · 2/);
    assert.match(panel.read().text, /Intersection crosswalks blocked/);
    assert.equal(panel.messages.length, 1);
});

test("arrastar alterna em bloquear e permitir e fica indisponível nas ações em grupo", () => {
    const state = { ...initial, mode: 1 }, panel = host(state);
    const drag = () => panel.read().buttons.get("Arraste para bloquear ou permitir várias travessias");
    assert.equal(drag()["aria-pressed"], false);
    drag().onClick();
    Object.assign(state, { mode: 2, continuous: true });
    assert.equal(drag()["aria-pressed"], true);
    drag().onClick();
    for (const mode of [3, 4]) {
        state.mode = mode;
        assert.equal(drag().disabled, true);
        drag().onClick();
    }
    assert.deepEqual(panel.messages, [true, false].map(x => ["BakaDontJaywalk", "setContinuous", x]));
});

test("native shortcut changes and unbinding update the tooltip and undo button immediately", () => {
    const state = { ...initial, labels: labels("en-US"), canUndo: true }, panel = host(state);
    for (const [toggleLabel, undoLabel] of [["F6", "Ctrl+Z"], ["Alt+P", "Ctrl+Shift+Y"], ["", "Ctrl+Y"], ["F9", ""], ["", ""]]) {
        Object.assign(state, { toggleLabel, undoLabel });
        const view = panel.read();
        assert.equal(view.tooltip, "Baka! Don't Jaywalk!" + (toggleLabel ? " (" + toggleLabel + ")" : ""));
        assert.ok(view.text.split("\n").includes("Undo" + (undoLabel ? " · " + undoLabel : "")));
        assert.ok(!view.buttons.has("Change the panel shortcut"));
        assert.doesNotMatch(view.text, /Shortcut · /);
    }
    panel.read().buttons.get("Undo").onClick();
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "undo"]]);
    state.active = false;
    state.toggleLabel = "Ctrl+F7";
    assert.equal(panel.read().tooltip, "Baka! Don't Jaywalk! (Ctrl+F7)");
});

test("restauração da cidade exige bloqueios e confirmação explícita nos dois idiomas", () => {
    const state = { ...initial }, panel = host(state);
    const click = title => panel.read().buttons.get(title).onClick();
    click("Mais ações");
    assert.equal(panel.read().buttons.get("Restaurar travessias da cidade").disabled, true);
    click("Restaurar travessias da cidade");
    state.hasRules = true;
    click("Restaurar travessias da cidade");
    assert.match(panel.read().text, /Remover todos os bloqueios de travessia deste mod na cidade inteira\?/);
    click("Cancelar");
    assert.deepEqual(panel.messages, []);
    click("Restaurar travessias da cidade");
    assert.deepEqual(panel.messages, []);
    click("Remover bloqueios");
    assert.equal(panel.read().buttons.has("Remover bloqueios"), false);
    assert.deepEqual(panel.messages, [["BakaDontJaywalk", "clearAll"]]);
    state.labels = labels("en-US");
    click("Restore crossings citywide");
    assert.match(panel.read().text, /Remove all crossing restrictions set by this mod across the entire city\?/);
    click("Remove all restrictions");
    assert.deepEqual(panel.messages, Array(2).fill(["BakaDontJaywalk", "clearAll"]));
    Object.assign(state, { hasRules: false, feedback: 2 });
    assert.match(panel.read().text, /City restrictions cleared/);
});

test("confirmation expires on mode or scope change, collapse, empty rules and closure", () => {
    const state = { ...initial, hasRules: true, labels: labels("en-US") }, panel = host(state);
    const click = title => panel.read().buttons.get(title).onClick();
    const request = () => {
        click("Restore crossings citywide");
        assert.ok(panel.read().buttons.has("Remove all restrictions"));
    };
    click("More actions");
    for (const patch of [{ mode: 4 }, { part: 8 }, { mode: 3 }, { continuous: true }, { hasRules: false }]) {
        request();
        Object.assign(state, patch);
        assert.equal(panel.read().buttons.has("Remove all restrictions"), false);
    }
    state.hasRules = true;
    request();
    click("More actions");
    click("More actions");
    request();
    state.active = false;
    assert.deepEqual([...panel.read().buttons.keys()], ["launcher"]);
    state.active = true;
    click("More actions");
    assert.ok(panel.read().buttons.has("Restore crossings citywide"));
    assert.deepEqual(panel.messages, []);
});
