// The pages between games: the next game, the month, champions, the player's games, and settings.
import { html } from './dom.js';
import { icon, solid } from './icons.js';
import { ago, art, artUrl, augmentIcon, avatar, bar, climb, clock, coin, count, dayName, evenings, face, item, keysText, left, nameOf, number, out, percent, pill, plural, portrait, rate, ring, signed, timeOfDay, tonight, track } from './parts.js';
import { eventBand, eventBoard, eventSoon, shortName, weather } from './events.js';
import { lobbyTop } from './lobby.js';
import { PANELS, panelOff, seeThroughOf, seeThroughRange } from './ingame.js';
import { augments, build } from './moments.js';

// ---- Now: what the next game is about

// How close the next place is, from far away (0) to one ordinary game (1).
const closeness = (gap, usual) => Math.max(0, Math.min(1, 1 - (gap - usual) / (usual * 6)));

function headline(state) {
    const { now, mode } = state;
    const month = now?.month;
    const season = now?.season?.name ?? 'This month';

    if (!state.account.linked) {
        return { big: 'Ready', small: 'for your next game.', text: `${mode.key === 'mayhem' ? 'Builds and augments come' : 'Builds come'} up in champion select, from everyone's games on ARAM Tracker.` };
    }

    if (!now) {
        return state.account.server === 'unreachable'
            ? { big: 'No answer', small: 'from ARAM Tracker.', text: 'Your games are kept here and sent when it\'s back.' }
            : !state.account.monthOffered
            ? { big: 'Ready', small: 'when you are.', text: 'Your games are sent as they end. Your month shows here once ARAM Tracker has been updated.' }
            : { big: `Hi, ${nameOf(state.league.summoner?.name ?? state.account.accounts[0] ?? 'there')}.`, small: 'One moment.', text: 'Getting your month from ARAM Tracker.' };
    }

    if (!month || month.rank === null) return { big: season, small: 'starts with your first game.', text: `One ${mode.label} game puts you on the board.` };

    const me = month.rows.findIndex(r => r.you);
    const above = month.rows[me - 1];
    const below = month.rows[me + 1];

    if (!above) {
        const lead = below ? Math.round(month.points - below.points) : null;
        return {
            big: 'You\'re first', small: lead === null ? 'and alone up there.' : `by ${number(lead)} points.`,
            text: below ? `Everyone is chasing you, and ${nameOf(below.name)} is closest.` : 'Nobody else has played this month yet.', rival: below, gap: lead,
        };
    }

    const gap = Math.max(1, Math.ceil(above.points - month.points));
    const usual = Math.max(10, month.average ?? 55);
    const { chance } = month;
    const text = gap <= usual ? 'One usual game does it.'
        : chance?.enough ? `One good game can do it: ${chance.enough} of your last ${chance.games} scored enough.`
        : `About ${plural(Math.ceil(gap / usual), 'game')} at your pace.`;

    return { big: plural(gap, 'point'), small: `to #${above.rank}.`, text, rival: above, gap, close: closeness(gap, usual) };
}

const status = state => {
    const { league, sending } = state;
    if (league.status === 'notRunning') return pill('League is closed', { dot: 'off' });
    if (league.status === 'connecting') return pill('League is starting', { dot: 'wait' });
    if (!sending.on) return pill('Not sending games', { dot: 'bad' });
    return pill({ Lobby: 'In the lobby', Matchmaking: 'Looking for a game', ReadyCheck: 'A game is ready' }[league.phase] ?? 'League is open', { dot: 'live' });
};

const sign = g => (g.kind === 'mission' ? 'map' : g.kind === 'quest' ? (g.from === 'Today' ? 'bolt' : 'calendar-days') : 'trophy');

const goal = (g, i) => html`
    <button type="button" class="goal" data-key="goal-${g.key}" data-do="openUrl" data-url="${g.url ?? ''}" style="--i:${i}">
        ${ring(g.coin ? coin(g.coin, 46) : g.art ? html`<span class="round-art">${artUrl(g.art)}</span>` : html`<span class="coin plain" style="--size:46px">${solid(sign(g))}</span>`, g.share, 66)}
        <p>
            <b>${g.name}</b>
            <small>${g.detail}</small>
            <small class="dim">${number(g.have)} of ${number(g.target)} · ${g.reward}</small>
        </p>
    </button>`;

// An evening is worth a picture from two games on. One game has its own.
const pictured = (games, run) => (games.filter(g => g.points !== null && !g.remake).length > 1
    ? html`<button type="button" class="link" data-do="poster" data-run="${run}">${icon('clipboard-document')}Picture</button>` : '');

function evening(state) {
    const { evening: run, mode } = state;
    if (run.games.length === 0) return '';

    const played = run.live ? `${plural(run.games.length, 'game')}, ${run.wins} won` : `${run.wins} won, ${run.losses} lost`;

    return html`
        <section class="evening">
            <div>
                <h3>${run.live ? tonight() : run.games.length > 1 ? `Your last ${run.games.length} games` : 'Your last game'}</h3>
                <p class="total">${run.points === null ? '–' : count(run.points, { sign: true })}</p>
                <p class="quiet">${played}${run.uncounted ? html`<br>${run.uncounted === run.games.length ? 'Not counted yet' : `${run.uncounted} not counted yet`}` : ` in ${mode.label}`}</p>
                ${run.live ? pictured(run.games, 'tonight') : ''}
            </div>
            ${climb(run.games)}
        </section>
        ${run.fade ? html`<p class="strip fade" data-key="fade">${solid('moon')}<span>Two lost in a row. Your evenings tend to dip from game ${run.fade.fromGame}: <b>${number(run.fade.after)} points</b> a game from then on, against ${number(run.fade.before)} before it.</span></p>` : ''}`;
}

// The players the owner follows, by what their evening came to, with the owner's own among them. Before them, the League
// client's friends who are in ARAM or Mayhem right now: only the client says who's playing, as it shows it anyway.
const FRIENDS = 6;
const PLAYING = 4;
const FACES = 6;

const MODES = { aram: 'ARAM', mayhem: 'Mayhem' };

// What a friend is doing in the client, in a few words.
function doing(now) {
    const mode = MODES[now.mode] ?? 'ARAM';
    return {
        inGame: now.since ? `In ${mode} since ${timeOfDay(now.since)}` : `In a ${mode} game`,
        championSelect: `Picking in ${mode}`,
        inQueue: `In the ${mode} queue`,
        lobby: `In a ${mode} lobby`,
    }[now.status] ?? `In ${mode}`;
}

