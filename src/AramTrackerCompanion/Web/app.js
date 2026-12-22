// The window: takes the app's state, decides which view it's the moment for, draws it and sends back what's pressed.
import { html, morph } from './dom.js';
import { icon, solid } from './icons.js';
import { avatar, clock, keysText, logo, nameOf, number, plural, useVersion } from './parts.js';
import { hiddenIn, loosePanel, overBar, panelOff, panelSplit, panelSwitches, playingView, seeThroughOf } from './ingame.js';
import { pickPanel, pickView, resultView, timeLeft } from './moments.js';
import { watchPictures } from './pictures.js';
import { poster } from './poster.js';
import { report } from './report.js';
import { championsView, gamesView, minimalView, nowView, raceView, settingsView, welcomeView } from './views.js';

const host = window.chrome?.webview;
const root = document.getElementById('app');
const reduced = window.matchMedia('(prefers-reduced-motion: reduce)');

// Narrower than this is one column: the panel beside the client, or a window made small.
const SLIM = 620;

// A window of one in-game panel split out of the column over the game (PanelWindow): which one, or null.
const LOOSE = new URLSearchParams(location.search).get('panel');

// The result plays a step at a time: the score, the place, what it earned.
const STEPS = [900, 2300, 2300];

let state = null;
let drawn = null;

// The slide from one moment to the next, while it goes: it shows a picture of the last moment over the page.
let sliding = null;
let timers = [];

const ui = {
    page: 'now',
    recordingKeys: false,
    tierRarity: 'prismatic', // Every augment: the rarity, and the rating (null for all) it's on.
    tierRating: null,
    keysProblem: null,
    back: 'games',
    compare: null,
    style: null,
    sort: 'expected', // On the champions page: how they're sorted, or "augments" for the augment collection in Mayhem.
    role: null,
    search: '',
    shelf: '', // The collection: all augments, the ones taken ("taken") or the ones not yet ("missing").
    code: '',
    codeMissing: false, // Connect pressed with no code typed.
    startWithWindows: true,
    // The first run: the full app ("full") or the minimal one ("minimal").
    layout: 'full',
    settingsTab: 'general', // The section of the settings that's open.
    sure: false,
    byCode: false, // Connecting with a code typed by hand, rather than on the website.
    unlinkedDismissed: null, // The account not on the profile the player said "not now" to.
    panels: false, // The in-game panels' switches are open.
    turning: {}, // Panels just turned on (true) or off (false), until the app's state says so too.
    splitting: {}, // Panels just split out of the column (true) or put back (false), the same way.
    augmentSearch: '', // Looking for an augment that was taken.
    menu: false, // The accounts, under the avatar.
    poster: null, // The evening whose picture is open: "tonight", or its first game.
    report: null, // The problem being written.
    eventBoard: false, // Whether the month's page is on the event.
    copied: false,
    posing: false,
    pose: null,
    scrolled: false,
    seen: null, // The finished game the player has continued from.
    played: null, // The finished game whose result has played.
    step: 0,
    mySkin: 0,
    solid,
    championById: id => names.get(id) ?? null,
    expected: id => state?.hopes.find(h => h.champion.id === id)?.expected ?? (state?.now?.month?.average ? Math.round(state.now.month.average) : null),
};

// Every champion the app has named so far, so a player's main can be drawn from its id.
const names = new Map();

function learn(value) {
    if (Array.isArray(value)) value.forEach(learn);
    else if (value && typeof value === 'object') {
        if (typeof value.alias === 'string' && typeof value.id === 'number' && value.alias) names.set(value.id, value);
        Object.values(value).forEach(learn);
    }
}

const send = (name, args = {}) => host?.postMessage({ name, args });

// What the parts of the window that aren't in every build add (state.app.extras, each a module of that name): forms
// they send, fields typed in, choices made, and what they forget when the settings change section or a game starts.
const hooks = { forms: {}, inputs: {}, changes: [], resets: [] };
const extras = new Set();

function loadExtras(names = []) {
    for (const name of names) {
        if (extras.has(name) || !/^[a-z]+$/.test(name)) continue;
        extras.add(name);
        import(`./${name}.js`).then(part => {
            part.install({ actions: ACTIONS, ui, send, hooks });
            draw();
        });
    }
}

// Motion off in the settings, or in Windows.
const still = () => reduced.matches || state?.settings.motion === false;

// ---- Which view

