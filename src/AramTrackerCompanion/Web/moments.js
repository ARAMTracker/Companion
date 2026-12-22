// What the window shows while something is going on: champion select, a game, and what the game came to.
import { html } from './dom.js';
import { eventAfter, eventPill } from './events.js';
import { icon, solid } from './icons.js';
import { ago, art, augmentIcon, bar, buildOf, chosenStyle, clock, coin, copyLabel, count, face, isMultikill, item, kda, logo, momentIcon, momentLabel, nameOf, rivalsOf, number, out, percent, pill, plural, portrait, rating, ring, signed, standouts, styleTabs, thousands, track } from './parts.js';
import { placesOf } from './shop.js';

// The game before this one, whose score often comes while the next champion select is already going on.
export function lastGame(state) {
    const { last } = state;
    if (!last || !['reading', 'sending', 'counting', 'counted'].includes(last.status)) return '';

    const { game, earned } = last;
    const race = earned?.counted ? earned.race : null;

    return html`
        <button type="button" class="strip last" data-key="last" data-do="openGame" data-match="${game.matchId}">
            ${face(game.champion)}
            <span>Last game, ${game.win ? 'won' : 'lost'}</span>
            ${earned?.counted ? html`<b>${count(earned.points ?? 0, { sign: true, from: 0 })} points</b>` : html`<b class="quiet">Being counted <i class="waiting"></i></b>`}
            <em>${race ? (race.after.rank < race.before.rank ? `#${race.before.rank} to #${race.after.rank}` : `#${race.after.rank}`) : ''}</em>
        </button>`;
}

// ---- Champion select. All of it fits one screen: what to do, what there is to choose from, the team, and the build.

const reasons = (candidate, most = 3) => html`
    <ul class="reasons">${candidate.reasons.slice(0, most).map(r => html`<li class="${r.tone > 0 ? 'good' : r.tone < 0 ? 'bad' : ''}">${r.text}</li>`)}</ul>`;

// The points a champion should give on this team. Without ARAM Tracker's numbers there are none, only an order.
const worth = (candidate, pick) => (pick.inPoints ? Math.round(candidate.score) : null);

const where = candidate => (candidate.source === 'current' ? 'You have' : candidate.source === 'offer' ? 'Offered to you' : candidate.source === 'bench' ? (candidate.available ? 'On the bench' : 'Not yours to take') : candidate.available ? `Trade with ${candidate.owner ?? 'a teammate'}` : `${candidate.owner ?? 'A teammate'} has it`);

export function timeLeft(pick) {
    return pick.endsAt > 0 ? Math.max(0, (pick.endsAt - Date.now()) / 1000) : null;
}

const timer = pick => {
    const time = timeLeft(pick);
    return html`<div class="timer${time !== null && time < 10 ? ' soon' : ''}" data-timer><b>${time === null ? '' : Math.ceil(time)}</b></div>`;
};

// The one to hold up against the champion the player has: the one they picked, the advised one, or the next best.
export function rivalOf(pick, focus) {
    const others = pick.candidates.filter(c => c.source !== 'current');
    return others.find(c => c.champion.id === focus) ?? others.find(c => c.best) ?? others.filter(c => c.available)[0] ?? others[0] ?? null;
}

// The better of the two gets more of the picture: the slanted line moves towards the one to leave.
function cutAt(mine, other) {
    const gain = other.score - mine.score;
    return 50 - Math.max(-1, Math.min(1, gain / 14)) * 10;
}

function side(candidate, pick, name) {
    const points = worth(candidate, pick);

    return html`
        <div class="side ${name}">
            <p class="where">${where(candidate)}</p>
            <h2>${candidate.champion.name}</h2>
            <p class="worth">${points !== null ? html`<b>${count(points)}</b> points on this team` : candidate.winRate !== null ? html`<b>${candidate.winRate}%</b> won in ${pick.modeLabel}` : ''}</p>
            ${reasons(candidate, name === 'mine' ? 2 : 3)}
        </div>`;
}

// What stands out, said as what's there and how it compares. Never what to do: the player decides (Riot's rules for
// apps allow highlighting a choice, not making it).
function verdict(pick) {
    const { advice } = pick;
    return advice.kind !== 'waiting' && advice.headline ? html`<h1>${advice.headline}.</h1><p>${advice.detail}</p>` : html`<h1>Champion select.</h1><p>${advice.detail}</p>`;
}

// Yours first (or what the game offers you to pick from), then the bench and what teammates have, each best first.
const inOrder = pick => [...pick.candidates.filter(c => c.source === 'current'), ...pick.candidates.filter(c => c.source === 'offer'), ...pick.candidates.filter(c => c.source === 'bench'), ...pick.candidates.filter(c => c.source === 'teammate')];

const PLACES = { current: 'Yours', offer: 'Offered', bench: 'Bench', teammate: 'Trade' };

function choice(candidate, mine, pick, ui, draw) {
    const points = worth(candidate, pick);
    const gain = mine ? candidate.score - mine.score : 0;
    const tone = candidate.source === 'current' ? '' : gain >= 3 ? 'good' : gain <= -3 ? 'bad' : '';

    return html`
        <button type="button" class="choice${candidate.best ? ' best' : ''}${candidate.source === 'current' ? ' current' : ''}${ui.compare === candidate.champion.id ? ' open' : ''}${candidate.available ? '' : ' off'}"
                data-key="choice-${candidate.champion.id}" data-do="compare" data-id="${candidate.champion.id}" title="${candidate.champion.name}. ${where(candidate)}">
            ${draw(candidate.champion)}
            <b class="${tone}">${points ?? (candidate.winRate ? `${Math.round(candidate.winRate)}%` : '–')}</b>
            <span>${candidate.champion.name}</span>
            <small>${PLACES[candidate.source]}</small>
        </button>`;
}

// What each of the five brings, so an all magic team shows at a glance.
const KINDS = { front: 'Front', magic: 'Magic', physical: 'Physical', mixed: 'Mixed' };

function crew(pick, { records = false } = {}) {
    const { shape } = pick;
    const summary = [shape.frontline ? `${shape.frontline} in front` : null, shape.magic ? `${shape.magic} magic` : null, shape.physical ? `${shape.physical} physical` : null].filter(Boolean).join(', ');

    return html`
        <section class="crew">
            <header><h3>Your team</h3><p>${shape.notes.length ? shape.notes.map(n => pill(n, { dot: 'bad', name: 'small' })) : html`<span class="quiet">${summary}</span>`}</p></header>
            <div>
                ${pick.team.map(m => {
                    const s = m.scout;
                    const record = !records || m.isMe ? null : s?.togetherGames ? `${s.togetherWins} of ${s.togetherGames} with you` : s?.rank ? `#${s.rank} this month` : s?.games ? `${percent(s.winRate)} won` : null;
                    return html`
                        <span class="one ${m.kind ?? 'none'}${m.isMe ? ' you' : ''}" data-key="one-${m.cellId}" title="${m.isMe ? 'You' : m.name ?? 'Teammate'}, ${m.champion?.name ?? 'picking'}">
                            ${face(m.champion)}
                            <small class="kind">${KINDS[m.kind] ?? '–'}</small>
                            ${records ? html`<b>${m.isMe ? 'You' : m.name ?? 'Teammate'}</b><small>${record ?? m.champion?.name ?? 'Picking'}</small>` : ''}
                        </span>`;
                })}
            </div>
        </section>`;
}

export function build(guide, advisedStyle, picked, { owned = null, next = false, named = false } = {}) {
    if (!guide) return html`<p class="quiet">No build yet. It comes from ARAM Tracker once enough games are in.</p>`;

    const style = chosenStyle(guide, advisedStyle, picked);
    const best = buildOf(guide, style);
    if (best?.places) return guided(guide, style, best, advisedStyle, { owned, next, named });

    const items = best?.items ?? [];
    const upcoming = owned ? items.findIndex(i => !owned.includes(i.id)) : -1;

    return html`
        ${styleTabs(guide, style)}
        ${advisedStyle && style?.key === advisedStyle.key ? html`<p class="note">${advisedStyle.reason}</p>` : ''}
        <div class="path${next ? ' wide' : ''}${named ? ' named' : ''}">
            ${items.map((one, i) => html`
                <span class="stage${owned?.includes(one.id) ? ' owned' : ''}${next && i === upcoming ? ' next' : ''}" title="${one.name}">
                    ${item(one.id, one.name)}
                    ${owned?.includes(one.id) ? html`<i class="tick">${icon('check')}</i>` : ''}
                    ${next || named ? html`<em>${next && i === upcoming ? html`<small>Next</small>` : ''}${one.name}</em>` : ''}
                </span>`)}
        </div>
        ${best ? html`<p class="quiet">${style ? `Most played ${style.label} build` : 'Most played build'}${best.winRate ? html`, won <b>${best.winRate}%</b>` : ''} in ${plural(best.games, 'game')}</p>` : html`<p class="quiet">No build has been played enough yet.</p>`}`;
}

// The build guide: the core, the three items finished first most often, then the places after it. Under each place, in
// small, what players finish there instead. In game a place is done with any of its items, which then shows in it, so
// building an alternative doesn't leave the place waiting. An item the player has fills one place: its own first, then
// one it's an alternative at. Never a pick: these are how players build, with their shares.
function guided(guide, style, best, advisedStyle, { owned, next, named }) {
    const { shown, next: upcoming } = placesOf(best.places, owned);
    // A label over each run of the same kind: Core, Boots, Core, Then when the boots come between the core's items.
    const runs = [];
    shown.forEach((s, i) => (runs.length && runs.at(-1).kind === s.kind ? runs.at(-1).n++ : runs.push({ kind: s.kind, at: i, n: 1 })));
    const label = run => html`<small class="part" style="--span:${run.n}">${GUIDE_KINDS[run.kind]}</small>`;
    const stage = (s, i) => html`
        <span class="stage ${s.kind}${s.done ? ' owned' : ''}${next && i === upcoming ? ' next' : ''}" title="${s.one.name ?? ''}${s.one.share ? `, ${percent(s.one.share)}` : ''}">
            ${item(s.one.id, s.one.name ?? '')}
            ${s.done ? html`<i class="tick">${icon('check')}</i>` : ''}
            ${next || named ? html`<em>${next && i === upcoming ? html`<small>Next</small>` : ''}${s.one.name ?? GUIDE_KINDS[s.kind]}</em>` : ''}
            ${s.others.length ? html`<span class="alts" title="Or ${s.others.map(o => `${o.name} (${percent(o.share)})`).join(', ')}">${s.others.map(o => item(o.id, o.name))}</span>` : ''}
        </span>`;
    const patches = (guide.patchNames?.length ?? 0) > 1 ? ` From patches ${[...guide.patchNames].reverse().join(' and ')}.` : '';
    const start = i => runs.find(r => r.at === i);

    return html`
        ${styleTabs(guide, style)}
        ${advisedStyle && style?.key === advisedStyle.key ? html`<p class="note">${advisedStyle.reason}</p>` : ''}
        <div class="path guide${next ? ' wide' : ''}${named ? ' named' : ''}">
            ${named ? html`${runs.map(label)}${shown.map(stage)}` : shown.map((s, i) => html`${start(i) ? label(start(i)) : ''}${stage(s, i)}`)}
        </div>
        <p class="quiet">Core in ${percent(best.core?.share ?? 0)} of ${style?.label ?? ''} builds, ${plural(best.core?.games ?? 0, 'game')}${best.core?.winRate ? html`, won <b>${best.core.winRate}%</b>` : ''}.${patches}</p>`;
}

const GUIDE_KINDS = { core: 'Core', boots: 'Boots', then: 'Then' };

// Runes and spells are set here, before the game, so they stand next to the items. And the boots players finish most,
// with the others they finish.
const setup = (guide, style) => {
    const spells = guide?.spells?.[0]?.spells ?? [];
    const runes = guide?.runes?.[0];
    const page = style?.runes;
    // Boots in the build already stand in it.
    const boots = (style?.places ?? []).some(p => p.kind === 'boots') ? [] : guide?.boots ?? [];
    const part = (x, round = false) => (x?.icon ? html`<span class="${round ? 'round-icon' : ''}" title="${x.name}"><img src="${x.icon}" alt="${x.name}"></span>` : '');
    if (!page && !runes?.keystone && spells.length === 0 && boots.length === 0) return '';

    // The style's usual whole page when the website has it, the champion's keystone otherwise.
    const runePart = page?.perks?.length
        ? html`<p class="page" title="${[...page.perks, ...(page.subPerks ?? []), ...(page.shards ?? [])].map(r => r.name).join(', ')}">${part(page.perks[0], true)}<span class="small-runes">${[...page.perks.slice(1), ...(page.subPerks ?? [])].map(r => part(r, true))}</span><span><b>${page.perks[0].name}</b><small>with ${page.sub?.name ?? 'a second tree'}, ${percent(page.share)}</small></span></p>`
        : runes?.keystone ? html`<p>${part(runes.keystone, true)}${part(runes.secondary, true)}<span><b>${runes.keystone.name}</b><small>${runes.secondary?.name ? `with ${runes.secondary.name}` : 'Runes'}</small></span></p>` : '';

    return html`
        <div class="setup">
            ${runePart}
            ${spells.length ? html`<p>${spells.map(s => part(s))}<span><b>${spells.map(s => s.name).join(' and ')}</b><small>Spells</small></span></p>` : ''}
            ${boots.length ? html`<p class="boots" title="${boots.map(b => `${b.name}, ${percent(b.share)} of games`).join('. ')}">${item(boots[0].id, boots[0].name)}<span><b>${boots[0].name}</b><small>${boots.length > 1 ? `Boots, or ${boots.slice(1).map(b => b.name).join(' or ')}` : 'Boots'}</small></span></p>` : ''}
        </div>`;
};

// ---- Skill order, as the website counts it for this way of building: the abilities in the order players max them,
// and the ability they take at each level. Like the build, it's how players level, never a pick.

const ability = (guide, letter) => {
    const known = guide?.abilities?.[letter];
    return html`<span class="ability" title="${known ? `${letter}: ${known.name}` : letter}">${known?.icon ? html`<img src="${known.icon}" alt="">` : ''}<i>${letter}</i></span>`;
};

// What the style's players buy at the start most often, as the website counts it from the games' timelines.
const startLine = (style, { early = false } = {}) => {
    const start = style?.start;
    if (!start?.items?.length) return '';
    const names = start.items.map(i => (i.count > 1 ? `${i.count} ${i.name.endsWith('s') ? i.name : `${i.name}s`}` : i.name));

    return html`
        <p class="start-line${early ? ' early' : ''}" title="${start.items.map(i => `${i.count} × ${i.name}`).join(', ')}">
            <span class="bought">${start.items.map(i => html`<span class="start-item">${item(i.id, i.name)}${i.count > 1 ? html`<i>${i.count}</i>` : ''}</span>`)}</span>
            <span><b>${names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names.at(-1)}` : names[0]}</b><small>Start, ${percent(start.share)}</small></span>
        </p>`;
};