function friends(state) {
    const { evening: run, now } = state;
    const others = state.friends?.friends ?? [];
    const playing = (state.friends?.playing ?? []).slice(0, PLAYING);
    if (others.length === 0 && playing.length === 0) return '';

    const me = run.live && run.points !== null ? [{
        id: 'you', you: true, name: 'You', iconId: now?.player?.iconId, level: now?.player?.level, metal: now?.player?.metal, points: run.points, wins: run.wins, games: run.games,
    }] : [];
    // Those in a game right now first.
    const rows = [...others.slice(0, FRIENDS - me.length), ...me].sort((a, b) => !!b.now - !!a.now || b.points - a.points);

    return html`
        <section class="friends">
            <h2>Friends <span>${others.length ? `${tonight().toLowerCase()}.` : 'playing now.'}</span></h2>
            <div>
                ${playing.map(p => html`
                    <div class="friend league" data-key="playing-${p.key}">
                        ${avatar({ iconId: p.iconId, size: 40, plate: false })}
                        <span class="who"><b>${p.name}</b><small><i class="dot live"></i>${doing(p)}</small></span>
                        ${p.champion ? html`<span class="heads"><i title="${p.champion.name}">${face(p.champion)}</i></span>` : ''}
                    </div>`)}
                ${rows.map(f => html`
                    <button type="button" class="friend${f.you ? ' you' : ''}${f.now ? ' in-game' : ''}" data-key="friend-${f.id}" ${f.you ? html`data-do="page" data-page="games"` : html`data-do="openUrl" data-url="${f.url ?? ''}"`}>
                        ${avatar({ iconId: f.iconId, level: f.level, metal: f.metal, size: 40, plate: false })}
                        <span class="who"><b>${nameOf(f.name)}</b><small>${f.now ? html`<i class="dot live"></i>${doing(f.now)}` : f.onNow ? html`<i class="dot live"></i>On now` : f.you ? `${f.wins} of ${f.games.length} won` : ago(f.lastPlayedAt)}</small></span>
                        <span class="heads">${f.games.slice(-FACES).map(g => html`<i class="${g.win ? 'win' : 'loss'}" title="${g.champion.name}, ${g.win ? 'won' : 'lost'}">${face(g.champion)}</i>`)}${f.now?.champion ? html`<i class="now" title="${f.now.champion.name}, playing now">${face(f.now.champion)}</i>` : ''}</span>
                        <b class="end">${signed(f.points)}</b>
                    </button>`)}
            </div>
        </section>`;
}

export function nowView(state, ui) {
    const { now, mode } = state;
    const top = headline(state);
    const player = now?.player;
    const me = player?.championId ? ui.championById(player.championId) : state.evening.games.at(-1)?.champion ?? { alias: mode.key === 'mayhem' ? 'Ziggs' : 'Braum' };
    const banner = now?.month?.rows?.find(r => r.you)?.banner;
    const rival = top.rival;
    const goals = [...(now?.goals ?? [])].sort((a, b) => b.share - a.share);
    // The nearer the next place, the more of the picture is the player's.
    const cut = rival ? 54 + (top.close ?? 1) * 14 : 100;
    const news = now?.news?.items ?? [];

    return html`
        <div class="view now">
            ${state.lobby ? lobbyTop(state, status(state), me, weather(state.event?.live)) : html`
            <section class="versus chase${rival ? '' : ' alone'}" data-key="chase" style="--cut:${cut}%">
                <div class="half mine">${banner ? artUrl(banner) : art(me)}<div class="shade"></div></div>
                ${rival ? html`<i class="slash"></i><div class="half other" data-key="rival-${rival.id}">${rival.banner ? artUrl(rival.banner) : art(ui.championById(rival.championId))}<div class="shade"></div></div>` : ''}
                ${weather(state.event?.live)}
                <div class="headline">
                    <p class="pills">${status(state)}${now?.season?.endsAt ? pill(`${now.season.name} ends in ${left(now.season.endsAt)}`) : ''}</p>
                    <h1>${top.big}<span>${top.small}</span></h1>
                    <p class="lead">${top.text}</p>
                </div>
                ${rival ? html`
                    <button type="button" class="rival" data-do="openUrl" data-url="${rival.url ?? ''}">
                        ${avatar({ iconId: rival.iconId, size: 52 })}
                        <span><small>${now.month.rank === 1 ? 'Right behind you' : 'Next to catch'}, #${rival.rank}</small><b>${nameOf(rival.name)}</b><small>${number(rival.points)} points in ${plural(rival.games, 'game')}</small></span>
                    </button>` : ''}
                ${track(now?.month?.rows)}
            </section>`}

            ${state.account.linked ? '' : connectBand(state, ui)}
            ${eventBand(state)}
            ${evening(state)}
            ${friends(state)}

            <div class="pair">
                ${goals.length ? html`
                    <section>
                        <h2>Your next game <span>counts for these.</span></h2>
                        <div class="goals">${goals.slice(0, 6).map(goal)}</div>
                    </section>` : ''}
                ${state.hopes.length ? html`
                    <section class="wishes">
                        <h2>Hope for one <span>of these.</span></h2>
                        <div class="hopes">
                            ${state.hopes.map((h, i) => html`
                                <button type="button" class="tile" data-key="hope-${h.champion.id}" data-do="champion" data-id="${h.champion.id}" style="--i:${i}">
                                    ${portrait(h.champion)}
                                    ${h.counts ? html`<span class="quest" title="Counts for ${state.event.live.name}">${solid('bolt')}</span>` : ''}
                                    <span class="points">${h.expected}</span>
                                    <span class="label"><b>${h.champion.name}</b><small>${h.games ? `${h.wins} of ${h.games} won` : 'New to you'}</small></span>
                                </button>`)}
                        </div>
                        <p class="quiet">The points to expect from a game on each, from everyone's games and yours.</p>
                    </section>` : ''}
            </div>

            ${news.length || state.event?.next || state.progress?.goal ? html`
                <div class="strips">
                    ${eventSoon(state)}
                    ${state.progress?.goal ? html`
                        <button type="button" class="strip" data-do="openUrl" data-url="${state.progress.goal.url ?? ''}"><b>${state.progress.goal.name}</b>${bar(state.progress.goal.percent / 100)}<span>${state.progress.goal.percent}%</span><em>${state.progress.goal.yours ? `You added ${number(state.progress.goal.yours)}` : 'Everyone together'}</em></button>` : ''}
                    ${news.slice(0, 2).map(n => html`
                        <button type="button" class="strip" data-key="news-${n.id}" data-do="openUrl" data-url="${n.url ?? ''}">${solid(n.icon ?? 'star')}<b>${n.title}</b><em>${ago(n.happenedAt)}</em></button>`)}
                </div>` : ''}
        </div>`;
}

// ---- The month

