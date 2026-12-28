// The launcher's window. It shows what the program reports (read_state) and sends back what the user clicks.

const { invoke } = window.__TAURI__.core;
const { listen } = window.__TAURI__.event;

const CHECK_EVERY = 4 * 60 * 60 * 1000;
const element = id => document.getElementById(id);

let state = null;
let working = null; // { id, phase, percent } while something is being installed or removed
let queue = []; // ids still waiting in "Update all"
let checking = false;
let checkError = "";
const errors = new Map(); // id → what went wrong the last time

function button(label, action, kind = "") {
    const control = document.createElement("button");
    control.type = "button";
    control.textContent = label;
    control.className = kind;
    control.addEventListener("click", action);
    return control;
}

function megabytes(size) {
    return `${Math.max(1, Math.round(size / 1048576))} MB`;
}

function versionText(app) {
    if (!app.installed) return app.release ? `Version ${app.release.version} · ${megabytes(app.release.size)}` : "";
    if (!app.installed.version) return "Installed without a setup program";
    return `Version ${app.installed.version}`;
}

function warningText(app) {
    if (app.installed?.otherCopy) return `SolidWorks loads a different copy, from ${app.installed.folder}`;
    if (app.installed && !app.installed.version) return `SolidWorks loads it from ${app.installed.folder}`;
    return "";
}

const PHASES = { downloading: "Downloading", installing: "Installing", uninstalling: "Uninstalling" };

function showWork(card, id) {
    const now = working?.id === id ? working : null;
    const waiting = !now && queue.includes(id);
    card.querySelector(".working").hidden = !now && !waiting;
    if (!now && !waiting) return false;
    const downloading = now?.phase === "downloading";
    const label = waiting ? "Waiting" : PHASES[now.phase];
    card.querySelector(".working span").textContent = downloading ? `${label} · ${now.percent}%` : `${label}…`;
    const bar = card.querySelector("progress");
    bar.hidden = waiting;
    bar.setAttribute("aria-label", label);
    if (downloading) bar.value = now.percent;
    else bar.removeAttribute("value");
    return true;
}

function makeCard(app) {
    const card = element("card").content.firstElementChild.cloneNode(true);
    card.dataset.id = app.id;
    card.querySelector("img").src = `icons/${app.id}.png`;
    card.querySelector("h3").textContent = app.name;
    card.querySelector(".description").textContent = app.description;
    card.querySelector(".version").textContent = versionText(app);
    for (const [kind, text] of [["warning", warningText(app)], ["error", errors.get(app.id) ?? ""]]) {
        const line = card.querySelector(`p.${kind}`);
        line.textContent = text;
        line.hidden = !text;
    }
    const actions = card.querySelector(".actions");
    if (showWork(card, app.id)) {
        if (working?.id === app.id && working.phase === "downloading") actions.append(cancelButton());
        return card;
    }

    const change = [];
    if (app.update) change.push(button(`Update to ${app.release.version}`, () => run([app.id]), "primary"));
    else if (!app.installed && app.release) change.push(button("Install", () => run([app.id]), "primary"));
    else if (app.installed && !app.installed.version && app.release) {
        change.push(button(`Replace with ${app.release.version}`, () => replace(app)));
    }
    if (app.installed?.version) change.push(button("Uninstall", () => uninstall(app), "quiet"));
    for (const control of change) control.disabled = working !== null || state.solidworksOpen;

    if (app.canOpen) actions.append(button("Open", () => attempt(app.id, "open_app", { id: app.id })));
    actions.append(...change);
    actions.append(button("Info", () => showInfo(app), "quiet"));
    if (app.installed) actions.append(button("Show folder", () => attempt(app.id, "show_folder", { id: app.id }), "quiet"));
    actions.hidden = !actions.hasChildNodes();
    return card;
}

function cancelButton() {
    return button("Cancel", () => {
        queue = [];
        invoke("cancel_download");
    });
}

function notice(text, control, warning = false) {
    const line = document.createElement("div");
    line.className = warning ? "notice warning" : "notice";
    const words = document.createElement("span");
    words.textContent = text;
    line.append(words);
    if (control) line.append(control);
    return line;
}

function notices() {
    const lines = [];
    const update = state.launcherUpdate;
    if (working?.id === "launcher") {
        lines.push(notice(`Downloading RRay Tools Launcher ${update?.version ?? ""} · ${working.percent}%`, cancelButton()));
    } else if (update) {
        const restart = button("Update and restart", updateLauncher);
        restart.disabled = working !== null;
        lines.push(notice(errors.get("launcher") ?? `RRay Tools Launcher ${update.version} is available.`, restart));
    }
    if (state.solidworksOpen && !working) {
        lines.push(notice("SolidWorks is open. Close it to install, update or uninstall add-ins.", null, true));
    }
    if (checkError) lines.push(notice(checkError, null, true));
    return lines;
}

