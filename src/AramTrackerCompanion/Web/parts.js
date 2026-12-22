// The pieces every view is made of: art, faces, coins, the race as a line, and numbers in the site's words.
import { html, raw } from './dom.js';
import { icon, solid } from './icons.js';

const CDN = 'https://ddragon.leagueoflegends.com/cdn';
let version = null;

export const useVersion = value => { version = value; };

// ---- Numbers and words

export const number = value => Math.round(value ?? 0).toLocaleString('en-US');
export const signed = value => `${value < 0 ? '−' : '+'}${number(Math.abs(value))}`;
export const thousands = value => (value >= 10_000 ? `${(value / 1000).toFixed(value >= 100_000 ? 0 : 1)}k` : number(value));
export const percent = value => `${Math.round(value)}%`;
export const plural = (count, one, many = `${one}s`) => `${number(count)} ${count === 1 ? one : many}`;

// The Copy picture button after a try: copied, or not, and then back to itself.
export const copyLabel = copied => (copied === 'yes' ? 'Copied' : copied === 'no' ? 'Couldn\'t copy. Try again' : 'Copy picture');

// Keys as the app keeps them ("Ctrl+Shift+Space"), written for reading.
export const keysText = keys => (keys ?? '').split('+').join(' + ');
export const clock = seconds => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;
export const nameOf = riotId => (riotId ?? '').split('#')[0];
export const kda = game => ((game.kills + game.assists) / Math.max(1, game.deaths)).toFixed(1);
export const timeOfDay = at => new Date(at).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });

// ---- A game's highlights, which the app keeps from the games it watched. Never shown while one is played.

const MOMENTS = {
    penta: ['Pentakill', 100, 'fire'],
    quadra: ['Quadra kill', 80, 'fire'],
    triple: ['Triple kill', 50, 'fire'],
    firstBlood: ['First blood', 30, 'bolt'],
    ace: ['Finished the ace', 20, 'trophy'],
};

export const momentLabel = m => (m.kind === 'spree' ? `${m.size} kills without dying` : MOMENTS[m.kind]?.[0] ?? m.kind);
export const momentWeight = m => (m.kind === 'spree' ? 10 + m.size * 6 : MOMENTS[m.kind]?.[1] ?? 0);
export const momentIcon = m => (m.kind === 'spree' ? 'arrow-trending-up' : MOMENTS[m.kind]?.[2] ?? 'star');
export const isMultikill = m => ['penta', 'quadra', 'triple'].includes(m.kind);

// The game's rivals: the enemy champion that got the player most, and the one they got most.
const RIVALS = ['nemesis', 'victim'];
export const rivalsOf = moments => (moments ?? []).filter(m => RIVALS.includes(m.kind)).sort((a, b) => RIVALS.indexOf(a.kind) - RIVALS.indexOf(b.kind));

// The few that stand out most, in the order they happened.
export const standouts = (moments, most = 3) => [...(moments ?? [])].filter(m => !RIVALS.includes(m.kind)).sort((a, b) => momentWeight(b) - momentWeight(a)).slice(0, most).sort((a, b) => a.seconds - b.seconds);

export function ago(at) {
    const minutes = Math.max(0, (Date.now() - new Date(at).getTime()) / 60_000);
    if (minutes < 1) return 'just now';
    if (minutes < 60) return `${Math.floor(minutes)} min ago`;
    if (minutes < 60 * 24) return `${Math.floor(minutes / 60)}h ago`;
    const days = Math.floor(minutes / 60 / 24);
    return days === 1 ? 'yesterday' : days < 14 ? `${days} days ago` : new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
}

export function left(at) {
    const hours = Math.max(0, (new Date(at).getTime() - Date.now()) / 3_600_000);
    return hours >= 48 ? `${Math.floor(hours / 24)} days` : hours >= 1 ? `${Math.floor(hours)} hours` : `${Math.max(1, Math.round(hours * 60))} minutes`;
}

export const dayName = at => {
    const day = new Date(at);
    const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(at).setHours(0, 0, 0, 0)) / 86_400_000);
    return days === 0 ? 'Today' : days === 1 ? 'Yesterday' : days < 7 ? day.toLocaleDateString('en-GB', { weekday: 'long' }) : day.toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' });
};

// What the evening going on is called.
export const tonight = () => (new Date().getHours() >= 17 || new Date().getHours() < 5 ? 'Tonight' : 'Today');

// Games newest first, split where there was a long break. Each evening is oldest first.
const BREAK = 3 * 3_600_000;

export function evenings(games) {
    const runs = [];
    for (const game of games) {
        const run = runs.at(-1);
        if (run && run.at(-1).at - (game.at + game.duration * 1000) <= BREAK) run.push(game);
        else runs.push([game]);
    }
    return runs.map(run => run.reverse());
}

// A number that counts up from what it showed before (see counts() in app.js).
export const count = (value, { sign = false, from = null } = {}) =>
    raw(`<span data-count="${Number(value) || 0}"${sign ? ' data-sign' : ''}${from === null ? '' : ` data-from="${Number(from) || 0}"`}></span>`);