export function raceView(state, ui) {
    const { race, now } = state;
    const live = state.event?.live;
    const onEvent = ui.eventBoard && live;
    const rows = race?.rows ?? [];
    const season = race?.season ?? now?.season;
    const around = now?.month?.rows ?? [];
    const shown = new Set(rows.map(r => r.id));
    // Below the top, the player and the ones around them.
    const mine = race?.scope !== 'friends' && rows.length && !rows.some(r => r.you) ? around.filter(r => !shown.has(r.id)) : [];

    const row = (r, i, first) => html`
        <button type="button" class="racer${r.you ? ' you' : ''}${i === 0 ? ' first' : ''}" data-key="racer-${r.id}" data-do="openUrl" data-url="${r.url ?? ''}" style="--i:${i};--long:${Math.max(16, (r.points / Math.max(1, first)) * 100).toFixed(2)}%">
            <span class="rank">${r.rank}</span>
            <span class="lane">
                <span class="run">${r.banner ? artUrl(r.banner) : art(ui.championById(r.championId))}<i></i></span>
                ${avatar({ iconId: r.iconId, size: i === 0 ? 56 : 40 })}
                <span class="who"><b>${nameOf(r.name)}${r.you ? pill('You', { name: 'small white' }) : ''}</b><small>${r.title ?? plural(r.games, 'game')}</small></span>
            </span>
            <span class="end">${r.streak >= 3 ? html`<small title="Wins in a row">${solid('fire')}${r.streak}</small>` : ''}<b>${number(r.points)}</b></span>
        </button>`;

    const tabs = html`
        <div class="tabs">
            <button type="button" class="${!onEvent && race?.scope !== 'friends' ? 'on' : ''}" data-do="scope" data-scope="all">Everyone</button>
            <button type="button" class="${!onEvent && race?.scope === 'friends' ? 'on' : ''}" data-do="scope" data-scope="friends">Friends</button>
            ${live ? html`<button type="button" class="${onEvent ? 'on' : ''}" data-do="eventBoard">${shortName(live)}</button>` : ''}
        </div>`;

    if (onEvent) return eventBoard(state, tabs, row);

    return html`
        <div class="view race">
            <header class="heading">
                <h1>The race for ${season?.name ?? 'the month'}. <span>${season?.endsAt ? `${left(season.endsAt)} left.` : ''}</span></h1>
                ${tabs}
            </header>
            ${!race ? html`<div class="loading"><i></i><i></i><i></i><i></i><i></i></div>` : rows.length <= 1 && race.scope === 'friends' ? html`
                <div class="empty">${solid('users')}<h2>Nobody to race yet</h2><p>Follow players on ARAM Tracker and they race you here.</p>${out(`${state.account.website}friends`, 'Find friends', 'button')}</div>` : rows.length === 0 ? html`
                <div class="empty">${solid('trophy')}<h2>The month is wide open</h2><p>Nobody has played ${state.mode.label} this month yet.</p></div>` : html`
                <div class="racers">${rows.map((r, i) => row(r, i, rows[0].points))}</div>
                ${mine.length ? html`<h2 class="gapped">And you <span>of ${number(race.total)}.</span></h2><div class="racers">${mine.map((r, i) => row(r, i + 1, rows[0].points))}</div>` : ''}
                ${out(`${state.account.website}leaderboard?mode=${state.mode.key}`, `All ${number(race.total)} players`, 'button')}`}
        </div>`;
}

// ---- Champions

const ROLES = ['Assassin', 'Fighter', 'Mage', 'Marksman', 'Support', 'Tank'];

// The tabs at the top of the champions page. In Mayhem the last one is the augment collection.
const championTabs = (state, sort) => html`
    <div class="tabs">${[['expected', 'Points for you'], ['winRate', 'Win rate'], ['mine', 'Yours'], ...(state.champions.collection ? [['augments', 'Augments']] : [])]
        .map(([key, label]) => html`<button type="button" class="${sort === key ? 'on' : ''}" data-do="sort" data-sort="${key}">${label}</button>`)}</div>`;

const SHELVES = [['prismatic', 'Prismatic'], ['gold', 'Gold'], ['silver', 'Silver']];

// Every augment of the mode, each rarity a shelf, the ones taken lit and the others dim. Alphabetical, so a gap stays
// where it is. Away while a game is played: a list of the ones never taken could steer a pick.
function collectionView(state, ui) {
    const { collection } = state.champions;
    const words = ui.search.trim().toLowerCase();
    const shown = collection.augments
        .filter(a => !words || a.name.toLowerCase().includes(words))
        .filter(a => !ui.shelf || (ui.shelf === 'taken' ? a.games > 0 : a.games === 0))
        .sort((a, b) => a.name.localeCompare(b.name));

    return html`
        <div class="view champions collection">
            <header class="heading">
                <h1>Augments. <span>${collection.loaded && !collection.inGame ? `${number(collection.taken)} of ${number(collection.total)} taken.` : 'Your collection.'}</span></h1>
                <div class="tools">
                    <label class="search">${icon('magnifying-glass')}<input type="text" id="champion-search" placeholder="Find an augment" value="${ui.search}" autocomplete="off" spellcheck="false"></label>
                    ${championTabs(state, 'augments')}
                    <div class="tabs plain">${[['', 'All'], ['taken', 'Taken'], ['missing', 'Not yet']].map(([key, label]) => html`<button type="button" class="${ui.shelf === key ? 'on' : ''}" data-do="shelf" data-shelf="${key}">${label}</button>`)}</div>
                </div>
            </header>
            ${collection.inGame ? html`<div class="empty">${solid('squares-plus')}<h2>Back after the game</h2><p>Your collection waits until the game is over, so it never has a say in which augment you take.</p></div>`
            : !collection.loaded ? html`<div class="loading"><i></i><i></i><i></i></div>`
            : SHELVES.map(([key, label]) => {
                const all = collection.augments.filter(a => a.rarity === key);
                const these = shown.filter(a => a.rarity === key);
                return these.length ? html`
                    <section class="shelf ${key}" data-key="shelf-${key}">
                        <h3><i></i>${label}<span>${all.filter(a => a.games > 0).length} of ${all.length}</span>${bar(all.filter(a => a.games > 0).length / Math.max(1, all.length))}</h3>
                        <div class="cards">${these.map(a => html`
                            <span class="got${a.games ? '' : ' not'}" data-key="got-${a.id}" title="${a.games ? `Taken in ${plural(a.games, 'game')}, last ${ago(a.lastPlayedAt)}` : 'Not taken yet'}">
                                ${augmentIcon(a)}
                                <span><b>${a.name}</b><small>${a.games ? plural(a.games, 'game') : 'Not yet'}</small></span>
                            </span>`)}</div>
                    </section>` : '';
            })}
            ${collection.loaded && !collection.inGame && shown.length === 0 ? html`<div class="empty">${solid('magnifying-glass')}<h2>${ui.shelf === 'missing' && !words ? 'You\'ve taken every one' : 'No augment like that'}</h2><p>${ui.shelf === 'missing' && !words ? 'The whole collection. Well played.' : 'Try another name.'}</p></div>` : ''}
        </div>`;
}