function moment() {
    if (!state) return 'boot';
    if (state.app.firstRun) return 'welcome';
    if (state.app.minimal) return 'minimal';
    if (ui.page !== 'now') return ui.page;
    if (state.stage === 'pick') return 'pick';
    if (state.stage === 'playing') return 'playing';
    if (state.stage === 'result' && state.result.game.matchId !== ui.seen) return 'result';
    return 'now';
}

const VIEWS = {
    boot: () => html`<div class="boot">${logo()}</div>`,
    welcome: () => welcomeView(state, ui),
    pick: () => (window.innerWidth < SLIM ? pickPanel(state, ui) : pickView(state, ui)),
    playing: () => playingView(state, ui),
    result: () => resultView(state.result, state, ui, { step: ui.step }),
    now: () => nowView(state, ui),
    race: () => raceView(state, ui),
    champions: () => (state.champions ? championsView(state, ui) : html`<div class="view"><div class="loading"><i></i><i></i><i></i></div></div>`),
    games: () => gamesView(state),
    game: () => (state.opened ? resultView(state.opened, state, ui, { page: true }) : html`<div class="view"><div class="loading"><i></i><i></i><i></i></div></div>`),
    settings: () => settingsView(state, ui),
    minimal: () => minimalView(state, ui),
};

// ---- The frame round it

const PAGES = [['now', 'Now', 'home'], ['race', 'Month', 'trophy'], ['champions', 'Champions', 'squares-2x2'], ['games', 'Games', 'clock']];

// Over the game: a narrow panel with only the in-game panels, a bar to move it by, and the button that puts it away.
const overFrame = shown => html`
    <header class="top">
        <span class="brand">${logo()}</span>
        ${shown === 'playing' ? overBar(state, ui) : html`<span class="space"></span>`}
        <div class="buttons"><button type="button" class="close" data-do="over" aria-label="Put away" title="Put away: ${keysText(state.settings.overKeys)}">${icon('x-mark')}</button></div>
    </header>
    <main id="main" data-key="main-over">
        ${shown === 'playing' ? playingView(state, ui, { over: true }) : VIEWS[shown]()}
    </main>
    ${shown === 'playing' ? panelSwitches(state, ui) : ''}`;

// The minimal app: a small window with a title bar to move it by, and nothing to go to.
const minimalFrame = () => html`
    <i class="edge" data-edge></i>
    <header class="top">
        <span class="brand">${logo()}<b>ARAM Tracker</b>${state.app.beta ? html`<small>Beta</small>` : ''}</span>
        <span class="space"></span>
        <div class="buttons">
            <button type="button" data-window="minimize" aria-label="Minimise"><i class="min"></i></button>
            <button type="button" class="close" data-window="close" aria-label="Close">${icon('x-mark')}</button>
        </div>
    </header>
    <main id="main" data-key="main-minimal">${minimalView(state, ui)}</main>
    ${notices(false)}`;

// What the window says in a corner: what's new, an account to add, or a word from the app.
const notices = busy => {
    const { app, account } = state;
    return html`
        <div class="notices">
            ${app.whatsNew && !busy ? html`
                <section class="notice news">
                    <div><b>New in ${app.whatsNew.version}</b>${app.whatsNew.notes.split('\n').filter(Boolean).map(line => html`<p>${line.replace(/^[-*]\s*/, '')}</p>`)}</div>
                    <button type="button" class="button" data-do="dismissWhatsNew">Got it</button>
                </section>` : ''}
            ${account.unlinked && ui.unlinkedDismissed !== account.unlinked && !busy ? html`
                <section class="notice">
                    <p><b>${account.unlinked}</b> isn't on your ARAM Tracker profile yet. Its games wait here until it is.</p>
                    <button type="button" class="button" data-do="linkAccount">Add it</button>
                    <button type="button" class="round" data-do="dismissUnlinked" aria-label="Not now">${icon('x-mark')}</button>
                </section>` : ''}
            ${app.notice ? html`<section class="notice"><p>${app.notice}</p><button type="button" class="round" data-do="dismissNotice" aria-label="Dismiss">${icon('x-mark')}</button></section>` : ''}
        </div>`;
};