const skillOrder = (guide, style) => {
    const skills = style?.skills;
    if (!skills?.order?.length) return '';

    return html`
        <p class="skill-order" title="${skills.path?.length ? `Level by level: ${skills.path.join(' ')}` : ''}">
            <span class="maxing">${skills.order.map((letter, i) => html`${i ? html`<i class="then">${icon('chevron-right')}</i>` : ''}${ability(guide, letter)}`)}</span>
            <span><b>Max ${skills.order.join(', then ')}</b><small>Skills, ${percent(skills.share)}</small></span>
        </p>`;
};

const RARITIES = [['prismatic', 'Prismatic'], ['gold', 'Gold'], ['silver', 'Silver']];

export function augments(guide, most = 5) {
    const list = guide?.augments ?? [];
    if (!list.length) return '';

    // The ones this champion's players take most first, then the better rated. No win rates: Riot doesn't allow them
    // for augments, so each has its rating from the website.
    const order = (a, b) => b.games - a.games || (b.rating ?? 0) - (a.rating ?? 0);

    return html`
        <div class="rarities">
            ${RARITIES.map(([key, label]) => {
                const of = list.filter(a => a.rarity === key).sort(order).slice(0, most);
                return of.length ? html`
                    <div class="rarity ${key}">
                        <h4>${label}</h4>
                        ${of.map(a => html`
                            <div class="offer" title="${a.text ?? ''}">
                                ${augmentIcon(a)}
                                <p><b>${a.name}</b><small>${a.rating ? html`${rating(a.rating)}<i class="of"> taken in ${plural(a.games, 'game')}</i>` : `Taken in ${plural(a.games, 'game')}`}</small></p>
                            </div>`)}
                    </div>` : '';
            })}
        </div>`;
}