export function championsView(state, ui) {
    const { champions } = state;
    if (champions.selected) return championView(state, ui);
    if (ui.sort === 'augments' && champions.collection) return collectionView(state, ui);

    const words = ui.search.trim().toLowerCase();
    // The collection is only in Mayhem: in ARAM it's points.
    const by = ui.sort === 'augments' ? 'expected' : ui.sort;
    const sort = {
        expected: (a, b) => (b.expected ?? -99) - (a.expected ?? -99),
        winRate: (a, b) => (b.games >= 20 ? b.winRate : -1) - (a.games >= 20 ? a.winRate : -1),
        mine: (a, b) => b.myGames - a.myGames,
        name: () => 0,
    }[by];

    const rows = champions.rows
        .filter(r => !words || r.champion.name.toLowerCase().replace(/[^a-z]/g, '').includes(words.replace(/[^a-z]/g, '')))
        .filter(r => !ui.role || r.tags.includes(ui.role))
        .filter(r => ui.sort !== 'mine' || r.myGames > 0)
        .sort(sort);

    const tag = r => (ui.sort === 'winRate' ? (r.games >= 20 ? `${r.winRate}%` : '–') : ui.sort === 'mine' ? r.myGames : r.expected ?? '–');
    const note = r => (ui.sort === 'mine' ? `${percent((r.myWins / r.myGames) * 100)} won` : ui.sort === 'winRate' ? plural(r.games, 'game') : r.myGames ? `${r.myWins} of ${r.myGames} won` : 'New to you');

    return html`
        <div class="view champions">
            <header class="heading">
                <h1>Champions. <span>${ui.sort === 'winRate' ? `Who wins in ${state.mode.label}.` : ui.sort === 'mine' ? 'The ones you\'ve played.' : 'Who scores most for you.'}</span></h1>
                <div class="tools">
                    <label class="search">${icon('magnifying-glass')}<input type="text" id="champion-search" placeholder="Find a champion" value="${ui.search}" autocomplete="off" spellcheck="false"></label>
                    ${championTabs(state, by)}
                    <div class="tabs plain">${ROLES.map(role => html`<button type="button" class="${ui.role === role ? 'on' : ''}" data-do="role" data-role="${role}">${role}</button>`)}</div>
                </div>
            </header>
            ${rows.length ? html`
                <div class="wall">
                    ${rows.map(r => html`
                        <button type="button" class="tile" data-key="champion-${r.champion.id}" data-do="champion" data-id="${r.champion.id}">
                            ${portrait(r.champion)}
                            <span class="points">${tag(r)}</span>
                            ${r.quests.length ? html`<span class="quest" title="Counts for ${r.quests.join(' and ')}">${solid('bolt')}</span>` : ''}
                            <span class="label"><b>${r.champion.name}</b><small>${note(r)}</small></span>
                        </button>`)}
                </div>` : html`<div class="empty">${solid('magnifying-glass')}<h2>No champion like that</h2><p>${ui.sort === 'mine' && !words ? `You haven't played ${state.mode.label} yet.` : 'Try another name or role.'}</p></div>`}
            ${champions.patchNames ? html`<p class="quiet">Win rates from ${champions.patchNames}.</p>` : ''}
        </div>`;
}

function championView(state, ui) {
    const { selected, guide, rows } = state.champions;
    const row = rows.find(r => r.champion.id === selected.id);

    return html`
        <div class="view champion">
            <section class="big">
                <div class="scene" data-key="champion-art-${selected.id}">${art(selected)}<div class="shade"></div></div>
                <button type="button" class="round back" data-do="page" data-page="champions" aria-label="All champions">${icon('arrow-left')}</button>
                <div class="outcome">
                    <p class="pills">${(row?.tags ?? []).map(t => pill(t))}${(row?.quests ?? []).map(q => pill(q, { dot: 'live' }))}</p>
                    <h1>${selected.name}</h1>
                    <div class="facts">
                        <p><b>${row?.expected ?? '–'}</b><small>points expected</small></p>
                        <p><b>${rate(row?.games >= 20 ? row.winRate : null)}</b><small>won in ${state.mode.label}</small></p>
                        <p><b>${row?.myGames ? `${row.myWins} of ${row.myGames}` : 'None yet'}</b><small>${row?.myGames ? `won by you${row.myAverage !== null ? `, ${row.myAverage} points a game` : ''}` : 'games by you'}</small></p>
                    </div>
                </div>
            </section>
            <div class="columns after">
                <section class="card build">
                    <header><h3>Build</h3>${out(guide?.url, 'Full guide')}</header>
                    ${build(guide, null, ui.style, { next: true })}
                </section>
                ${guide?.augments?.length ? html`<section class="card"><header><h3>Augments</h3><p class="quiet">Most taken with ${selected.name} first</p></header>${augments(guide, 6)}</section>` : ''}
                ${guide?.spells?.length ? html`
                    <section class="card"><header><h3>Runes and spells</h3></header>
                        ${(guide.runes ?? []).map(r => html`<div class="offer">${[r.keystone, r.secondary].filter(x => x?.icon).map(x => html`<img class="rune" src="${x.icon}" alt="">`)}<p><b>${r.keystone?.name}</b><small>${r.winRate ? `${r.winRate}% in ` : ''}${plural(r.games, 'game')}</small></p></div>`)}
                        ${guide.spells.map(s => html`<div class="offer">${(s.spells ?? []).map(x => html`<img class="rune" src="${x.icon}" alt="">`)}<p><b>${(s.spells ?? []).map(x => x.name).join(' and ')}</b><small>${s.winRate ? `${s.winRate}% in ` : ''}${plural(s.games, 'game')}</small></p></div>`)}
                    </section>` : ''}
            </div>
        </div>`;
}

// ---- The player's games, an evening at a time