function frame(shown) {
    if (state.app.over) return overFrame(shown);
    if (shown === 'minimal') return minimalFrame();

    const { app, mode, now, account } = state;
    const player = now?.player;
    const busy = state.stage === 'pick' || state.stage === 'playing';
    const choice = account.tiles.length > 1 && !busy;
    const at = shown === 'game' ? 'games' : ['pick', 'playing', 'result', 'now'].includes(shown) ? 'now' : shown;

    const nav = PAGES.map(([page, label, sign]) => html`
        <button type="button" class="${at === page ? 'on' : ''}" data-do="page" data-page="${page}">${icon(sign)}<span>${page === 'now' && state.stage === 'pick' ? 'Pick' : page === 'now' && state.stage === 'playing' ? 'In game' : label}</span>${page === 'now' && busy && at !== 'now' ? html`<i class="dot live"></i>` : ''}</button>`);

    return html`
        <i class="edge" data-edge></i>
        <header class="top">
            <button type="button" class="brand" data-do="page" data-page="now" aria-label="ARAM Tracker">${logo()}${app.demo ? html`<small>${app.practice ? 'Practice' : 'Demo'}</small>` : app.beta ? html`<small>Beta</small>` : ''}</button>
            ${shown === 'welcome' ? '' : html`<nav class="pages">${nav}</nav>`}
            <span class="space"></span>
            ${app.beta && account.canReport ? html`<button type="button" class="tell" data-do="report" title="Report a problem" aria-label="Report a problem">${solid('bug-ant')}</button>` : ''}
            ${app.updateReady ? html`<button type="button" class="update" data-do="installUpdate">${icon('arrow-down-tray')}<span>Update</span></button>` : ''}
            ${shown === 'welcome' ? '' : html`
                <div class="modes${busy ? ' fixed' : ''}" role="group" aria-label="Mode">
                    ${[[450, 'ARAM'], [2400, 'Mayhem']].map(([queue, label]) => html`<button type="button" class="${mode.queueId === queue ? 'on' : ''}" data-do="mode" data-queue="${queue}">${label}</button>`)}
                </div>
                <button type="button" class="me${at === 'settings' || (choice && ui.menu) ? ' on' : ''}" data-do="${choice ? 'menu' : 'page'}" data-page="settings" aria-label="${choice ? 'Accounts and settings' : 'You and settings'}">
                    ${player ? avatar({ iconId: player.iconId, level: player.level, metal: player.metal, share: player.into / Math.max(1, player.needed), size: 32, plate: false }) : icon('cog-6-tooth')}
                </button>`}
            <div class="buttons">
                <button type="button" data-window="minimize" aria-label="Minimise"><i class="min"></i></button>
                ${app.docked ? html`<button type="button" data-window="undock" aria-label="Back to a window"><i class="max"></i></button>` : html`<button type="button" data-window="maximize" aria-label="${app.maximized ? 'Restore' : 'Maximise'}"><i class="${app.maximized ? 'restore' : 'max'}"></i></button>`}
                <button type="button" class="close" data-window="close" aria-label="Close">${icon('x-mark')}</button>
            </div>
        </header>
        ${choice && ui.menu ? accounts(account.tiles) : ''}
        <main id="main" data-key="main-${shown}">
            ${VIEWS[shown]()}
        </main>
        ${notices(busy)}
        ${app.practice && !app.docked ? practice() : ''}
        ${poster(state, ui)}
        ${report(ui)}
        ${shown === 'welcome' ? '' : html`<nav class="tabbar">${nav}</nav>`}`;
}

// The player's Riot accounts: the window shows one at a time.
const accounts = tiles => html`
    <div class="menu" data-key="menu">
        <button type="button" class="backdrop" data-do="menu" aria-label="Close"></button>
        <section class="accounts">
            ${tiles.map(a => html`
                <button type="button" class="${a.viewed ? 'on' : ''}" data-key="account-${a.riotId}" data-do="account" data-id="${a.riotId}">
                    ${avatar({ iconId: a.iconId, level: a.level, metal: a.metal, size: 44 })}
                    <span><b>${nameOf(a.riotId)}</b><small>${a.rank ? `#${a.rank} with ${number(a.points)} points` : a.games ? plural(a.games, 'game') : 'Not played this month'}</small></span>
                    ${a.signedIn ? html`<i class="dot live" title="Signed in to League"></i>` : ''}
                </button>`)}
            <button type="button" class="more" data-do="page" data-page="settings">${icon('cog-6-tooth')}<b>Settings</b></button>
        </section>
    </div>`;

// The practice client is often behind this window, so its steps are here too.
const PHASES = [['Lobby', 'Lobby'], ['ChampSelect', 'Champion select'], ['InProgress', 'In game'], ['EndOfGame', 'After the game']];