// The other builds of the same kind, for a mode without augments to fill the space with. A build guide has its
// alternatives at each place instead.
function others(guide, style) {
    if (style?.places) return '';
    const rest = (style?.builds ?? guide?.builds ?? []).slice(1, 4);
    return !rest.length ? '' : html`
        <div class="rest${guide?.augments?.length ? ' spare' : ''}">
            <h4>Also played</h4>
            ${rest.map(b => html`<p>${(b.items ?? []).map(i => item(i.id, i.name))}<small>${b.winRate ? `${b.winRate}% won` : plural(b.games, 'game')}</small></p>`)}
        </div>`;
}

// The player's own latest games on the champion shown, however long ago: what they finished with and how it went,
// next to the build above it. A slim strip, one line a game.
function history(pick, most) {
    const past = pick.history;
    if (!past?.loaded) return '';

    if (!past.recent.length) {
        return past.games ? '' : html`<p class="history first" data-key="history-${past.champion.id}">${solid('sparkles')}<span>Your first ${past.champion.name} game in ${pick.modeLabel}.</span></p>`;
    }

    const shown = past.recent.slice(0, most);

    return html`
        <section class="history" data-key="history-${past.champion.id}">
            <h4>${shown.length === 1 ? 'Last time' : 'Your last games'} on ${past.champion.name}${past.games > shown.length ? html`<small>${past.wins} of ${past.games} won</small>` : ''}</h4>
            ${shown.map(g => html`
                <div class="then" title="${g.win ? 'Won' : 'Lost'} ${ago(g.at)}: ${g.kills} / ${g.deaths} / ${g.assists}${g.points === null ? '' : `, ${signed(g.points)} points`}">
                    <span class="when"><i class="dot ${g.win ? 'good' : 'bad'}"></i><b>${g.win ? 'Won' : 'Lost'}</b><small>${ago(g.at)}</small></span>
                    <span class="line">${g.kills} / ${g.deaths} / ${g.assists}</span>
                    <span class="bag">${g.items.slice(0, 6).map(id => item(id))}${g.augments.slice(0, 4).map(a => augmentIcon(a))}</span>
                    <b class="end">${g.points === null ? '' : signed(g.points)}</b>
                </div>`)}
        </section>`;
}