// ---- Pictures

const picture = (src, name, fallback = []) => html`<img class="${name}" src="${src}" alt="" draggable="false" decoding="async" data-fallback="${fallback.join(' ')}">`;

// A champion's wide art, with them in the middle of it. A few champions only have the plain splash.
export const art = (champion, skin = 0, name = 'art') => (champion?.alias
    ? picture(`${CDN}/img/champion/centered/${champion.alias}_${skin}.jpg`, name, [`${CDN}/img/champion/splash/${champion.alias}_${skin}.jpg`, `${CDN}/img/champion/centered/${champion.alias}_0.jpg`, `${CDN}/img/champion/splash/${champion.alias}_0.jpg`])
    : html`<span class="${name} blank"></span>`);

export const artUrl = (url, name = 'art') => picture(url.replace('/champion/splash/', '/champion/centered/'), name, [url]);

export const portrait = (champion, skin = 0, name = 'portrait') => (champion?.alias
    ? picture(`${CDN}/img/champion/loading/${champion.alias}_${skin}.jpg`, name, [`${CDN}/img/champion/loading/${champion.alias}_0.jpg`])
    : html`<span class="${name} blank"></span>`);

export const face = (champion, name = 'face') => (champion?.alias && version
    ? picture(`${CDN}/${version}/img/champion/${champion.alias}.png`, name)
    : html`<span class="${name} blank"></span>`);

export const profileIcon = (id, name = 'face') => (id !== null && id !== undefined && version
    ? picture(`${CDN}/${version}/img/profileicon/${id}.png`, name)
    : html`<span class="${name} blank"></span>`);

export const item = (id, title = '', name = 'item') => (id > 0 && version
    ? html`<span class="${name}" title="${title}">${picture(`${CDN}/${version}/img/item/${id}.png`, '')}</span>`
    : html`<span class="${name} empty"></span>`);

export const augmentIcon = augment => html`<span class="augment ${augment.rarity ?? 'silver'}">${augment.icon ? picture(augment.icon, '') : ''}</span>`;

// An augment's rating from the website, 1 to 5 by how often players take it next to the others of its rarity, as five
// short bars. Never a win rate: Riot doesn't allow them for augments.
export const rating = value => value
    ? html`<span class="rating" role="img" aria-label="Rated ${value} of 5" title="Rated ${value} of 5">${[1, 2, 3, 4, 5].map(n => html`<i class="${n <= value ? 'on' : ''}"></i>`)}</span>`
    : '';

export const logo = () => html`<img class="logo" src="logo.svg" alt="">`;

// ---- Shapes

// An avatar in the arc of its level's metal, as on ARAM Tracker.
export const avatar = ({ iconId, champion, level, metal, share, size = 48, plate = true }) => html`
    <span class="avatar metal-${metal ?? 'none'}" style="--size:${size}px;--share:${Math.round((share ?? 0) * 360)}deg">
        ${iconId !== null && iconId !== undefined ? profileIcon(iconId) : face(champion)}
        ${share === undefined ? '' : html`<span class="arc"></span>`}
        ${level && plate ? html`<span class="plate">${level}</span>` : ''}
    </span>`;

export const coin = (info, size = 44) => html`
    <span class="coin metal-${info?.tone ?? 'silver'}" style="--size:${size}px">
        ${info?.image ? picture(info.image, 'stamp') : solid(info?.icon ?? 'star')}
    </span>`;

// Something in a ring that fills: how far along it is.
export const ring = (inside, share, size = 64, done = false) => html`
    <span class="ring${done ? ' done' : ''}" style="--size:${size}px">
        <svg viewBox="0 0 100 100" aria-hidden="true">
            <circle cx="50" cy="50" r="46" class="way"/>
            <circle cx="50" cy="50" r="46" class="come" pathLength="100" stroke-dasharray="${Math.max(0, Math.min(100, share * 100)).toFixed(1)} 100"/>
        </svg>
        <span class="inside">${inside}</span>
    </span>`;

export const bar = (share, name = '') => html`<span class="bar ${name}"><i style="width:${Math.max(0, Math.min(100, share * 100)).toFixed(1)}%"></i></span>`;

export const pill = (text, { dot, tone, name = '' } = {}) => html`<span class="pill ${name} ${tone ?? ''}">${dot ? html`<i class="dot ${dot}"></i>` : ''}${text}</span>`;

// A link out to ARAM Tracker, which opens in the browser.
export const out = (url, text, name = 'link') => (url ? html`<button type="button" class="${name}" data-do="openUrl" data-url="${url}">${text}${icon('arrow-top-right-on-square')}</button>` : '');

export const rate = value => (value === null || value === undefined ? html`<span class="dim">–</span>` : html`<span class="${value >= 51.5 ? 'good' : value <= 48.5 ? 'bad' : ''}">${value}%</span>`);

// ---- The race as a line: everyone near the owner, as far apart as their points.