const stepper = (action, label) => html`
    <span class="stepper"><button type="button" data-do="${action}" data-by="-1" aria-label="Previous">${icon('arrow-left')}</button><b>${label}</b><button type="button" data-do="${action}" data-by="1" aria-label="Next">${icon('arrow-right')}</button></span>`;

const practice = () => html`
    <aside class="practice">
        ${PHASES.map(([phase, label]) => html`<button type="button" class="${state.league.phase === phase ? 'on' : ''}" data-do="practiceGo" data-phase="${phase}">${label}</button>`)}
        ${stepper('practiceEvent', state.app.practice.eventName ?? 'No event')}
        ${state.league.phase === 'Lobby' ? stepper('practiceParty', state.app.practice.party ? plural(state.app.practice.party, 'friend') : 'Alone') : ''}
        <button type="button" class="quit" data-do="endPractice" aria-label="End practice">${icon('x-mark')}</button>
    </aside>`;

// ---- Drawing

function draw() {
    if (!state) return;

    if (LOOSE) {
        document.documentElement.className = [still() ? 'calm' : '', 'loose', `stage-${state.stage}`].filter(Boolean).join(' ');
        morph(root, loosePanel(state, ui, LOOSE));
        fit();
        tellSolid();
        return;
    }

    const shown = moment();
    if (drawn !== shown) ui.scrolled = false;
    follow(shown);
    document.documentElement.className = [still() ? 'calm' : '', window.innerWidth < SLIM ? 'slim' : '', state.app.docked ? 'docked' : '', state.app.over ? 'on-game' : '', ui.scrolled ? 'scrolled' : '', ui.posing ? 'posing' : '', ui.pose ? `pose-${ui.pose}` : '', `stage-${state.stage}`, `at-${shown}`].filter(Boolean).join(' ');

    const paint = () => {
        morph(root, frame(shown));
        counts();
        tellSolid();
    };

    // A new moment slides over the last one; the same one is changed in place.
    if (drawn !== null && drawn !== shown && !still() && !ui.pose && document.visibilityState === 'visible' && document.startViewTransition) {
        sliding = document.startViewTransition(paint);
        sliding.finished.finally(() => { sliding = null; });
    } else {
        paint();
    }

    drawn = shown;
}

// A split panel's window is as tall as what's in it: the app is told whenever that changes, pictures loading included.
let told = 0;
const watched = new WeakSet();
const sizer = LOOSE ? new ResizeObserver(() => fit()) : null;

function fit() {
    const box = root.firstElementChild;
    if (!box || !sizer) return;
    for (const part of [box, ...box.children]) {
        if (!watched.has(part)) {
            watched.add(part);
            sizer.observe(part);
        }
    }
    const height = Math.ceil(box.scrollHeight);
    if (height > 0 && height !== told) {
        told = height;
        send('size', { height });
    }
}

// What scrolls under the title bar is covered once it does.
document.addEventListener('scroll', event => {
    if (event.target.id !== 'main') return;
    const scrolled = event.target.scrollTop > 8;
    if (scrolled !== ui.scrolled) document.documentElement.classList.toggle('scrolled', ui.scrolled = scrolled);
}, true);

// The result waits until the game has been counted, then plays once.
function follow(shown) {
    if (shown !== 'result') return;

    const { result } = state;
    const id = result.game.matchId;

    if (!result.earned?.counted || ui.played === id) return;

    ui.played = id;
    play();
}

function play() {
    timers.forEach(clearTimeout);
    timers = [];

    if (still()) {
        ui.step = 4;
        return;
    }

    ui.step = 0;
    let wait = 250;
    [1, 2, 3].forEach((step, i) => {
        wait += i === 0 ? 0 : STEPS[i - 1] + 600;
        timers.push(setTimeout(() => { ui.step = step; draw(); }, wait));
    });
    timers.push(setTimeout(() => { ui.step = 4; draw(); }, wait + STEPS[2]));
}

// Numbers count up from what they last showed.
const ease = t => 1 - (1 - t) ** 4;

function counts() {
    for (const node of root.querySelectorAll('[data-count]')) {
        const to = Number(node.dataset.count);
        const print = value => { node.textContent = 'sign' in node.dataset ? `${value < 0 ? '−' : '+'}${number(Math.abs(value))}` : number(value); };

        if (node.target === to) continue;

        const from = node.target ?? ('from' in node.dataset ? Number(node.dataset.from) : to);
        node.target = to;

        if (still() || from === to) {
            print(to);
            continue;
        }

        const start = performance.now();
        const length = 1300;
        const tick = at => {
            if (node.target !== to || !node.isConnected) return;
            const share = Math.min(1, (at - start) / length);
            print(from + (to - from) * ease(share));
            if (share < 1) requestAnimationFrame(tick);
        };
        requestAnimationFrame(tick);
        // A window in the background gets no frames: the number is right either way.
        setTimeout(() => { if (node.target === to) print(to); }, length + 400);
    }
}