function show() {
    if (!state) return;
    // Rebuilding the page would otherwise drop the keyboard focus.
    const focused = document.activeElement;
    const place = focused?.closest("article")?.dataset.id;
    const label = focused?.textContent;

    element("notices").replaceChildren(...notices());
    for (const [id, wanted] of [["installed", true], ["available", false]]) {
        const apps = state.apps.filter(app => Boolean(app.installed) === wanted);
        element(id).hidden = apps.length === 0;
        element(id).querySelector(".cards").replaceChildren(...apps.map(makeCard));
    }
    if (place) {
        const controls = [...document.querySelectorAll(`article[data-id="${place}"] button`)];
        (controls.find(control => control.textContent === label) ?? controls[0])?.focus();
    }

    const updates = state.apps.filter(app => app.update);
    element("update-all").hidden = updates.length === 0;
    element("update-all").textContent = updates.length > 1 ? `Update all (${updates.length})` : "Update";
    element("update-all").disabled = working !== null || state.solidworksOpen;
    element("check").disabled = checking || working !== null;
    const current = state.apps.some(app => app.installed?.version) && updates.length === 0;
    element("checked").textContent = checking ? "Checking…" : state.checked && current ? "Everything is up to date" : "";
    element("version").textContent = `Rray Tools Launcher ${state.version}`;
}

let checkedOnce = false;
let lastSeen = "";

/** Reads what's installed again, and redraws only when something changed. */
async function refresh() {
    const fresh = await invoke("read_state");
    fresh.checked = checkedOnce;
    const seen = JSON.stringify(fresh);
    state = fresh;
    if (seen !== lastSeen) {
        lastSeen = seen;
        show();
    }
}

async function check() {
    if (checking || working) return;
    checking = true;
    show();
    try {
        await invoke("check_for_updates");
        checkedOnce = true;
        checkError = "";
    } catch (error) {
        checkError = `Couldn't check for updates. ${error}`;
    }
    checking = false;
    await refresh();
    show();
}

/** Runs one command for one add-in and keeps its error for that add-in's card. */
async function attempt(id, command, details) {
    errors.delete(id);
    try {
        await invoke(command, details);
        return true;
    } catch (error) {
        if (error !== "Cancelled.") errors.set(id, String(error));
        return false;
    } finally {
        show();
    }
}

/** Installs or updates add-ins one after another. One that fails doesn't stop the others. */
async function run(ids) {
    if (working) return;
    queue = [...ids];
    while (queue.length > 0) {
        const id = queue.shift();
        working = { id, phase: "downloading", percent: 0 };
        show();
        await attempt(id, "install_app", { id });
        await refresh();
    }
    working = null;
    show();
}

async function uninstall(app) {
    const sure = await confirm(`Uninstall ${app.name}?`, "It's removed from SolidWorks and from this computer.", "Uninstall");
    if (!sure || working) return;
    working = { id: app.id, phase: "uninstalling", percent: 100 };
    show();
    await attempt(app.id, "uninstall_app", { id: app.id });
    working = null;
    await refresh();
    show();
}

async function replace(app) {
    const sure = await confirm(
        `Replace this copy of ${app.name}?`,
        `SolidWorks will load version ${app.release.version} instead of the copy in ${app.installed.folder}. If that's a development build, register it again to go back to it.`,
        "Replace");
    if (sure) await run([app.id]);
}

async function updateLauncher() {
    working = { id: "launcher", phase: "downloading", percent: 0 };
    show();
    await attempt("launcher", "update_launcher", {});
    working = null;
    show();
}

function showInfo(app) {
    const dialog = element("info");
    const icon = dialog.querySelector("img");
    icon.src = `icons/${app.id}.png`;
    dialog.querySelector("h2").textContent = app.name;
    dialog.querySelector(".version").textContent = versionText(app);
    dialog.querySelector(".details").textContent = app.details || app.description;
    const notes = dialog.querySelector(".notes");
    const releaseNotes = app.release?.notes?.trim() ?? "";
    notes.textContent = releaseNotes ? `Release notes (${app.release.version}): ${releaseNotes}` : "";
    notes.hidden = !releaseNotes;
    dialog.showModal();
}

function confirm(title, text, action) {
    const dialog = element("confirm");
    dialog.querySelector("h2").textContent = title;
    dialog.querySelector("p").textContent = text;
    dialog.querySelector("button.primary").textContent = action;
    dialog.returnValue = "";
    dialog.showModal();
    return new Promise(done => dialog.addEventListener("close", () => done(dialog.returnValue === "yes"), { once: true }));
}

listen("progress", ({ payload }) => {
    // Ignore stale or out-of-order events once the active job has finished or switched.
    if (!working || working.id !== payload.id) return;
    const samePhase = working.phase === payload.phase;
    working = payload;
    const card = document.querySelector(`article[data-id="${payload.id}"]`);
    // Only the numbers change while downloading, so the Cancel button isn't replaced under the pointer.
    if (samePhase && card) showWork(card, payload.id);
    else show();
});

element("check").addEventListener("click", check);
element("update-all").addEventListener("click", () => run(state.apps.filter(app => app.update).map(app => app.id)));
// SolidWorks may have been opened or closed, or an add-in installed by hand, while another window was in front.
window.addEventListener("focus", () => { if (!working) refresh(); });
setInterval(() => { if (!working && !document.hidden) refresh(); }, 5000);
setInterval(check, CHECK_EVERY);

await refresh();
await check();