export function gamesView(state) {
    const games = state.games ?? [];
    const runs = evenings(games);

    return html`
        <div class="view games">
            <header class="heading"><h1>Your games. <span>${games.length ? `The last ${number(games.length)} in ${state.mode.label}.` : ''}</span></h1></header>
            ${runs.length === 0 ? html`<div class="empty">${solid('clock')}<h2>No ${state.mode.label} games yet</h2><p>They show up here as soon as you've played one.</p></div>` : runs.map(run => {
                const real = run.filter(g => !g.remake);
                const counted = real.filter(g => g.points !== null);
                const points = counted.reduce((sum, g) => sum + g.points, 0);

                return html`
                    <section class="evening past${real.length > 1 ? '' : ' single'}" data-key="evening-${run[0].matchId}">
                        <div>
                            <h3>${dayName(run[0].at)}</h3>
                            <p class="total">${counted.length ? signed(points) : '–'}</p>
                            <p class="quiet">${plural(real.length, 'game')}, ${real.filter(g => g.win).length} won</p>
                            ${pictured(real, run[0].matchId)}
                        </div>
                        ${real.length > 1 ? climb(real, { height: 130 }) : ''}
                        <div class="played">
                            ${[...run].reverse().map(g => html`
                                <button type="button" class="game${g.win ? ' win' : ' loss'}" data-key="game-${g.matchId}" data-do="openGame" data-match="${g.matchId}">
                                    ${art(g.champion)}
                                    ${face(g.champion)}
                                    <span class="who"><b>${g.champion.name}</b><small><i class="dot ${g.remake ? 'off' : g.win ? 'good' : 'bad'}"></i>${g.remake ? 'Remake' : g.win ? 'Won' : 'Lost'}${g.multikill ? ` · ${g.multikill}` : ''}</small></span>
                                    <span class="line">${g.kills} / ${g.deaths} / ${g.assists}</span>
                                    <span class="bag">${g.items.slice(0, 6).map(id => item(id))}</span>
                                    <span class="bag aug">${g.augments.map(a => augmentIcon(a))}</span>
                                    <span class="end"><b>${g.points === null ? (g.remake ? '' : html`<i class="waiting"></i>`) : signed(g.points)}</b></span>
                                </button>`)}
                        </div>
                    </section>`;
            })}
        </div>`;
}

// ---- Settings

const toggle = (state, key, title, text, off = false) => html`
    <label class="setting${off ? ' off' : ''}">
        <span><b>${title}</b><small>${text}</small></span>
        <input type="checkbox" role="switch" data-setting="${key}" ${state.settings[key] ? html`checked` : ''} ${off ? html`disabled` : ''}><i class="switch"></i>
    </label>`;

const pairing = (state, ui) => html`
    <form class="pairing" data-form="pair">
        <input type="text" id="pair-code" maxlength="12" placeholder="Code" value="${ui.code}" autocomplete="off" spellcheck="false" aria-label="Pairing code">
        <button type="submit" class="button" ${state.app.pairingBusy ? html`disabled` : ''}>${state.app.pairingBusy ? 'Connecting' : 'Connect'}</button>
    </form>
    ${ui.codeMissing ? html`<p class="error">Type the code from ARAM Tracker first. It's under Settings, Companion, on the website.</p>` : ''}`;

// Connecting: one button that opens ARAM Tracker to confirm on, signed in with Riot, and finishes here by itself. A code
// typed by hand is still there, for when that can't be done.
const connect = (state, ui, more = '') => {
    const me = state.league.summoner;
    const who = me?.name ? `${me.name}#${me.tag}` : null;

    return state.app.connecting ? html`
        <div class="connecting">
            <p class="connect-wait"><span class="dots"><i></i><i></i><i></i></span>Confirm on ARAM Tracker, in the page that just opened. It finishes here by itself.</p>
            <p class="actions"><button type="button" class="button" data-do="reopenConnect">Open the page again${icon('arrow-top-right-on-square')}</button><button type="button" class="button quiet" data-do="cancelConnect">Cancel</button></p>
        </div>` : html`
        <p class="actions"><button type="button" class="button primary" data-do="connect" ${state.app.pairingBusy ? html`disabled` : ''}>${who ? `Connect ${who}` : 'Connect on ARAM Tracker'}${icon('arrow-top-right-on-square')}</button>${more}</p>
        ${state.app.pairingError ? html`<p class="error">${state.app.pairingError}</p>` : ''}
        ${ui.byCode ? pairing(state, ui) : html`<button type="button" class="link by-code" data-do="byCode">Or type a code from ARAM Tracker</button>`}`;
};

// Before connecting, on the Now page: what connecting adds, and the games kept until then.
const connectBand = (state, ui) => {
    const kept = state.sending.waiting;

    return html`
        <section class="card connect-band" data-key="connect-band">
            <h2>Keep your games <span>on ARAM Tracker.</span></h2>
            <p class="quiet">${kept ? `${plural(kept, 'game')} played here ${kept === 1 ? 'is' : 'are'} kept until you connect, then sent with what ${kept === 1 ? 'it' : 'they'} scored.` : 'Connected, each game is sent as it ends, and you see what it scored, your month, quests and friends.'} It opens ARAM Tracker, where you confirm while signed in with Riot.</p>
            ${connect(state, ui)}
        </section>`;
};

// The settings: a list of sections beside the one that's open. In a narrow window the list is a row of tabs on top.
const SECTIONS = [
    ['general', 'General'],
    ['account', 'Account'],
    ['games', 'Your games'],
    ['pick', 'Champion select'],
    ['ingame', 'In game'],
    ['notifications', 'Notifications'],
    ['discord', 'Discord'],
    ['about', 'About'],
];

const sectionOf = ui => (SECTIONS.some(([key]) => key === ui.settingsTab) ? ui.settingsTab : 'general');

// A section's title and what it's about, then its groups.
export const heading = (title, about) => html`
    <header class="set-head"><h1>${title}</h1>${about ? html`<p class="quiet">${about}</p>` : ''}</header>`;

const group = (title, body, side = '') => html`
    <section class="card set-group">${title || side ? html`<header><h3>${title}</h3>${side}</header>` : ''}${body}</section>`;

// The full app or the minimal one, as on the first run. This is the full one, so it's the one picked.
const LAYOUT_CHOICES = [
    ['full', 'Full app', 'Builds in champion select and over the game, your month, friends, notifications and more.'],
    ['minimal', 'Minimal', 'A small window that only shows how the sending goes. Nothing in champion select or over the game, no keys, no notifications and no Discord status.'],
];