// The clocks run between states.
setInterval(() => {
    if (!state || document.visibilityState !== 'visible') return;

    if (state.pick) {
        const time = timeLeft(state.pick);
        for (const timer of root.querySelectorAll('[data-timer]')) {
            timer.firstElementChild.textContent = time === null ? '' : Math.ceil(time);
            timer.classList.toggle('soon', time !== null && time < 10);
        }
    }
    for (const node of root.querySelectorAll('[data-clock]')) {
        if (node.told !== node.dataset.clock) {
            node.told = node.dataset.clock;
            node.since = Date.now();
        }
        node.textContent = clock(Number(node.dataset.clock) + (Date.now() - node.since) / 1000);
    }
}, 500);

// ---- What's pressed

function open(page, args = {}) {
    if (page === 'game' && ui.page !== 'game') ui.back = ui.page;
    ui.page = page;
    ui.style = null;
    ui.sure = false;
    ui.copied = false;
    ui.menu = false;
    ui.poster = null;
    send('page', { page, ...args });
}

const ACTIONS = {
    page: ({ page }) => open(page),
    back: () => open(ui.back),
    mode: ({ queue }) => send('mode', { queueId: Number(queue) }),
    scope: ({ scope }) => {
        ui.eventBoard = false;
        send('page', { page: 'race', scope });
    },
    eventBoard: () => {
        if (ui.page !== 'race') open('race');
        ui.eventBoard = true;
        document.getElementById('main')?.scrollTo(0, 0);
    },
    champion: ({ id }) => { open('champions', { championId: Number(id) }); },
    openGame: ({ match }) => open('game', { matchId: match }),
    compare: ({ id }) => {
        const champion = Number(id);
        ui.compare = ui.compare === champion || champion === state.pick?.me?.id ? null : champion;
        ui.style = null;
        send('show', { championId: ui.compare ?? 0 });
    },
    style: ({ style }) => { ui.style = style; },
    sort: ({ sort }) => {
        // A champion's name finds no augment, and the other way round.
        if ((sort === 'augments') !== (ui.sort === 'augments')) ui.search = '';
        ui.sort = sort;
    },
    role: ({ role }) => { ui.role = ui.role === role ? null : role; },
    shelf: ({ shelf }) => { ui.shelf = shelf ?? ''; },
    openUrl: ({ url }) => { if (url) send('openUrl', { url }); },
    continue: () => seen(state.result.game.matchId),
    replay: () => {
        document.getElementById('main')?.scrollTo(0, 0);
        play();
    },
    finishSetup: () => send('finishSetup', { startWithWindows: ui.startWithWindows, layout: ui.layout }),
    settingsTab: ({ tab }) => {
        ui.settingsTab = tab;
        ui.sure = false;
        hooks.resets.forEach(reset => reset('section'));
        ui.recordingKeys = false;
        ui.keysProblem = null;
        document.getElementById('main')?.scrollTo(0, 0);
    },
    pickLayout: ({ value }) => { ui.layout = value === 'minimal' ? 'minimal' : 'full'; },
    // From the full app to the minimal one, or back: it opens on its first page.
    layout: ({ layout }) => {
        ui.page = 'now';
        ui.menu = false;
        ui.poster = null;
        send('layout', { layout });
    },
    disconnect: () => {
        if (ui.sure) send('disconnect');
        ui.sure = !ui.sure;
    },
    menu: () => { ui.menu = !ui.menu; },
    byCode: () => { ui.byCode = true; },
    dismissUnlinked: () => { ui.unlinkedDismissed = state.account.unlinked; },
    panels: () => { ui.panels = !ui.panels; },
    // A panel turned on or off, over the game or in the window: at once here, and kept by the app for the next game.
    panel: ({ panel, where }) => {
        const place = where === 'window' ? 'window' : 'over';
        const on = panelOff(state, ui, panel, place);
        ui.turning[`${place}:${panel}`] = on;
        send('panel', { key: panel, on, where: place });
    },
    // Split out of the column into a window of its own over the game, or put back. A panel split from the column goes
    // beside it, by where it was.
    split: ({ panel }) => {
        const split = !panelSplit(state, ui, panel);
        const top = split ? document.querySelector(`[data-key="ig-${panel}"]`)?.getBoundingClientRect().top ?? 0 : 0;
        ui.splitting[panel] = split;
        ui.panels = ui.panels && !LOOSE;
        send('split', { key: panel, split, top: Math.max(0, top) });
    },
    unsplit: () => {
        const split = new Set([...(state.settings.loosePanels ?? []), ...Object.keys(ui.splitting).filter(key => ui.splitting[key])]);
        for (const key of split) {
            ui.splitting[key] = false;
            send('split', { key, split: false });
        }
    },
    // Every augment, or the list to add a taken one from: one at a time, each opening at its top.
    augmentTiers: ({ open }) => {
        ui.augmentSearch = '';
        ui.tierRating = null;
        if (open === '1') send('augmentPicker', { open: false });
        send('augmentTiers', { open: open === '1' });
    },
    tierRarity: ({ rarity }) => {
        ui.tierRarity = rarity;
        ui.tierRating = null;
        ui.augmentSearch = '';
    },
    tierRating: ({ rating }) => {
        ui.tierRating = rating === '' ? null : Number(rating);
        ui.augmentSearch = '';
    },
    augmentPicker: ({ open }) => {
        ui.augmentSearch = '';
        if (open === '1') send('augmentTiers', { open: false });
        send('augmentPicker', { open: open === '1' });
    },
    augmentTake: ({ id }) => send('augmentTake', { id: Number(id) }),
    augmentRemove: ({ id }) => send('augmentRemove', { id: Number(id) }),
    account: ({ id }) => {
        ui.menu = false;
        send('account', { riotId: id });
    },
    over: () => send('over'),
    recordKeys: () => {
        ui.recordingKeys = !ui.recordingKeys;
        ui.keysProblem = null;
    },
    practice: () => {
        open('now');
        send('practice');
    },
    practiceEvent: ({ by }) => send('practiceEvent', { by: Number(by) }),
    practiceParty: ({ by }) => send('practiceParty', { by: Number(by) }),
    report: () => {
        ui.menu = false;
        send('report');
    },
    reportKind: ({ kind }) => { ui.report.kind = kind; },
    closeReport: () => { ui.report = null; },
    practiceGo: ({ phase }) => {
        open('now');
        send('practiceGo', { phase });
    },
    poster: ({ run }) => {
        ui.poster = run;
        ui.copied = false;
    },
    closePoster: () => { ui.poster = null; },
    copyPoster: () => picture('poster'),
    copyPicture: () => {
        ui.posing = true;
        picture('picture');
    },
};