function loadout(pick, ui, most) {
    const shown = pick.shown ?? pick.me;
    const own = !pick.me || shown?.id === pick.me.id;
    const style = chosenStyle(pick.guide, pick.style, ui.style);

    return html`
        <section class="loadout" data-key="loadout">
            <header>
                ${face(shown)}
                <h3>${shown?.name ?? 'Build'}<small>${own ? 'Your build' : 'If you get it'}</small></h3>
                ${own ? out(pick.guide?.url, 'Full guide') : html`<button type="button" class="link" data-do="compare" data-id="${shown.id}">${icon('arrow-left')}Yours</button>`}
            </header>
            ${build(pick.guide, pick.style, ui.style, { named: true })}
            ${history(pick, most >= 5 ? 3 : 2)}
            ${setup(pick.guide, style)}
            ${startLine(style)}
            ${skillOrder(pick.guide, style)}
            ${augments(pick.guide, most)}
            ${others(pick.guide, style)}
        </section>`;
}

const moves = pick => (pick.moves.length || pick.eventName ? html`
    <p class="moves"><span>${pick.me?.name ?? 'This pick'} counts for</span>${pick.eventName ? pill(pick.eventName, { dot: 'live', name: 'small' }) : ''}${pick.moves.map(m => pill(m, { name: 'small' }))}</p>` : '');