const general = state => html`
    ${heading('General', 'How the app runs on this PC.')}
    ${group('App layout', html`
        <div class="how-much" role="radiogroup" aria-label="Which app">${LAYOUT_CHOICES.map(([value, label, about]) => html`
            <button type="button" role="radio" class="${value === 'full' ? 'on' : ''}" aria-checked="${value === 'full' ? 'true' : 'false'}" data-do="layout" data-layout="${value}" data-key="set-layout-${value}"><b>${label}</b><small>${about}</small></button>`)}
        </div>
        <p class="quiet">Pick Minimal when other League apps already do the rest, so the two don't get in each other's way. Your settings here are kept for when you come back.</p>`)}
    ${group('', html`
        ${toggle(state, 'startWithWindows', 'Start with Windows', 'In the tray, so no game is missed.')}
        ${toggle(state, 'closeToTray', 'Keep running when closed', 'Closing the window leaves it in the tray.')}
        ${toggle(state, 'autoUpdate', 'Update by itself', 'Between games, after checking that the file is signed.')}
        ${toggle(state, 'motion', 'Moving pictures', 'The result plays out, and pages slide. Off shows everything at once.')}`)}`;

const account = (state, ui) => {
    const { account: you, app, now } = state;
    const player = now?.player;

    if (!you.linked) {
        return html`
            ${heading('Account', 'Builds work without it. Connected, it sends your games and shows your month, quests and friends.')}
            ${group('Connect to ARAM Tracker', html`
                <p class="quiet">It opens ARAM Tracker, where you confirm while signed in with Riot. It finishes here by itself.</p>
                ${connect(state, ui)}`)}`;
    }

    return html`
        ${heading('Account', 'Connected to ARAM Tracker: your games are sent to your profile there.')}
        ${group('', html`
            <div class="set-profile">
                ${avatar({ iconId: player?.iconId, level: player?.level, metal: player?.metal, share: player ? player.into / Math.max(1, player.needed) : undefined, size: 72 })}
                <div>
                    <h2>${player?.gameName ?? nameOf(you.accounts[0] ?? 'Connected')}</h2>
                    <p class="quiet">${player?.title ?? 'Connected to ARAM Tracker'}</p>
                </div>
            </div>
            <p class="actions">${out(player?.url, 'Your profile', 'button')}<button type="button" class="button" data-do="openWebsite">Open ARAM Tracker${icon('arrow-top-right-on-square')}</button></p>`)}
        ${you.accounts.length ? group('Riot accounts', html`
            <ul class="set-list">${you.accounts.map(a => html`<li data-key="set-account-${a}"><b>${nameOf(a)}</b><small>${a}</small></li>`)}</ul>
            <p class="quiet">Games from these are sent. Add another on your ARAM Tracker profile.</p>`) : ''}
        ${app.demo ? '' : group('', html`
            <div class="setting still">
                <span><b>Disconnect</b><small>Games stop being sent from this PC until you connect again.</small></span>
                <button type="button" class="button danger" data-do="disconnect">${ui.sure ? 'Sure? Press again' : 'Disconnect'}</button>
            </div>`)}`;
};

const games = state => {
    const { sending } = state;

    return html`
        ${heading('Your games', 'Finished games go to ARAM Tracker, which counts them for your month.')}
        ${group('Sending', html`
            <label class="setting">
                <span><b>Send finished games</b><small>${sending.aram ? 'Mayhem and ARAM games go to ARAM Tracker as they end, so it doesn\'t have to look for them.' : 'Mayhem games go to ARAM Tracker as they end. ARAM games reach it from Riot.'}</small></span>
                <input type="checkbox" role="switch" data-sending ${sending.on ? html`checked` : ''}><i class="switch"></i>
            </label>
            ${sending.problem ? html`<p class="error">${sending.problem}</p>` : ''}`, pill(sending.on ? 'Sending' : 'Off', { dot: sending.on ? 'live' : 'bad' }))}
        ${group('Sent from this PC', html`
            <p class="quiet">${sending.waiting ? `${plural(sending.waiting, 'game')} waiting to be sent. ` : ''}${sending.held ? `${plural(sending.held, 'game')} from an account that isn't linked. ` : ''}${sending.lastSentAt ? `Last one sent ${ago(sending.lastSentAt)}.` : 'None sent from this PC yet.'}</p>
            <p class="actions"><button type="button" class="button" data-do="rescan">${icon('arrow-path')}Check recent games again</button></p>`)}`;
};

const pick = state => {
    const { app } = state;

    return html`
        ${heading('Champion select', 'Builds and augments for the champions you can pick, while you pick.')}
        ${group('', html`
            ${toggle(state, 'openOnChampSelect', 'Open by itself', 'Comes up when champion select starts, without taking focus from League.')}
            ${toggle(state, 'dockBesideClient', 'Sit beside the client', 'A narrow panel next to League when there\'s room, and back to where it was after.', !state.settings.openOnChampSelect)}`)}
        ${app.demo && !app.practice ? '' : group('', html`
            <div class="setting still">
                <span><b>Practice client</b><small>A made-up League client to click through: lobby, champion select, the game and its end. Nothing in it is sent.</small></span>
                <button type="button" class="button" data-do="${app.practice ? 'endPractice' : 'practice'}">${app.practice ? 'Close' : 'Open'}</button>
            </div>`)}`;
};

const panelChips = (state, ui, place) => html`
    <div class="panel-chips">${PANELS.map(([key, name, text]) => {
        const on = !panelOff(state, ui, key, place);
        return html`<button type="button" class="${on ? 'on' : ''}" aria-pressed="${on ? 'true' : 'false'}" data-do="panel" data-panel="${key}" data-where="${place}" title="${text}">${on ? icon('check') : ''}${name}</button>`;
    })}</div>`;

const inGame = (state, ui) => {
    const over = state.settings.overGame;

    return html`
        ${heading('In game', 'The panels while you play: over the game, and in this window.')}
        ${group('Over the game', html`
            ${toggle(state, 'overGame', 'Over the game', `${keysText(state.settings.overKeys)} brings the in-game panels over the game, and puts them away again. League has to be in Borderless or Windowed.`)}
            <div class="setting still${over ? '' : ' off'}">
                <span><b>Keys</b><small>${ui.keysProblem ?? (ui.recordingKeys ? 'Press them now. Esc stops.' : 'Ctrl or Alt, and one more key. Only taken while you play.')}</small></span>
                <button type="button" class="button keys${ui.recordingKeys ? ' on' : ''}" data-do="recordKeys" ${over ? '' : html`disabled`}>${ui.recordingKeys ? 'Press keys' : keysText(state.settings.overKeys)}</button>
            </div>
            <div class="setting still panels-setting${over ? '' : ' off'}" data-key="panels-over">
                <span><b>Panels</b><small>Fewer to start with, so they fit beside the game. Its own switches change them too.</small></span>
                ${panelChips(state, ui, 'over')}
            </div>
            <div class="setting still see-setting${over ? '' : ' off'}">
                <span><b>See-through</b><small>How much of the game shows through the panels over it.</small></span>
                ${seeThroughRange(state, ui)}
            </div>
            ${toggle(state, 'overSolidWhenUsed', 'Solid while you use them', 'A see-through panel is solid with the mouse over it, and while it has a skill point for you to spend.', !over || seeThroughOf(state, ui) === 0)}`)}
        ${group('In this window', html`
            <div class="setting still panels-setting" data-key="panels-window">
                <span><b>Panels</b><small>The panels in this window while you play.</small></span>
                ${panelChips(state, ui, 'window')}
            </div>
            ${toggle(state, 'hideInGame', 'Go away in game', 'Closes to the tray when the game starts.')}`)}
        ${group('Augments', html`
            ${toggle(state, 'augmentRatings', 'Augment ratings over the game', 'ARAM Tracker\'s 1 to 5 rating of each augment, by how often it\'s taken, and the list of every augment. Off until you turn it on: it never says which to take, and the ones taken most with your champion show either way.')}`)}`;
};

