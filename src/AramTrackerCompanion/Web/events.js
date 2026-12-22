// ARAM Tracker's events: the band on Now, the board on the month's page, and what a game did for one. An event leads
// while it's on, so it brings its art, and its weather over the top of Now.
import { html } from './dom.js';
import { icon, solid } from './icons.js';
import { artUrl, left, number, out, pill, plural, signed } from './parts.js';

// "Winter Brawl 2026" is Winter Brawl on a tab.
export const shortName = live => live.name.replace(/\s+\d{4}$/, '');

const classes = live => (live.classes ?? []).map(c => `${c.toLowerCase()}s`).join(' and ');

// What playing does for it, in a line.
const rule = live => (live.classes?.length ? `Only ${classes(live)} count, on a board of its own.`
    : live.championIds?.length ? 'Only some champions count, on a board of its own.'
    : live.ownBoard ? 'Every game counts, on a board of its own.'
    : `Every game counts ×${live.multiplier} on the monthly leaderboard.`);

const gapTo = live => (live.above ? Math.max(1, Math.ceil(live.above.points - live.points)) : null);

// Where the player is in it: a place, or what's missing for one.
function place(live) {
    const gap = gapTo(live);
    if (!live.joined) return { big: 'Join', small: 'to take part' };
    if (!live.rank) return live.gamesLeft > 0 ? { big: `${live.gamesLeft}`, small: `${live.games ? 'more ' : ''}${live.gamesLeft === 1 ? 'game' : 'games'} for an award` } : { big: number(live.points), small: 'points' };
    return { big: `#${live.rank}`, small: gap === null ? 'and first' : `${number(gap)} points to #${live.above.rank}` };
}

// White shapes over the art, as on ARAM Tracker's front page: snow, lanterns, petals, sparks, bubbles and leaves.
const WEATHER = {
    winter: { kind: 'snow', count: 44, way: 'falling', size: [2, 5], time: [11, 19], spin: false },
    lunar: { kind: 'lantern', count: 16, way: 'rising', size: [7, 12], time: [20, 30], spin: false },
    spring: { kind: 'petal', count: 24, way: 'falling', size: [6, 10], time: [13, 21], spin: true },
    midseason: { kind: 'spark', count: 34, way: 'rising', size: [2, 3], time: [6, 11], spin: false },
    summer: { kind: 'bubble', count: 22, way: 'rising', size: [6, 16], time: [12, 22], spin: false },
    harrowing: { kind: 'leaf', count: 18, way: 'falling', size: [8, 13], time: [12, 18], spin: true },
};

export function weather(live) {
    const w = WEATHER[live?.theme];
    if (!w) return '';

    return html`
        <div class="weather ${w.kind} ${w.way}" data-key="weather-${w.kind}" aria-hidden="true">
            ${Array.from({ length: w.count }, (_, i) => {
                // Spread with fixed steps rather than at random, so drawing it again changes nothing.
                const size = w.size[0] + (i * 7) % (w.size[1] - w.size[0] + 1);
                const time = w.time[0] + (i * 5) % (w.time[1] - w.time[0] + 1);
                const spin = w.spin ? ((i * 11) % 2 ? 1 : -1) * (180 + (i * 37) % 360) : 0;
                return html`<i style="left:${(i * 37 + 11) % 100}%;--size:${size}px;--drift:${((i * 13) % 9) - 4}rem;--spin:${spin}deg;--time:${time}s;animation-delay:-${((i * 1.7) % time).toFixed(1)}s;opacity:${(0.35 + ((i * 3) % 6) / 10).toFixed(2)}"></i>`;
            })}
        </div>`;
}

export function eventBand(state) {
    const live = state.event?.live;
    if (!live) return '';
    const at = place(live);

    return html`
        <button type="button" class="event-band ${live.theme ?? ""}" data-key="event-${live.name}" data-do="${live.joined ? 'eventBoard' : 'openUrl'}" data-url="${live.url ?? ''}">
            <span class="scene">${live.art ? artUrl(live.art) : ''}<i class="shade"></i></span>
            <span class="what">
                <small><i class="dot live"></i>On now${live.endsAt ? `, ${left(live.endsAt)} left` : ''}</small>
                <b>${live.name}</b>
                <span>${rule(live)}</span>
            </span>
            <span class="at"><b>${at.big}</b><small>${at.small}</small></span>
        </button>`;
}