export function pickView(state, ui) {
    const pick = { ...state.pick, modeLabel: state.mode.label };
    const mine = pick.candidates.find(c => c.source === 'current');

    if (!mine) {
        return html`
            <div class="view pick unpicked">
                <div class="scene">${state.now?.player?.championId ? art(ui.championById(state.now.player.championId)) : ''}<div class="shade"></div></div>
                <div class="verdict"><h1>Champion select.</h1><p>Suggestions start once the game hands you a champion.</p></div>
                ${timer(pick)}
            </div>`;
    }

    const other = rivalOf(pick, ui.compare);
    const cut = other ? cutAt(mine, other) : 100;
    const all = inOrder(pick);

    return html`
        <div class="view pick${other ? '' : ' alone'}">
            <div class="decide">
                <section class="versus" style="--cut:${cut}%">
                    <div class="half mine" data-key="half-${mine.champion.id}">${art(mine.champion, pick.mySkin)}<div class="shade"></div></div>
                    ${other ? html`<i class="slash"></i><div class="half other" data-key="half-other-${other.champion.id}">${art(other.champion)}<div class="shade"></div></div>` : ''}
                    <div class="verdict advice-${pick.advice.kind}${other?.best ? ' there' : ''}">${verdict(pick)}</div>
                    ${timer(pick)}
                    <div class="sides">
                        ${side(mine, pick, 'mine')}
                        ${other ? side(other, pick, 'other') : html`<div class="side other"><p class="where">Nothing on the bench yet</p>${pick.rerolls ? html`<p class="worth">You have ${plural(pick.rerolls, 'reroll')}</p>` : ''}</div>`}
                    </div>
                </section>
                <section class="choices" style="--n:${Math.max(8, all.length > 11 ? Math.ceil(all.length / 2) : all.length)}">${all.map(c => choice(c, mine, pick, ui, portrait))}</section>
                ${crew(pick, { records: true })}
            </div>
            <aside class="prepare">
                ${lastGame(state)}
                ${loadout(pick, ui, 5)}
                ${moves(pick)}
            </aside>
        </div>`;
}

// Beside the client there's room for one column. A champion that's pressed takes the top, with its build under it.
export function pickPanel(state, ui) {
    const pick = { ...state.pick, modeLabel: state.mode.label };
    const mine = pick.candidates.find(c => c.source === 'current');
    const open = pick.candidates.find(c => c.champion.id === ui.compare && c.source !== 'current');
    const shown = open ?? pick.candidates.find(c => c.best) ?? mine;

    return html`
        <div class="view panel">
            <section class="answer advice-${pick.advice.kind}">
                ${shown ? html`<div class="scene" data-key="answer-${shown.champion.id}">${art(shown.champion, shown.source === 'current' ? pick.mySkin : 0)}</div>` : ''}
                <div class="shade"></div>
                ${timer(pick)}
                <div class="verdict">${open ? html`<h1>${open.champion.name}.</h1>${reasons(open, 2)}${open.reasons.length === 0 ? html`<p>${where(open)}</p>` : ''}` : verdict(pick)}</div>
            </section>
            ${lastGame(state)}
            <section class="choices">${inOrder(pick).map(c => choice(c, mine, pick, ui, face))}</section>
            ${crew(pick)}
            ${loadout(pick, ui, 3)}
            ${moves(pick)}
        </div>`;
}

// ---- What a game came to. It plays once, a step at a time; `step` is how far it has come.

const WAITING = {
    reading: 'Reading the game from the League client.',
    sending: 'Sending it to ARAM Tracker.',
    counting: 'ARAM Tracker is counting it. Usually under a minute.',
    riot: 'ARAM Tracker gets this one from Riot. It shows on your profile soon.',
    otherAccount: 'This League account isn\'t on your ARAM Tracker profile. The game is kept here until it is.',
    notLinked: 'Kept here. It\'s sent when you connect your ARAM Tracker account, and you see what it scored.',
    paused: 'Sending games is off, so this one isn\'t counted.',
    untracked: 'ARAM Tracker doesn\'t count this mode.',
    remake: 'A remake: nothing in it counts, for anyone.',
};

