// Queueing with friends: Now opens on the people in the lobby, how it goes together, and the champions it goes best on.
import { html } from './dom.js';
import { solid } from './icons.js';
import { art, avatar, nameOf, number, plural, portrait } from './parts.js';

const WORDS = ['', '', 'two', 'three', 'four', 'five'];

const share = r => (r.wins / Math.max(1, r.games)) * 100;

// Their record against the player's usual, when there's enough of both to mean something.
function against(record, usual) {
    if (record.games < 5 || !usual || usual.games < 10) return '';
    const gap = Math.round(share(record) - share(usual));
    return Math.abs(gap) < 3 ? 'About what you win anyway.' : gap > 0 ? `You win ${gap}% more together than you usually do.` : `You win ${-gap}% less together than you usually do.`;
}

const said = (record, usual) => `${against(record, usual)} It's ${number(record.pointsPerGame)} points a game for you.`.trim();

const form = list => (list?.length ? html`<span class="form" title="Your latest games together, the last one on the right">${list.map(won => html`<i class="dot ${won ? 'good' : 'bad'}"></i>`)}</span>` : '');

function words(state) {
    const { lobby, mode } = state;
    const [first] = lobby.mates;
    const big = lobby.mates.length > 1 ? `The ${WORDS[lobby.mates.length + 1]} of you` : `You and ${nameOf(first.name)}`;

    if (!lobby.loaded) return { big, small: 'One moment.', text: 'Looking up your games together.' };

    if (lobby.mates.length > 1) {
        const r = lobby.party;
        return {
            big,
            small: r ? `${r.wins} of ${r.games} won together.` : 'Your first game like this.',
            text: r ? said(r, lobby.usual) : 'You haven\'t all been on one team before.',
        };
    }

    const r = first.together;
    const other = first.elsewhere;
    return {
        big,
        small: r ? `${r.wins} of ${r.games} won together.` : other ? `Your first ${mode.label} game together.` : 'Your first game together.',
        text: r ? said(r, lobby.usual) : other ? `You've won ${other.wins} of ${other.games} in ${mode.label === 'ARAM' ? 'Mayhem' : 'ARAM'}.` : 'From here on it\'s counted.',
    };
}

// Someone without a champion to draw them with gets one of these.
const STAND_INS = ['Braum', 'Ziggs', 'Bard', 'Lulu', 'Gnar'].map(alias => ({ alias }));

// One picture each, with the slanted line between them.
function slices(state, me) {
    const { mates } = state.lobby;
    const all = [mates[0].pairs[0]?.mine ?? me, ...mates.map(m => m.champion)];

    return html`
        <div class="slices" style="--n:${all.length}">
            ${all.map((champion, i) => html`<div class="slice${i === 0 ? ' first' : ''}${i === all.length - 1 ? ' last' : ''}" style="--i:${i}" data-key="slice-${i}-${champion?.id ?? 'none'}">${art(champion ?? STAND_INS[i])}<div class="shade"></div></div>`)}
        </div>`;
}

const partners = p => (p && p.need - p.have <= 10 ? html`<p class="near">${solid('users')}<span><b>${plural(p.need - p.have, 'more win')}</b> together to ${p.name}</span></p>` : '');

function mate(m, count, loaded) {
    const r = m.together;
    const pairs = m.pairs.slice(0, [3, 3, 2][count] ?? 1);

    return html`
        <section class="card mate" data-key="mate-${m.name}">
            <header>
                ${avatar({ iconId: m.iconId, level: m.level, metal: m.metal, size: 48 })}
                <h3>${nameOf(m.name)}<small>${!loaded ? '' : m.rank ? `#${m.rank} this month` : m.known ? 'Not played this month' : 'Not on ARAM Tracker yet'}</small></h3>
                ${form(r?.form)}
            </header>
            <p class="record">${r ? html`<b>${r.wins} of ${r.games}</b> won together` : m.elsewhere ? html`<b>${m.elsewhere.wins} of ${m.elsewhere.games}</b> won in the other mode` : loaded ? html`<b>New</b> to your team` : ''}</p>
            ${pairs.length ? html`
                <div class="pairs">
                    ${pairs.map(p => html`
                        <div>
                            <span class="duo"><span>${portrait(p.mine)}</span><span>${portrait(p.theirs)}</span></span>
                            <p><b>${p.mine.name} and ${p.theirs.name}</b><small>${p.wins} of ${p.games} won, you on ${p.mine.name}</small></p>
                        </div>`)}
                </div>` : ''}
            ${partners(m.partners)}
        </section>`;
}

export function lobbyTop(state, status, me, weather) {
    const { mates } = state.lobby;
    const top = words(state);

    return html`
        <section class="versus chase party" data-key="party">
            ${slices(state, me)}
            ${weather}
            <div class="headline">
                <p class="pills">${status}</p>
                <h1>${top.big}<span>${top.small}</span></h1>
                <p class="lead">${top.text}</p>
            </div>
        </section>
        <div class="mates${mates.length === 1 ? ' just-one' : ''}">${mates.map(m => mate(m, mates.length, state.lobby.loaded))}</div>`;
}