// The next one, while there's none on.
export function eventSoon(state) {
    const next = state.event?.live ? null : state.event?.next;
    if (!next) return '';

    return html`
        <button type="button" class="strip soon" data-key="soon-${next.name}" data-do="openUrl" data-url="${next.url ?? ''}">
            <span class="thumb">${next.art ? artUrl(next.art) : ''}</span><b>${next.name}</b><span>${rule(next)}</span><em>Starts in ${left(next.startsAt)}</em>
        </button>`;
}

export function eventPill(state, name) {
    if (!name) return '';
    const live = state.event?.live;
    const gap = live?.rank ? gapTo(live) : null;
    return pill(live?.rank ? `${shortName(live)}, #${live.rank}${gap ? `, ${number(gap)} to #${live.above.rank}` : ''}` : name, { dot: 'live' });
}

// What a game did for the event: shown only when it counted.
export function eventAfter(earned) {
    const live = earned?.event;
    if (!live?.counted) return '';
    const at = place(live);
    const bonus = live.ownBoard ? null : (earned.breakdown ?? []).find(l => l.label.startsWith(shortName(live)));

    return html`
        <section class="event-band flat ${live.theme ?? ""}" data-key="event-after">
            <span class="scene">${live.art ? artUrl(live.art) : ''}<i class="shade"></i></span>
            <span class="what"><b>${live.name}</b><span>${bonus ? `${signed(bonus.points)} of these points are its bonus.` : `${signed(earned.points ?? 0)} on its board.`}</span></span>
            <span class="at"><b>${at.big}</b><small>${at.small}</small></span>
        </section>`;
}

// The event's own page, next to the month's: what it is, and its board. `row` draws a player the way the month does.
export function eventBoard(state, tabs, row) {
    const live = state.event.live;
    const rows = live.rows ?? [];
    const mine = rows.some(r => r.you) ? [] : live.around ?? [];
    const at = place(live);

    return html`
        <div class="view race event">
            <section class="big">
                <div class="scene" data-key="event-art-${live.name}">${live.art ? artUrl(live.art) : ''}<div class="shade"></div></div>
                ${weather(live)}
                <div class="outcome">
                    <p class="pills">${live.endsAt ? pill(`${left(live.endsAt)} left`, { dot: 'live' }) : ''}${(live.rules ?? []).slice(0, 4).map(r => pill(r))}</p>
                    <h1>${live.name}</h1>
                    <p class="lead">${live.description}</p>
                    <div class="facts">
                        <p><b>${at.big}</b><small>${at.small}</small></p>
                        <p><b>${number(live.points)}</b><small>points in ${plural(live.games, 'game')}</small></p>
                        <p><b>${number(live.players)}</b><small>on the board</small></p>
                        ${live.firstXp ? html`<p><b>${number(live.firstXp)} XP</b><small>${live.firstTitle ? `and "${live.firstTitle}" for first` : 'for first'}</small></p>` : ''}
                    </div>
                </div>
            </section>
            <header class="heading"><h1>The board.</h1>${tabs}</header>
            ${rows.length ? html`
                <div class="racers">${rows.map((r, i) => row(r, i, rows[0].points))}</div>
                ${mine.length ? html`<h2 class="gapped">And you <span>of ${number(live.players)}.</span></h2><div class="racers">${mine.map((r, i) => row(r, i + 1, rows[0].points))}</div>` : ''}` : html`
                <div class="empty">${solid('trophy')}<h2>Nobody is on it yet</h2><p>The first game that counts takes first place.</p></div>`}
            ${live.joined ? out(live.url, 'The event on ARAM Tracker', 'button') : html`<button type="button" class="button primary" data-do="openUrl" data-url="${live.url ?? ''}">Join on ARAM Tracker${icon('arrow-top-right-on-square')}</button>`}
        </div>`;
}