function waterfall(earned) {
    const lines = [...(earned.breakdown ?? [])];
    const rest = Math.round((earned.points ?? 0) - lines.reduce((sum, l) => sum + l.points, 0));
    if (rest !== 0) lines.push({ label: 'Everything else', points: rest });

    // Gains first, then what was lost, so the bars climb to the top and step down to the total.
    lines.sort((a, b) => b.points - a.points);

    let sum = 0;
    const spans = lines.map(l => {
        const from = sum;
        sum += l.points;
        return { ...l, low: Math.min(from, sum), high: Math.max(from, sum) };
    });
    const low = Math.min(0, ...spans.map(s => s.low));
    const high = Math.max(1, ...spans.map(s => s.high));
    const x = value => ((value - low) / (high - low)) * 100;

    return html`
        <div class="waterfall">
            ${spans.map((s, i) => html`
                <div class="fall ${s.points < 0 ? 'minus' : 'plus'}" style="--i:${i}">
                    <span>${s.label}</span>
                    <i><b style="left:${x(s.low).toFixed(2)}%;width:${Math.max(0.6, x(s.high) - x(s.low)).toFixed(2)}%"></b></i>
                    <em>${signed(s.points)}</em>
                </div>`)}
        </div>`;
}

const COMPARED = { damage: 'Damage', kills: 'Kills', deaths: 'Deaths', assists: 'Assists', gold: 'Gold' };

function compared(earned, champion) {
    const { compare } = earned;
    if (!compare?.lines?.length) return '';

    return html`
        <section class="card compare">
            <header><h3>Next to your usual</h3><p class="quiet">${plural(compare.games, 'earlier game')} on ${champion.name}</p></header>
            ${compare.lines.map(l => {
                const most = Math.max(l.value, l.usual, 1);
                return html`
                    <div class="against">
                        <span>${COMPARED[l.key] ?? l.key}</span>
                        <i><b class="${l.better === true ? 'good' : l.better === false ? 'bad' : ''}" style="width:${((l.value / most) * 100).toFixed(1)}%"></b><u style="left:${((l.usual / most) * 100).toFixed(1)}%"></u></i>
                        <em>${thousands(l.value)}<small>${thousands(l.usual)}</small></em>
                        ${compare.records?.includes(l.key) ? pill('Record', { name: 'small' }) : ''}
                    </div>`;
            })}
        </section>`;
}

// The game's best at each, one mark a player: on the art, so the ten read at a glance. The numbers are on the website.
const MARKS = [
    ['damage', 'fire', 'Most damage'],
    ['kills', 'bolt', 'Most kills'],
    ['damageTaken', 'shield-check', 'Tankiest'],
    ['healing', 'heart', 'Most healing'],
];

const STATS = [['damage', 'fire', 'damage'], ['damageTaken', 'shield-check', 'taken'], ['healing', 'heart', 'healing']];

function marks(players) {
    const given = new Map();

    for (const [key, sign, text] of MARKS) {
        const best = players.reduce((top, p) => (p[key] > (top?.[key] ?? 0) ? p : top), null);
        if (best && !given.has(best)) given.set(best, { sign, text });
    }

    return given;
}