// The app remembers it too: a window that was in the tray for a while starts over.
function seen(id) {
    ui.seen = id;
    send('seen', { matchId: id });
}

// The part alone in the window's top corner over a blank page, the slide between moments ended, so the picture is of
// it and nothing else: not what was on the screen before, nor what's scrolled over it. Two frames, so it's drawn so.
function picture(part) {
    sliding?.skipTransition();
    const element = root.querySelector(`[data-${part}]`);

    if (!element) {
        ui.posing = false;
        ui.copied = 'no';
        return;
    }

    const { width, height } = element.getBoundingClientRect();
    document.documentElement.style.setProperty('--pose-width', `${width}px`);
    document.documentElement.style.setProperty('--pose-height', `${height}px`);
    ui.pose = part;
    requestAnimationFrame(() => requestAnimationFrame(() => {
        const at = root.querySelector(`[data-${part}]`)?.getBoundingClientRect() ?? { x: 0, y: 0, width, height };
        send('copyPicture', { x: at.x, y: at.y, width: at.width, height: at.height });
    }));
}

document.addEventListener('click', event => {
    const button = event.target.closest('[data-do], [data-window]');
    if (!button) return;

    if (button.dataset.window) {
        send('window', { action: button.dataset.window });
        return;
    }

    const act = ACTIONS[button.dataset.do];
    if (act) act(button.dataset);
    else send(button.dataset.do);
    draw();
});

document.addEventListener('change', event => {
    const { target } = event;
    if (target.dataset.setting) send('setting', { key: target.dataset.setting, value: target.checked });
    else if ('sending' in target.dataset) send('toggleSending');
    else if (target.dataset.report && ui.report) {
        ui.report[target.dataset.report] = target.checked;
        draw();
    }
    else if ('welcomeStart' in target.dataset) ui.startWithWindows = target.checked;
    else hooks.changes.some(change => change(target));
});

