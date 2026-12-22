// The practice client: a made-up League client to click through, so the companion beside it can be seen at every step.
import { html, morph } from './dom.js';
import { icon } from './icons.js';
import { art, artUrl, clock, kda, plural, portrait, signed, useVersion } from './parts.js';
import { watchPictures } from './pictures.js';

const host = window.chrome?.webview;
const root = document.getElementById('app');
const send = (name, args = {}) => host?.postMessage({ name, args });

let state = null;

const STEPS = [['Lobby', 'Lobby'], ['ChampSelect', 'Champion select'], ['InProgress', 'In game'], ['EndOfGame', 'After the game']];
const MODES = [[450, 'ARAM'], [2400, 'Mayhem']];

const stepper = (title, action, label, note = '') => html`
    <span class="stepper" title="${note}"><small>${title}</small><button type="button" data-do="${action}" data-by="-1" aria-label="Previous">${icon('arrow-left')}</button><b>${label}</b><button type="button" data-do="${action}" data-by="1" aria-label="Next">${icon('arrow-right')}</button></span>`;

const modeName = () => MODES.find(([queue]) => queue === state.queueId)?.[1];

const SCENES = {
    Lobby: () => html`
        <div class="middle">
            <h1>${state.party ? `You and ${state.party}.` : 'Lobby.'}</h1>
            <p class="lead">${state.event ? state.event.description : state.games ? `${plural(state.games, 'game')} played. Pick the mode of the next one.` : 'Pick a mode, put an event on or bring friends with the arrows at the top, then find a game.'}</p>
            <div class="tabs">${MODES.map(([queue, label]) => html`<button type="button" class="${state.queueId === queue ? 'on' : ''}" data-do="mode" data-queue="${queue}">${label}</button>`)}</div>
            <p class="actions"><button type="button" class="button primary" data-do="go" data-phase="ChampSelect">Find a game</button></p>
        </div>`,

    ChampSelect: () => html`
        <div class="middle">
            <h1>${state.mine.name}.</h1>
            <p class="lead">Take one from the bench or reroll, and see what the companion makes of it.</p>
            <div class="bench">
                ${state.bench.map(c => html`<button type="button" class="tile" data-key="bench-${c.id}" data-do="swap" data-id="${c.id}">${portrait(c)}<span class="label"><b>${c.name}</b></span></button>`)}
            </div>
            <p class="actions">
                <button type="button" class="button primary" data-do="go" data-phase="InProgress">Start the game</button>
                <button type="button" class="button" data-do="reroll" ${state.rerolls ? '' : html`disabled`}>${icon('arrow-path')}Reroll</button>
            </p>
        </div>
        <div class="allies">${state.team.map(c => html`<span data-key="mate-${c.id}">${portrait(c)}<b>${c.name}</b></span>`)}</div>
        <div class="timer">${Math.ceil(state.secondsLeft)}</div>`,

    InProgress: () => state.cards?.length ? html`
        <div class="cards">
            ${state.cards.map(c => html`
                <button type="button" class="card-pick ${c.rarity ?? 'silver'}" data-key="card-${c.id}" data-do="take" data-id="${c.id}">
                    ${c.icon ? html`<img src="${c.icon}" alt="">` : html`<i></i>`}
                    <b>${c.name}</b>
                    <small>${c.rarity ?? 'silver'}</small>
                    ${c.text ? html`<span>${c.text}</span>` : ''}
                </button>`)}
        </div>` : html`
        <div class="middle">
            <h1>${state.gameMinutes === null ? 'Loading.' : clock(state.gameMinutes * 60)}</h1>
            <p class="lead">${state.mine.name} in ${modeName()}. End it when you've seen enough.</p>
            <p class="actions">
                <button type="button" class="button primary" data-do="end" data-win="1">Win it</button>
                <button type="button" class="button" data-do="end">Lose it</button>
                <button type="button" class="button" data-do="end" data-remake="1">Remake</button>
                ${state.queueId === 2400 ? html`<button type="button" class="button" data-do="cards">Augment cards</button>` : ''}
            </p>
        </div>`,

    EndOfGame: () => html`
        <div class="middle">
            <h1>${state.last?.win ? 'Victory.' : 'Defeat.'}</h1>
            ${state.last ? html`<p class="lead">${state.last.champion.name}, ${state.last.kills} / ${state.last.deaths} / ${state.last.assists}, ${kda(state.last)} KDA. Worth ${signed(state.last.points)} points once it's counted.</p>` : ''}
            <p class="actions">
                <button type="button" class="button primary" data-do="go" data-phase="ChampSelect">Play again</button>
                <button type="button" class="button" data-do="go" data-phase="Lobby">Back to the lobby</button>
            </p>
        </div>`,
};

function view() {
    const shown = state.phase === 'EndOfGame' && state.last ? state.last.champion : state.mine;
    const at = STEPS.findIndex(([phase]) => phase === state.phase);
    const event = state.phase === 'Lobby' ? state.event : null;

    return html`
        <div class="client at-${state.phase}${state.phase === 'EndOfGame' && !state.last?.win ? ' lost' : ''}">
            <div class="scene" data-key="scene-${event?.key ?? shown.id}">${event ? artUrl(event.art) : art(shown)}<div class="shade"></div></div>
            <header class="top">
                <b>Practice client</b><span class="quiet">Nothing here is sent.</span>
                <span class="space"></span>
                ${stepper('Event', 'event', state.event?.name ?? 'None', state.event?.description ?? 'Put one of ARAM Tracker\'s events on')}
                ${stepper('Friends', 'party', state.party || 'Alone', 'Who\'s in the lobby with you')}
                <div class="tabs small" title="The sizes the League client comes in">${[1024, 1280, 1600].map(width => html`<button type="button" class="${state.width === width ? 'on' : ''}" data-do="size" data-width="${width}">${width}</button>`)}</div>
                <div class="buttons">
                    <button type="button" data-do="minimize" aria-label="Minimise"><i class="min"></i></button>
                    <button type="button" class="close" data-do="close" aria-label="Close">${icon('x-mark')}</button>
                </div>
            </header>
            ${SCENES[state.phase]?.() ?? ''}
            <footer>
                <nav>${STEPS.map(([phase, label], i) => html`<button type="button" class="${i === at ? 'on' : i < at ? 'done' : ''}" data-do="go" data-phase="${phase}"><i></i>${label}</button>`)}</nav>
                <label class="setting" title="How long ARAM Tracker takes to count a game">
                    <span><b>Slow counting</b><small>The score comes after 45 seconds</small></span>
                    <input type="checkbox" role="switch" data-slow ${state.slowCounting ? html`checked` : ''}><i class="switch"></i>
                </label>
            </footer>
        </div>`;
}

const ACTIONS = {
    go: ({ phase }) => send('go', { phase }),
    end: ({ win, remake }) => send('end', { win: win === '1', remake: remake === '1' }),
    mode: ({ queue }) => send('mode', { queueId: Number(queue) }),
    swap: ({ id }) => send('swap', { championId: Number(id) }),
    event: ({ by }) => send('event', { by: Number(by) }),
    party: ({ by }) => send('party', { by: Number(by) }),
    size: ({ width }) => send('size', { width: Number(width) }),
    take: ({ id }) => send('take', { id: Number(id) }),
};

document.addEventListener('click', event => {
    const button = event.target.closest('[data-do]');
    if (button) (ACTIONS[button.dataset.do] ?? (() => send(button.dataset.do)))(button.dataset);
});

document.addEventListener('change', event => { if ('slow' in event.target.dataset) send('slow', { value: event.target.checked }); });

watchPictures();

host?.addEventListener('message', ({ data }) => {
    state = data;
    useVersion(state.ddragon);
    morph(root, view());
});

send('ready');