function ten(result) {
    if (!result.players.length) return '';
    const most = Object.fromEntries(STATS.map(([key]) => [key, Math.max(...result.players.map(p => p[key] ?? 0), 1)]));
    const marked = marks(result.players);
    const sides = [...new Set(result.players.map(p => p.teamId))].sort((a, b) => (b === result.me?.teamId) - (a === result.me?.teamId));

    return html`
        <section class="lineup">
            ${sides.map(teamId => {
                const of = result.players.filter(p => p.teamId === teamId);
                return html`
                    <div class="five${of[0].win ? '' : ' lost'}">
                        <h4><i class="dot ${teamId === 100 ? 'blue' : 'red'}"></i>${teamId === result.me?.teamId ? 'Your team' : 'Their team'}<span>${of[0].win ? 'Won' : 'Lost'}</span></h4>
                        <div>${of.sort((a, b) => b.damage - a.damage).map(p => {
                            const mark = marked.get(p);
                            return html`
                                <span class="player${p.isMe ? ' you' : ''}" title="${STATS.map(([key, , word]) => `${thousands(p[key] ?? 0)} ${word}`).join(', ')}">
                                    ${portrait(p.champion)}
                                    ${mark ? html`<em class="mark" title="${mark.text}">${solid(mark.sign)}${mark.text}</em>` : ''}
                                    <span>
                                        <b>${p.isMe ? 'You' : p.name ?? p.champion.name}</b>
                                        <small class="kda">${p.kills} / ${p.deaths} / ${p.assists}</small>
                                        <span class="stats">${STATS.map(([key, sign]) => html`<span>${solid(sign)}${bar((p[key] ?? 0) / most[key])}</span>`)}</span>
                                    </span>
                                </span>`;
                        })}</div>
                    </div>`;
            })}
            ${result.game.url ? html`<p class="more">Everyone's points, builds and the full scoreboard are on ARAM Tracker. ${out(result.game.url, 'Whole match')}</p>` : ''}
        </section>`;
}

// What it earned, one card each, in one row: quests and missions share a card when there are many.
const CARDS = 4;

function prizes(earned, result) {
    const sets = [...new Set((earned.missions ?? []).filter(m => m.setFinished).map(m => m.set))];
    const big = [
        ...(earned.achievements ?? []).map(a => ({ key: `a-${a.name}`, coin: a.coin ?? { tone: 'gold', icon: 'star' }, title: a.name, text: a.description, tag: a.level })),
        ...sets.map(set => ({ key: `s-${set}`, icon: 'map', title: set, text: 'The whole set is done', tag: 'Missions' })),
    ];
    if (earned.firstWinWithChampion) big.unshift({ key: 'first', icon: 'squares-2x2', title: 'First win', text: 'A new champion in your collection', tag: 'Collection' });

    // Augments taken for the first time, as one card however many.
    const firsts = result?.augments?.filter(a => a.new) ?? [];
    const collection = result?.collection;
    if (firsts.length && collection) {
        big.push({ key: 'augments', icon: 'squares-plus', title: firsts.length === 1 ? `${firsts[0].name} is new` : `${firsts.length} new augments`, text: `${number(collection.taken)} of ${number(collection.total)} in your collection`, tag: 'Augments' });
    }

    const small = [
        ...(earned.missions ?? []).filter(m => !m.setFinished).map(m => ({ key: `m-${m.name}`, icon: 'map', title: m.name, text: m.set, tag: 'Mission' })),
        ...(earned.quests ?? []).map(q => ({ key: `q-${q.name}`, icon: 'check-circle', title: q.name, text: q.period === 'weekly' ? 'This week\'s quest' : 'Today\'s quest', tag: 'Quest' })),
    ];
    const kinds = [earned.quests?.length ? 'quests' : null, small.some(s => s.tag === 'Mission') ? 'missions' : null].filter(Boolean).join(' and ');

    return big.length + small.length > CARDS && small.length > 1
        ? [...big, { key: 'small', icon: 'check-circle', title: `${small.length} done`, text: small.map(s => s.title).join(', '), tag: kinds[0].toUpperCase() + kinds.slice(1) }]
        : [...big, ...small];
}

export function resultView(result, state, ui, { step = 4, page = false } = {}) {
    const { game, earned } = result;
    const counted = !!earned?.counted && result.status !== 'remake';
    const race = result.status === 'remake' ? null : earned?.race;
    const moved = race ? race.before.rank - race.after.rank : 0;
    const won = prizes(earned ?? {}, result);
    const at = counted ? step : 0;
    const moments = standouts(game.moments);
    const rivals = rivalsOf(game.moments);

    // Before the line moves, the player stands where they were, and everyone has the place they had then.
    const top = race?.rows?.[0]?.rank ?? 1;
    const rows = race?.rows?.map(r => (r.you && at < 2 ? { ...r, points: race.before.points } : r))
        .sort((a, b) => b.points - a.points || b.you - a.you)
        .map((r, i) => ({ ...r, rank: top + i }));

    return html`
        <div class="view result step-${at}${game.win ? ' won' : ' lost'}">
            <section class="big" data-picture>
                <div class="scene">${art(game.champion, page ? 0 : ui.mySkin)}<div class="shade"></div></div>
                <p class="signature">${logo()}<b>ARAM Tracker</b><span>${state.now?.player?.gameName ?? ''}${race ? `, #${race.after.rank} in ${state.now?.season?.name}` : ''}</span></p>
                ${page ? html`<button type="button" class="round back" data-do="back" aria-label="Back">${icon('arrow-left')}</button>` : ''}
                <div class="outcome">
                    <p class="pills">${pill(result.modeLabel)}${game.duration ? pill(clock(game.duration)) : ''}${game.multikill && !moments.some(isMultikill) ? pill(game.multikill) : ''}</p>
                    <h1>${result.pending ? 'Good game.' : game.remake ? 'Remake.' : game.win ? 'Victory.' : 'Defeat.'}<span>${game.champion.name}</span></h1>
                    <p class="line-up"><b>${game.kills} / ${game.deaths} / ${game.assists}</b>${game.damage ? html`<span>${thousands(game.damage)} damage</span>` : ''}<span>${kda(game)} KDA</span></p>
                    ${game.items.length ? html`<p class="items">${game.items.map(id => item(id))}</p>` : ''}
                    ${moments.length ? html`<p class="moments">${moments.map(m => html`<span class="moment ${m.kind}">${solid(momentIcon(m))}<b>${momentLabel(m)}</b><small>${clock(m.seconds)}</small></span>`)}</p>` : ''}
                    ${rivals.length ? html`<p class="foes">${rivals.map(r => html`<span class="foe ${r.kind}">${face({ alias: r.champion, name: r.name })}<span>${r.kind === 'nemesis' ? html`<b>${r.name}</b> got you ${r.size} times` : html`You got <b>${r.name}</b> ${r.size} times`}</span></span>`)}</p>` : ''}
                </div>
                <div class="score">
                    ${counted ? html`
                        <p class="total">${count(at >= 1 ? earned.points ?? 0 : 0, { sign: true, from: 0 })}<span>points</span></p>
                        ${waterfall(earned)}` : html`
                        ${['remake', 'untracked', 'notLinked'].includes(result.status) ? '' : html`<p class="total waits"><i></i><i></i><i></i></p>`}
                        <p class="lead">${result.status === 'counting' && result.mode === 'aram' ? 'ARAM Tracker is getting it from Riot. Usually a minute or two.' : WAITING[result.status] ?? WAITING.counting}</p>
                        ${result.status === 'notLinked' ? html`<button type="button" class="button" data-do="connect" ${state.app.connecting || state.app.pairingBusy ? html`disabled` : ''}>${state.app.connecting ? 'Confirm in the page that opened' : 'Connect'}${state.app.connecting ? '' : icon('arrow-top-right-on-square')}</button>` : ''}
                        ${result.status === 'otherAccount' && !state.app.demo ? html`<button type="button" class="button" data-do="linkAccount">Add it to your profile${icon('arrow-top-right-on-square')}</button>` : ''}`}
                </div>
            </section>

            ${race && rows ? html`
                <section class="card race-move">
                    <h2>${at >= 2 && moved > 0 ? html`#${race.before.rank} <span>to</span> #${race.after.rank}.` : html`#${at < 2 ? race.before.rank : race.after.rank} <span>in ${state.now?.season?.name ?? 'the month'}.</span>`}</h2>
                    <p class="quiet">${number(at < 2 ? race.before.points : race.after.points)} points${at >= 2 && moved > 0 ? `, past ${passed(race)}` : ''}</p>
                    ${track(rows, { moving: true })}
                </section>` : ''}

            ${eventAfter(earned)}

            ${counted ? html`
                <section class="prizes">
                    <div class="xp card">
                        ${ring(html`<b>${earned.level?.level}</b>`, at >= 3 ? earned.level.into / Math.max(1, earned.level.needed) : 0, 84)}
                        <p><b>${count(at >= 3 ? earned.xp : 0, { sign: true, from: 0 })} XP</b><small>${number(earned.level.needed - earned.level.into)} to level ${earned.level.level + 1}</small></p>
                    </div>
                    ${won.map((p, i) => html`
                        <div class="prize card" style="--i:${i}" data-key="prize-${p.key}">
                            ${p.coin ? coin(p.coin, 60) : html`<span class="coin plain" style="--size:60px">${ui.solid(p.icon)}</span>`}
                            <p><small class="dim">${p.tag}</small><b>${p.title}</b><small>${p.text}</small></p>
                        </div>`)}
                    ${(earned.near ?? []).slice(0, Math.max(0, CARDS - won.length)).map(n => html`
                        <div class="prize card close">
                            ${ring(coin(n.coin, 44), n.have / Math.max(1, n.need), 60)}
                            <p><small class="dim">So close</small><b>${n.name}</b><small>${n.gamesLeft ? `${plural(n.gamesLeft, 'more game')}` : `${number(n.have)} of ${number(n.need)}`}</small></p>
                        </div>`)}
                </section>` : ''}

            <div class="columns after">
                ${counted ? compared(earned, game.champion) : ''}
                ${result.augments.length ? html`
                    <section class="card">
                        <header><h3>Augments</h3>${result.collection ? html`<p class="quiet">${number(result.collection.taken)} of ${number(result.collection.total)} in your collection</p>` : ''}</header>
                        <div class="took">${result.augments.map(a => html`<div class="offer">${augmentIcon(a)}<p><b>${a.name}</b><small class="${a.rating ? '' : 'rare'}">${a.rating ? html`${rating(a.rating)}<i class="of"> rated ${a.rating} of 5</i>` : a.rarity ?? ''}</small></p>${a.new ? pill('First time', { name: 'small new' }) : ''}</div>`)}</div>
                    </section>` : ''}
                ${result.highlights.length ? html`<section class="card stood"><header><h3>What stood out</h3></header><ul>${result.highlights.map(h => html`<li>${h}</li>`)}</ul></section>` : ''}
            </div>
            ${ten(result)}

            <footer class="actions">
                ${page ? '' : html`<button type="button" class="button primary" data-do="continue">Continue</button>`}
                ${counted ? html`<button type="button" class="button" data-do="copyPicture">${icon('clipboard-document')}${copyLabel(ui.copied)}</button>` : ''}
                ${counted ? html`<button type="button" class="button" data-do="replay">${icon('play')}Play again</button>` : ''}
                ${out(game.url, 'Whole match', 'button')}
            </footer>
        </div>`;
}

function passed(race) {
    const names = race.rows.filter(r => !r.you && r.points < race.after.points && r.points >= race.before.points).map(r => nameOf(r.name));
    return names.length > 2 ? `${names[0]} and ${names.length - 1} more` : names.join(' and ') || 'the next one';
}