export function places(rows, minimum = 7) {
    const low = Math.min(...rows.map(r => r.points));
    const high = Math.max(...rows.map(r => r.points));
    const sorted = [...rows].sort((a, b) => a.points - b.points);
    const at = sorted.map(r => (high === low ? 50 : ((r.points - low) / (high - low)) * 100));

    // Room for every face: pushed apart from the left, then back from the right.
    for (let i = 1; i < at.length; i++) at[i] = Math.max(at[i], at[i - 1] + minimum);
    if (at.length && at[at.length - 1] > 100) {
        at[at.length - 1] = 100;
        for (let i = at.length - 2; i >= 0; i--) at[i] = Math.min(at[i], at[i + 1] - minimum);
    }

    return new Map(sorted.map((r, i) => [r.id, Math.max(0, at[i])]));
}

export function track(everyone, { moving = false } = {}) {
    if (!everyone || everyone.length < 2) return '';

    // In a narrow window there's room for the closest ones. A moving line keeps everyone who's passed.
    const narrow = window.innerWidth < 620;
    const middle = everyone.findIndex(r => r.you);
    const rows = narrow && !moving ? everyone.filter((r, i) => Math.abs(i - middle) <= 2) : everyone;
    const at = places(rows, narrow ? 15 : 7);
    const me = rows.find(r => r.you);

    return html`
        <div class="track${moving ? ' moving' : ''}">
            <span class="line"></span>
            <span class="line mine" style="width:${at.get(me?.id) ?? 0}%"></span>
            ${[...rows].sort((a, b) => a.id - b.id).map(row => html`
                <span class="stop${row.you ? ' you' : ''}" data-key="stop-${row.id}" style="left:${at.get(row.id).toFixed(2)}%" title="${nameOf(row.name)}, ${number(row.points)} points">
                    <b>#${row.rank}</b>
                    ${profileIcon(row.iconId)}
                    <em>${row.you ? number(row.points) : nameOf(row.name)}</em>
                </span>`)}
        </div>`;
}

// ---- The evening as a climb: a champion's face per game, as high as the points add up to.

export function climb(games, { height = 150, picked = null, flat = false } = {}) {
    const scored = games.filter(g => !g.remake);
    if (scored.length === 0) return '';

    let sum = 0;
    const sums = [0, ...scored.map(g => (sum += g.points ?? 0))];
    const low = Math.min(...sums);
    const high = Math.max(...sums, low + 1);
    const x = i => (scored.length === 0 ? 0 : 3 + (i / scored.length) * 93);
    const y = value => 100 - (20 + ((value - low) / (high - low)) * 64);
    const points = sums.map((value, i) => `${x(i).toFixed(2)},${y(value).toFixed(2)}`);

    return html`
        <div class="climb" style="--height:${height}px;--n:${scored.length}">
            <svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
                <polygon points="${x(0)},100 ${points.join(' ')} ${x(scored.length)},100"/>
                <polyline points="${points.join(' ')}"/>
            </svg>
            <i class="start" style="left:${x(0)}%;top:${y(0)}%"></i>
            ${scored.map((game, i) => html`
                <button type="button" class="step ${game.win ? 'win' : 'loss'}${picked === game.matchId ? ' picked' : ''}" data-key="step-${game.matchId}" ${flat ? '' : html`data-do="openGame"`} data-match="${game.matchId}"
                        style="left:${x(i + 1).toFixed(2)}%;top:${y(sums[i + 1]).toFixed(2)}%;--i:${i}" aria-label="${game.champion.name}, ${game.win ? 'won' : 'lost'}">
                    ${face(game.champion)}
                    <span>${game.points === null || game.points === undefined ? html`<i class="waiting"></i>` : signed(game.points)}</span>
                </button>`)}
        </div>`;
}

// ---- A champion's build

export const STYLE_NOTES = { tank: 'Tank', bruiser: 'Bruiser', ad: 'AD', crit: 'Crit', 'on-hit': 'On-hit', ap: 'AP', hybrid: 'Hybrid', mixed: 'Mixed' };

// The ways a champion is built: the website's build guide (a core and the places after it, for each way), or from a
// website before it, its styles with their most played builds. See the website's docs/builds.md.
export const stylesOf = guide => (guide?.sets?.length ? guide.sets : guide?.styles ?? []);

export function chosenStyle(guide, advised, picked) {
    const styles = stylesOf(guide);
    return styles.find(s => s.key === picked) ?? styles.find(s => s.key === advised?.key) ?? styles[0] ?? null;
}

export const styleTabs = (guide, style) => {
    const styles = stylesOf(guide);
    return styles.length > 1
        ? html`<div class="tabs small">${styles.slice(0, 5).map(s => html`<button type="button" class="${s.key === style?.key ? 'on' : ''}" data-do="style" data-style="${s.key}">${s.label}<small>${percent(s.share)}</small></button>`)}</div>`
        : '';
};

// The build shown: a guide's full build with its places and core, or the style's (or champion's) most played build.
export const buildOf = (guide, style) => (style?.places?.length
    ? { items: style.items ?? style.places.map(p => p.options[0]), games: style.core?.games ?? 0, winRate: style.core?.winRate ?? null, places: style.places, core: style.core }
    : style?.builds?.[0] ?? guide?.builds?.[0] ?? null);