const notifications = state => html`
    ${heading('Notifications', 'Windows notifications from the tray.')}
    ${group('', html`
        ${toggle(state, 'notifyGames', 'What a game scored', 'When the window isn\'t in front, and how the evening went when you close League.')}
        ${toggle(state, 'notifyNews', 'News from ARAM Tracker', 'When someone passes you, an event starts or your recap is ready. Never during a game.')}`)}`;

// The status as Discord draws it on the player's profile: the picture, the lines, the clock, the party and the button.
const discordCard = a => html`
    <div class="dc-card" data-key="dc-card">
        <small class="dc-kind">Playing</small>
        <div class="dc-body">
            <span class="dc-art">${a.largeImage ? html`<img src="${a.largeImage}" alt="" title="${a.largeText ?? ''}">` : ''}${a.smallImage ? html`<img class="dc-small" src="${a.smallImage}" alt="" title="${a.smallText ?? ''}">` : ''}</span>
            <span class="dc-lines">
                <b>ARAM Tracker</b>
                <span>${a.details}</span>
                ${a.state ? html`<span>${a.state}${a.partySize > 1 ? ` (${a.partySize} of ${a.partyMax})` : ''}</span>` : ''}
                ${a.since ? elapsed(Math.max(0, Math.round((Date.now() - Date.parse(a.since)) / 1000))) : ''}
            </span>
        </div>
        ${a.buttonLabel ? html`<span class="dc-button">${a.buttonLabel}</span>` : ''}
    </div>`;

const elapsed = seconds => html`<span><i data-clock="${seconds}">${clock(seconds)}</i> elapsed</span>`;

const DISCORD_SHOWS = [
    ['discordChampion', 'Your champion', 'Its name and picture, in champion select and in game.'],
    ['discordScore', 'Your score', 'Kills, deaths and assists while you play.'],
    ['discordPlace', 'Your place this month', 'Your rank on ARAM Tracker\'s board for the mode.'],
    ['discordEvening', 'Tonight\'s points', 'What your games this evening came to, between games.'],
    ['discordParty', 'Your party', 'How many you play with, as "2 of 5". Never who.'],
    ['discordButton', 'Profile button', 'A button to your ARAM Tracker profile.'],
];

const discord = state => {
    const on = state.settings.discordStatus;
    const { connection = 'off', preview = null } = state.settings.discord ?? {};
    const link = on && connection === 'connected' ? pill('Showing in Discord', { dot: 'live' })
        : on ? pill('Waiting for Discord', { dot: 'wait' })
        : pill('Off');

    return html`
        ${heading('Discord', 'What your friends on Discord see while you play.')}
        ${group('Status', html`
            ${toggle(state, 'discordStatus', 'Show it in your Discord status', 'Through the Discord app on this PC: nothing goes through ARAM Tracker.')}
            ${on && connection !== 'connected' ? html`<p class="quiet">Open the Discord app on this PC, signed in, and it shows up there by itself.</p>` : ''}`, link)}
        ${group(on ? 'Your friends see' : 'With it on, your friends see', preview ? discordCard(preview)
            : html`<p class="quiet">Nothing right now. It shows once League is open, or after a game this evening.</p>`)}
        ${group('What it shows', DISCORD_SHOWS.map(([key, title, text]) => toggle(state, key, title, text)))}`;
};

const about = state => {
    const { account: you, app } = state;

    return html`
        ${heading('About', 'This app, its version and its log.')}
        ${group('ARAM Tracker Companion', html`
            ${app.beta ? html`<p class="note">You're a beta tester: new versions reach you first. Tell us what breaks.</p>` : ''}
            <p class="quiet">${app.updateReady ? `${app.updateReady} is ${app.canInstallUpdate ? 'ready to install' : 'out'}.` : 'Up to date.'}</p>
            <p class="actions">
                ${app.updateReady ? html`<button type="button" class="button primary" data-do="installUpdate">${icon('arrow-down-tray')}${app.canInstallUpdate ? `Update to ${app.updateReady}` : `Download ${app.updateReady}`}</button>` : ''}
                <button type="button" class="button" data-do="openLogs">Log files</button>
            </p>`, pill(app.beta ? `Beta ${app.version}` : app.version))}
        ${you.canReport ? group('', html`
            <div class="setting still">
                <span><b>Report a problem</b><small>Or send an idea, with a picture of the window and the log if you like.</small></span>
                <button type="button" class="button" data-do="report">Write</button>
            </div>`) : ''}
        <p class="quiet">It only reads from the League client and changes nothing in it. ARAM Tracker isn't endorsed by Riot Games.</p>`;
};

const SECTION_VIEWS = { general, account, games, pick, ingame: inGame, notifications, discord, about };

// A section from a part of the window that isn't in every build, before About.
export function addSettingsSection(key, label, view) {
    if (SECTION_VIEWS[key]) return;
    SECTIONS.splice(SECTIONS.findIndex(([k]) => k === 'about'), 0, [key, label]);
    SECTION_VIEWS[key] = view;
}

export function settingsView(state, ui) {
    const { account: you, now } = state;
    const player = now?.player;
    const open = sectionOf(ui);

    return html`
        <div class="view settings">
            <nav class="set-nav" aria-label="Settings">
                <button type="button" class="set-me${open === 'account' ? ' on' : ''}" data-do="settingsTab" data-tab="account">
                    ${avatar({ iconId: player?.iconId, level: player?.level, metal: player?.metal, size: 40, plate: false })}
                    <span><b>${you.linked ? player?.gameName ?? nameOf(you.accounts[0] ?? 'Connected') : 'Not connected'}</b><small>${you.linked ? 'ARAM Tracker account' : 'Connect your account'}</small></span>
                </button>
                ${SECTIONS.map(([key, label]) => html`<button type="button" class="${open === key ? 'on' : ''}" data-do="settingsTab" data-tab="${key}" data-key="set-tab-${key}" aria-current="${open === key ? 'page' : 'false'}">${label}</button>`)}
            </nav>
            <div class="set-page" data-key="set-page-${open}">
                ${SECTION_VIEWS[open](state, ui)}
            </div>
        </div>`;
}