document.addEventListener('input', event => {
    if (event.target.id === 'champion-search') {
        ui.search = event.target.value;
        draw();
    } else if (event.target.id === 'augment-search') {
        ui.augmentSearch = event.target.value;
        draw();
    } else if (hooks.inputs[event.target.id]) {
        hooks.inputs[event.target.id](event.target.value);
    } else if (event.target.id === 'pair-code') {
        ui.code = event.target.value;
        if (ui.codeMissing) {
            ui.codeMissing = false;
            draw();
        }
    } else if (event.target.id === 'report-text' && ui.report) {
        ui.report.text = event.target.value;
    } else if ('seeThrough' in event.target.dataset && state) {
        seeThrough(Number(event.target.value));
    }
});

document.addEventListener('submit', event => {
    event.preventDefault();
    if (event.target.dataset.form === 'pair') {
        if (ui.code.trim()) {
            send('pair', { code: ui.code.trim() });
        } else {
            // Nothing typed: say so, rather than doing nothing.
            ui.codeMissing = true;
            draw();
            document.getElementById('pair-code')?.focus();
        }
    }
    if (hooks.forms[event.target.dataset.form]) {
        hooks.forms[event.target.dataset.form]();
        draw();
    }
    if (event.target.dataset.form === 'report' && ui.report && !ui.report.busy) {
        const { kind, text, withPicture, withLog } = ui.report;
        ui.report.error = text.trim() ? null : 'Write something first.';
        if (text.trim()) {
            ui.report.busy = true;
            send('sendReport', { kind, message: text.trim(), picture: withPicture, log: withLog });
        }
        draw();
    }
});

