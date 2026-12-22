// A whole evening as one picture, to paste in a chat: what it came to, the climb game by game, and the best game's art.
// It's drawn at any size and copied at 1600 pixels wide, so everything in it is measured in its own width.
import { html } from './dom.js';
import { icon } from './icons.js';
import { art, climb, copyLabel, dayName, evenings, logo, momentLabel, momentWeight, number, plural, signed, tonight } from './parts.js';

// The evening's moment worth telling: a triple kill or better, or a run of kills. First blood alone isn't.
function bestMoment(games) {
    const all = games.flatMap(g => (g.moments ?? []).map(m => ({ ...m, champion: g.champion })));
    const best = all.sort((a, b) => momentWeight(b) - momentWeight(a))[0];
    return best && momentWeight(best) >= 40 ? best : null;
}

// The evening that was asked for: the one going on, or one from the list of games by its first.
function runOf(state, ui) {
    if (ui.poster === 'tonight') return state.evening.live ? state.evening.games : null;
    return evenings(state.games ?? []).find(run => run[0].matchId === ui.poster) ?? null;
}

export function poster(state, ui) {
    const run = ui.poster ? runOf(state, ui) : null;
    const games = (run ?? []).filter(g => !g.remake);
    const counted = games.filter(g => g.points !== null);
    if (counted.length === 0) return '';

    const best = counted.reduce((top, g) => (g.points > top.points ? g : top));
    const points = counted.reduce((sum, g) => sum + g.points, 0);
    const month = state.now?.month;
    const live = state.evening.live && state.evening.games[0]?.matchId === run[0].matchId;
    const moved = live && month?.evening && month.rank ? [month.evening.fromRank, month.rank] : null;
    const season = state.now?.season?.name ?? 'the month';
    const moment = bestMoment(games);

    return html`
        <div class="over" data-key="over">
            <button type="button" class="backdrop" data-do="closePoster" aria-label="Close"></button>
            <figure class="poster" data-poster>
                <div class="half">${art(best.champion)}</div>
                <i class="slant"></i>
                <p class="mark">${logo()}<b>ARAM Tracker</b><span>${state.now?.player?.gameName ?? ''}</span></p>
                <div class="sum">
                    <h3>${live ? tonight() : dayName(run[0].at)}</h3>
                    <p class="total">${signed(points)}</p>
                    <p class="said"><b>${plural(games.length, `${state.mode.label} game`)}, ${number(games.filter(g => g.win).length)} won.</b>${moved ? html`<b>${moved[1] < moved[0] ? `#${moved[0]} to #${moved[1]}` : `#${moved[1]}`} in ${season}.</b>` : ''}${moment ? html`<b class="feat">${momentLabel(moment)} on ${moment.champion.name}.</b>` : ''}</p>
                </div>
                <p class="best"><b>${best.champion.name}</b><span>${best.kills} / ${best.deaths} / ${best.assists}, ${signed(best.points)}</span></p>
                ${climb(games, { flat: true })}
            </figure>
            <p class="actions">
                <button type="button" class="button primary" data-do="copyPoster">${icon('clipboard-document')}${copyLabel(ui.copied)}</button>
                <button type="button" class="button" data-do="closePoster">Close</button>
            </p>
        </div>`;
}