// ---- The minimal app

// What the minimal app is doing, in a word and a line: League, and whether games are sent.
function minimalStatus(state) {
    const { league, sending, account } = state;
    if (!sending.on) return { dot: 'bad', big: 'Paused', text: 'Games aren\'t sent while sending is off.' };
    if (league.status === 'notRunning') return { dot: 'off', big: 'Waiting for League', text: 'Games are sent as they end, once League is open.' };
    if (league.status === 'connecting') return { dot: 'wait', big: 'League is starting', text: 'One moment.' };
    const kept = account.linked ? 'It\'s sent when the game ends.' : 'It\'s kept here until you connect.';
    if (league.phase === 'ChampSelect') return { dot: 'live', big: 'In champion select', text: kept };
    if (['GameStart', 'InProgress', 'Reconnect'].includes(league.phase)) return { dot: 'live', big: 'In a game', text: kept };
    return { dot: 'live', big: 'Ready', text: account.linked ? 'Your games are sent as they end.' : 'Your games are kept here until you connect.' };
}

// The minimal app's one page: how the sending goes, the account, and the few switches the app itself needs.
export function minimalView(state, ui) {
    const { account, sending, app } = state;
    const now = minimalStatus(state);

    return html`
        <div class="view minimal">
            <section class="mini-status" data-key="mini-status">
                <p><i class="dot ${now.dot}"></i>${now.big}</p>
                <small>${now.text}</small>
                ${sending.problem ? html`<p class="error">${sending.problem}</p>` : ''}
            </section>

            <section class="card">
                <header><h3>Account</h3>${account.linked ? pill('Connected', { dot: 'live' }) : ''}</header>
                ${account.linked ? html`
                    <p class="quiet">${account.accounts.length ? account.accounts.map(nameOf).join(', ') : 'Connected to ARAM Tracker'}</p>
                    <p class="actions"><button type="button" class="button" data-do="openWebsite">Open ARAM Tracker${icon('arrow-top-right-on-square')}</button></p>` : html`
                    <p class="quiet">Connect your ARAM Tracker account to send your games. It opens ARAM Tracker, where you confirm while signed in with Riot.</p>
                    ${connect(state, ui)}`}
            </section>

            <section class="card">
                <header><h3>Your games</h3>${pill(sending.on ? 'Sending' : 'Off', { dot: sending.on ? 'live' : 'bad' })}</header>
                <label class="setting">
                    <span><b>Send finished games</b><small>${sending.aram ? 'Mayhem and ARAM games, as they end.' : 'Mayhem games, as they end.'}</small></span>
                    <input type="checkbox" role="switch" data-sending ${sending.on ? html`checked` : ''}><i class="switch"></i>
                </label>
                <p class="quiet">${sending.waiting ? `${plural(sending.waiting, 'game')} waiting to be sent. ` : ''}${sending.held ? `${plural(sending.held, 'game')} from an account that isn't linked. ` : ''}${sending.lastSentAt ? `Last one sent ${ago(sending.lastSentAt)}.` : 'None sent from this PC yet.'}</p>
                <button type="button" class="button" data-do="rescan">${icon('arrow-path')}Check recent games again</button>
            </section>

            <section class="card">
                <header><h3>This app</h3>${pill(app.beta ? `Beta ${app.version}` : app.version)}</header>
                ${toggle(state, 'startWithWindows', 'Start with Windows', 'In the tray, so no game is missed.')}
                ${toggle(state, 'closeToTray', 'Keep running when closed', 'Closing the window leaves it in the tray.')}
                ${toggle(state, 'autoUpdate', 'Update by itself', 'Between games, after checking that the file is signed.')}
                <p class="actions">
                    ${app.updateReady ? html`<button type="button" class="button primary" data-do="installUpdate">${icon('arrow-down-tray')}${app.canInstallUpdate ? `Update to ${app.updateReady}` : `Download ${app.updateReady}`}</button>` : ''}
                    <button type="button" class="button" data-do="openLogs">Log files</button>
                </p>
            </section>

            <section class="card">
                <header><h3>The full app</h3></header>
                <p class="quiet">Builds in champion select and over the game, your month, friends, notifications and more. Your settings for it are kept.</p>
                <p class="actions"><button type="button" class="button" data-do="layout" data-layout="full">Switch to the full app</button></p>
            </section>
        </div>`;
}

// ---- The first time

// The full app, or the minimal one for players with other League apps: picked once and changed later in Settings.
const LAYOUTS = [
    ['full', 'Full app', 'Builds in champion select and over the game, your month, friends, notifications and more.'],
    ['minimal', 'Minimal', 'A small window that sends your games and stays out of the way. Best beside other League apps.'],
];

const layouts = (ui) => html`
    <div class="how-much" role="radiogroup" aria-label="Which app">${LAYOUTS.map(([value, label, about]) => html`
        <button type="button" role="radio" class="${ui.layout === value ? 'on' : ''}" aria-checked="${ui.layout === value ? 'true' : 'false'}" data-do="pickLayout" data-value="${value}" data-key="layout-${value}"><b>${label}</b><small>${about}</small></button>`)}
    </div>`;

export function welcomeView(state, ui) {
    const { account } = state;

    return html`
        <div class="view welcome">
            <div class="scene">${art({ alias: 'Ashe' }, 0)}<div class="shade"></div></div>
            <div class="headline">
                ${account.linked ? html`
                    <h1>You're in<span>${nameOf(account.accounts[0] ?? '') || 'Connected'}.</span></h1>
                    <p class="lead">Leave this running. Pick the full app, or a minimal one that only sends your games: you can change it in Settings.</p>
                    <label class="setting"><span><b>Start with Windows</b><small>In the tray, so no game is missed.</small></span><input type="checkbox" role="switch" data-welcome-start ${ui.startWithWindows ? html`checked` : ''}><i class="switch"></i></label>
                    ${layouts(ui)}
                    <p class="actions"><button type="button" class="button primary" data-do="finishSetup">Start</button></p>` : html`
                    <h1>Play ARAM.<span>It keeps score.</span></h1>
                    <p class="lead">Builds come up in champion select straight away, and augments in Mayhem. Connect your ARAM Tracker account to send your games and see your month, quests and friends: it opens ARAM Tracker, where you confirm while signed in with Riot.</p>
                    ${layouts(ui)}
                    ${connect(state, ui, html`<button type="button" class="button quiet" data-do="finishSetup">Not now</button>`)}`}
            </div>
        </div>`;
}