// Keys for over the game, from a key press: written the way the app keeps them, such as "Ctrl+Shift+Space".
function keysFrom(event) {
    const { code } = event;
    const key = code === 'Space' ? 'Space'
        : /^Key[A-Z]$/.test(code) ? code.slice(3)
        : /^Digit\d$/.test(code) ? code.slice(5)
        : /^F\d{1,2}$/.test(code) ? code
        : /^Numpad\d$/.test(code) ? `Num${code.slice(6)}`
        : { Tab: 'Tab', Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown', Insert: 'Insert', Delete: 'Delete', Backquote: '`' }[code];
    return key ? [event.ctrlKey && 'Ctrl', event.altKey && 'Alt', event.shiftKey && 'Shift', key].filter(Boolean).join('+') : null;
}

function recordKeys(event) {
    event.preventDefault();
    if (['Control', 'Alt', 'Shift', 'Meta'].includes(event.key)) return;
    if (event.key === 'Escape') {
        ui.recordingKeys = false;
        ui.keysProblem = null;
    } else if (!(event.ctrlKey || event.altKey) || !keysFrom(event)) {
        ui.keysProblem = 'Hold Ctrl or Alt, and press one more key: a letter, a number, Space or an F key.';
    } else {
        ui.recordingKeys = false;
        ui.keysProblem = null;
        send('overKeys', { keys: keysFrom(event) });
    }
    draw();
}

document.addEventListener('keydown', event => {
    if (ui.recordingKeys && moment() === 'settings') {
        recordKeys(event);
    } else if (event.ctrlKey && PAGES[Number(event.key) - 1]) {
        open(PAGES[Number(event.key) - 1][0]);
        draw();
    } else if (event.key === 'Escape') {
        if (ui.report) ui.report = null;
        else if (ui.panels) ui.panels = false;
        else if (state?.playing?.augments?.choices) ACTIONS.augmentPicker({});
        else if (state?.playing?.tiers) ACTIONS.augmentTiers({});
        else if (ui.poster) ui.poster = null;
        else if (ui.menu) ui.menu = false;
        else if (ui.page === 'game') ACTIONS.back();
        else if (ui.page === 'champions' && state?.champions?.selected) open('champions');
        else if (ui.page === 'now' && moment() === 'result') ACTIONS.continue();
        else return;
        draw();
    } else if (event.key.length === 1 && !event.ctrlKey && !event.altKey && ui.page === 'champions' && !ui.report && !state?.champions?.selected && document.activeElement?.tagName !== 'INPUT') {
        document.getElementById('champion-search')?.focus();
    }
});

// The window's top edge is under the page, so the page passes the drag on.
document.addEventListener('mousedown', event => {
    if ('edge' in event.target.dataset) send('window', { action: 'resizeTop' });
});

watchPictures();

let resizing = 0;
window.addEventListener('resize', () => {
    cancelAnimationFrame(resizing);
    resizing = requestAnimationFrame(draw);
});
document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') draw();
    else {
        // Put away, the mouse isn't over it any more, and the window forgets it was solid.
        hovering = false;
        solidSent = null;
    }
});

// ---- See-through over the game (SeeThrough in the app)

// A see-through window over the game is solid while it's used: with the mouse over it, or while it has a skill point
// to spend. Moving the slider shows how see-through it'll be for a moment, though the mouse is on it.
let hovering = false;
let solidSent = null;
let showingFade = 0;
let fadeTimer = 0;

function tellSolid() {
    if (!state || !(LOOSE || state.app.over) || document.visibilityState !== 'visible') {
        solidSent = null;
        return;
    }

    const faded = (state.settings.overOpacity ?? 100) < 100;
    const used = state.settings.overSolidWhenUsed !== false && (hovering || !!document.querySelector('.ig-point.now'));
    const on = faded && used && Date.now() >= showingFade;
    if (on === solidSent) return;

    solidSent = on;
    send('solid', { on });
}

document.documentElement.addEventListener('mouseenter', () => {
    hovering = true;
    tellSolid();
});
document.addEventListener('mousemove', () => {
    if (hovering) return;
    hovering = true;
    tellSolid();
});
document.documentElement.addEventListener('mouseleave', () => {
    hovering = false;
    tellSolid();
});

function seeThrough(value) {
    if (value === seeThroughOf(state, ui)) return;
    ui.seeThrough = value;
    send('overOpacity', { value: 100 - value });

    showingFade = Date.now() + 1500;
    clearTimeout(fadeTimer);
    fadeTimer = setTimeout(tellSolid, 1600);
    draw();
}

// ---- The app's side

host?.addEventListener('message', ({ data }) => {
    if (data.type === 'copied') {
        ui.posing = false;
        ui.pose = null;
        ui.copied = data.ok ? 'yes' : 'no';
        draw();
        setTimeout(() => { ui.copied = false; draw(); }, data.ok ? 2500 : 4000);
        return;
    }
    if (data.type === 'report') {
        ui.report = { kind: 'bug', text: '', picture: data.picture, withPicture: !!data.picture, withLog: true, busy: false, error: null, done: false };
        draw();
        document.getElementById('report-text')?.focus();
        return;
    }
    if (data.type === 'reported') {
        if (ui.report) Object.assign(ui.report, { busy: false, done: data.ok, error: data.text });
        draw();
        return;
    }
    if (data.type !== 'state') return;

    const before = state?.stage;
    const wasOver = !!state?.app.over;
    state = data.state;
    loadExtras(state.app.extras);
    ui.seen ??= state.app.seen;
    learn(state);
    useVersion(state.app.ddragon);

    if (state.stage === 'pick') {
        ui.mySkin = state.pick.mySkin;
        // A champion that left the bench has nothing to be compared with.
        if (!state.pick.candidates.some(c => c.champion.id === ui.compare)) ui.compare = null;
    }
    if (state.stage === 'playing') ui.mySkin = state.playing.mySkin || ui.mySkin;
    else ui.panels = false;

    // A panel that was turned is as the app keeps it now.
    for (const [turned, on] of Object.entries(ui.turning)) {
        const [place, key] = turned.split(':');
        if (hiddenIn(state, place).includes(key) !== on) delete ui.turning[turned];
    }
    for (const [key, split] of Object.entries(ui.splitting)) {
        if ((state.settings.loosePanels ?? []).includes(key) === split) delete ui.splitting[key];
    }
    if (ui.seeThrough !== undefined && 100 - (state.settings.overOpacity ?? 100) === ui.seeThrough) delete ui.seeThrough;

    // Champion select, a game and its result come to the front by themselves.
    if (state.stage !== before && before !== undefined) {
        ui.style = null;
        hooks.resets.forEach(reset => reset('stage'));
        if (state.stage !== 'ready') {
            ui.page = 'now';
            ui.menu = false;
            ui.poster = null;
        }
        // A result that has played doesn't come back after a champion select someone left.
        if (state.stage === 'pick' && ui.played) seen(ui.played);
    }

    // Brought over the game, it starts at the top, with the next item: a glance, not where it was left.
    // The mouse is wherever it was, not over it, until it moves onto it.
    if (state.app.over && !wasOver) {
        ui.panels = false;
        hovering = false;
    }

    draw();

    if (state.app.over && !wasOver) document.getElementById('main')?.scrollTo(0, 0);
});

send('ready');
