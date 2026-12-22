// What the window shows while a game is played. No scoreboard, the game has one: this is what it doesn't show. Each
// part is a panel the player can turn off, over the game (a narrow panel on top of it) and in the window, each place
// with its own switches, and each says one thing at a glance: what to buy next and what the gold buys, the build, the
// next skill point, what the other team is like, the augments and the goals the game moves.
//
// Builds and skill orders are how players build and level, never a pick, and augments are rated by how often they're
// taken, never by win rate (Riot doesn't allow those). See the website's docs/builds.md.
import { html } from './dom.js';
import { eventPill } from './events.js';
import { icon, solid } from './icons.js';
import { lastGame } from './moments.js';
import { art, augmentIcon, bar, buildOf, chosenStyle, clock, face, item, keysText, nameOf, number, percent, pill, plural, rating, stylesOf } from './parts.js';
import { placesOf, recipeMap, shopFor, targetOf, thenFor } from './shop.js';

// Each panel: its key (the app's InGamePanels), its name, and what it shows, for turning it off and on.
export const PANELS = [
    ['next', 'Next item', 'What it costs from here, and what your gold buys towards it'],
    ['build', 'Build', 'The whole build, ticked off as you finish it'],
    ['skills', 'Skills', 'The next point to spend, and the usual order'],
    ['them', 'Their team', 'What their items hold up against, and what players finish against teams like it'],
    ['augments', 'Augments', 'The ones you took, and the ones taken most with your champion'],
    ['goals', 'Goals', 'The quests and achievements this game moves'],
];

// Panels from parts of the window that aren't in every build (addPanel): each only while the game has its part.
const ADDED = new Set();

// The panels this game can have: augments only in Mayhem, an added one only while the game has it.
export const panelsFor = state => PANELS.filter(([key]) => (key !== 'augments' || state.mode.queueId === 2400) && (!ADDED.has(key) || !!state.playing?.[key]));

// Over the game ("over", the column and the split panels) and in the window each have their own: over the game starts
// with fewer, as a column of every panel is taller than the game. Off is what the app keeps, or what was just pressed
// while the app hasn't said yet.
export const hiddenIn = (state, where) => (where === 'window' ? state.settings.hiddenPanels : state.settings.hiddenOverPanels) ?? [];

export const panelOff = (state, ui, key, where = 'window') => {
    const turned = ui.turning[`${where}:${key}`];
    return turned !== undefined ? !turned : hiddenIn(state, where).includes(key);
};

// How see-through the panels are over the game: the game shows through all of a panel alike. The app keeps how solid
// they are (overOpacity, 100 is solid); the slider says how see-through, as people think of it.
export const seeThroughOf = (state, ui) => ui.seeThrough ?? 100 - (state.settings.overOpacity ?? 100);

// The slider itself, and how far along it is in words. Up to half see-through: past that the panels are hard to read.
export const seeThroughRange = (state, ui) => {
    const value = seeThroughOf(state, ui);
    return html`
        <div class="see-range">
            <input type="range" data-see-through min="0" max="50" step="10" value="${value}" style="--at:${value * 2}%" aria-label="How see-through the panels are over the game">
            <small>${value === 0 ? 'Solid' : `${value}%`}</small>
        </div>`;
};

export const seeThroughSlider = (state, ui) => html`
    <div class="see-through">
        <b>See-through</b>
        ${seeThroughRange(state, ui)}
    </div>`;

// Split out of the column into a window of its own over the game, the same way.
export const panelSplit = (state, ui, key) => (key in ui.splitting ? ui.splitting[key] : (state.settings.loosePanels ?? []).includes(key));

// ---- Small parts

const GUIDE_KINDS = { core: 'Core', boots: 'Boots', then: 'Then' };

// Where the panels are being drawn: in the window, in the column over the game ("over"), or alone in a window of its
// own over the game (that panel's key).
let drawingIn = 'window';

export const panel = (key, title, aside, body) => html`
    <section class="ig-panel" data-key="ig-${key}">
        <header><h3>${title}</h3>${aside ? html`<div class="ig-aside">${aside}</div>` : ''}${tools(key)}</header>
        ${body}
    </section>`;

// In the column over the game, a panel can be split out of it to put anywhere. Split out, it has the switches, the way
// back into the column and the button that puts everything away, and its title is what it's dragged by.
const tools = key => (drawingIn === 'over'
    ? html`<button type="button" class="ig-tool icon ig-split-out" data-do="split" data-panel="${key}" title="Split it out, to put anywhere over the game" aria-label="Split it out">${icon('arrows-pointing-out')}</button>`
    : drawingIn === key ? html`
        <span class="ig-loose-tools">
            <button type="button" class="ig-tool icon" data-do="panels" title="Choose what shows" aria-label="Choose what shows">${icon('adjustments-horizontal')}</button>
            <button type="button" class="ig-tool icon" data-do="split" data-panel="${key}" title="Back into the column" aria-label="Back into the column">${icon('arrows-pointing-in')}</button>
            <button type="button" class="ig-tool icon" data-do="over" title="Put away" aria-label="Put away">${icon('x-mark')}</button>
        </span>` : '');

export const quiet = text => html`<p class="ig-quiet">${text}</p>`;

const ability = (guide, letter, name = 'ability') => {
    const known = guide?.abilities?.[letter];
    return html`<span class="${name}" title="${known ? `${letter}: ${known.name}` : letter}">${known?.icon ? html`<img src="${known.icon}" alt="">` : ''}<i>${letter}</i></span>`;
};

// Everything the panels share, worked out once: the items the player has, the build in the style that's shown, its
// places with the next one, and the prices from Data Dragon.
function gameOf(state, ui) {
    const { playing } = state;
    const owned = playing.items.map(Number);
    const style = chosenStyle(playing.guide, playing.style, ui.style);
    const best = buildOf(playing.guide, style);
    // A website from before the guide has only a most played build: its items in order, each a place of its own.
    const places = best?.places ?? (best?.items ?? []).map(one => ({ kind: 'then', options: [one] }));
    const { shown, next } = placesOf(places, owned);

    return { playing, owned, style, best, places, shown, next, recipes: recipeMap(playing.recipes), name: playing.me?.name ?? 'this champion' };
}

// ---- Next item: the next place of the build, what's left to pay for it and what the gold buys towards it. At the
// start, what players start with.

function startLine(game) {
    const start = game.style?.start;
    if (!start?.items?.length) return '';
    const bought = game.owned.some(id => start.items.some(i => i.id === id) || (game.recipes.get(id)?.gold ?? 0) > 0);
    if (bought || game.playing.gameTime > 150) return '';

    return html`
        <div class="ig-start" data-key="ig-start" title="${start.items.map(i => `${i.count} × ${i.name}`).join(', ')}">
            <span class="ig-label">Start</span>
            <span class="ig-items">${start.items.map(i => html`<span class="ig-count">${item(i.id, i.name)}${i.count > 1 ? html`<i>${i.count}</i>` : ''}</span>`)}</span>
            <small>${percent(start.share)} of ${game.style.label} players</small>
        </div>`;
}

// The gold bar: what the parts the player has paid for, then the gold they have, of the item's whole price.
function goldBar(deal, gold) {
    const whole = Math.max(1, deal.gold);
    const paid = Math.min(1, deal.paid / whole);
    const have = typeof gold === 'number' ? Math.min(1 - paid, gold / whole) : 0;

    return html`<span class="ig-gold" title="${number(deal.paid)} paid with parts you have, ${typeof gold === 'number' ? `${number(gold)} gold on you, ` : ''}${number(deal.gold)} in all"><i class="paid" style="width:${(paid * 100).toFixed(1)}%"></i><i class="have" style="width:${(have * 100).toFixed(1)}%"></i></span>`;
}

// Then is what's left after it and what that buys towards the item after it, when the gold covers this one.
function buyLine(deal, gold, then) {
    if (typeof gold !== 'number') return '';
    if (deal.enough) {
        const more = !then ? '' : then.enough ? html` and <b>${then.item}</b> after it` : html`, and the ${number(then.spare)} left buys <b>${then.buy.name}</b> towards ${then.item}`;
        return html`<p class="ig-buy enough">${solid('check-circle')}<span>Your <b>${number(gold)}</b> gold covers it${more}.</span></p>`;
    }
    if (deal.buy) return html`<p class="ig-buy">${item(deal.buy.id, deal.buy.name)}<span>Your <b>${number(gold)}</b> gold buys <b>${deal.buy.name}</b>, ${number(deal.buy.cost)}.</span></p>`;
    if (deal.cheapest) return html`<p class="ig-buy short">${item(deal.cheapest.id, deal.cheapest.name)}<span><b>${deal.cheapest.name}</b> is the first part, ${number(deal.cheapest.cost)}. You have ${number(gold)}.</span></p>`;
    return '';
}

function nextPanel(game) {
    const { playing, shown, next, owned, recipes } = game;
    const start = startLine(game);

    if (!playing.guide || !shown.length) return panel('next', 'Next item', '', quiet(`No build for ${game.name} yet. It comes from ARAM Tracker once enough games are in.`));

    if (next < 0) {
        return panel('next', 'Next item', html`<span>${shown.length} of ${shown.length}</span>`, html`
            <p class="ig-done">${solid('check-circle')}<span><b>Your build is done.</b><small>Every place in it has one of the items players finish there.</small></span></p>`);
    }

    const at = shown[next];
    const target = targetOf(at.place.options, owned, recipes);
    const deal = shopFor(target.id, owned, playing.gold ?? null, recipes);
    const share = at.place.options.find(o => o.id === target.id)?.share;
    const others = at.place.options.filter(o => o.id !== target.id).slice(0, 3);
    const name = target.name ?? deal?.name ?? 'The next item';

    return panel('next', 'Next item', html`<span>${GUIDE_KINDS[at.kind]}, ${next + 1} of ${shown.length}</span>`, html`
        ${start}
        <div class="ig-next" data-key="ig-next-${target.id}">
            ${item(target.id, name, 'item ig-big')}
            <div>
                <b>${name}</b>
                ${deal ? html`
                    <small>${deal.enough ? 'You can finish it now' : html`<b>${number(deal.left)}</b> gold to go${deal.paid ? html`, ${number(deal.paid)} paid` : ''}`}</small>
                    ${goldBar(deal, playing.gold)}` : html`<small>${share ? `${percent(share)} of players finish it here` : 'Next in the build'}</small>`}
            </div>
        </div>
        ${deal ? buyLine(deal, playing.gold, thenFor(game.places, deal, playing.gold, recipes)) : ''}
        ${others.length ? html`<p class="ig-or" title="${others.map(o => `${o.name}, ${percent(o.share)}`).join('. ')}"><span>Or players finish</span>${others.map(o => html`<span class="ig-alt">${item(o.id, o.name)}<small>${percent(o.share)}</small></span>`)}</p>` : ''}`);
}

// ---- Build: every place, ticked off. Over each run of the same kind, what it is.

function styleChips(guide, style) {
    const styles = stylesOf(guide);
    return styles.length > 1
        ? html`<span class="ig-styles">${styles.slice(0, 4).map(s => html`<button type="button" class="${s.key === style?.key ? 'on' : ''}" data-do="style" data-style="${s.key}" title="${s.label}: ${percent(s.share)} of builds">${s.label}</button>`)}</span>`
        : '';
}

function buildPanel(game) {
    const { playing, shown, next, style, best } = game;
    if (!playing.guide || !shown.length) return '';

    const runs = [];
    shown.forEach((s, i) => (runs.length && runs.at(-1).kind === s.kind ? runs.at(-1).n++ : runs.push({ kind: s.kind, at: i, n: 1 })));
    const advised = playing.style && style?.key === playing.style.key && stylesOf(playing.guide).length > 1 ? playing.style.reason : null;

    return panel('build', 'Build', styleChips(playing.guide, style), html`
        <div class="ig-path" style="--n:${shown.length}">
            ${best?.places ? runs.map(run => html`<small class="ig-run" style="grid-column:${run.at + 1} / span ${run.n}">${GUIDE_KINDS[run.kind]}</small>`) : ''}
            ${shown.map((s, i) => html`
                <span class="ig-slot${s.done ? ' done' : ''}${i === next ? ' next' : ''}" style="grid-column:${i + 1}" title="${s.one.name ?? GUIDE_KINDS[s.kind]}${s.others.length ? `. Or ${s.others.map(o => `${o.name} (${percent(o.share)})`).join(', ')}` : ''}">
                    ${item(s.one.id, s.one.name ?? '')}
                    ${s.done ? html`<i class="tick">${icon('check')}</i>` : ''}
                    <em>${s.one.name ?? GUIDE_KINDS[s.kind]}</em>
                </span>`)}
        </div>
        ${advised ? html`<p class="ig-note">${advised}</p>` : ''}`);
}

// ---- Skills: the point to spend now, and the usual path a level at a time.

// The point to spend now: R when one is open, else the path's ability at this point while it can take one, else the
// first in the order players max them that can. A basic ability takes a point every other level, five in all.
export function nextSkill(skills, now) {
    if (!skills?.order?.length || !now) return null;
    const have = { Q: now.q, W: now.w, E: now.e, R: now.r };
    const spent = have.Q + have.W + have.E + have.R;
    if (now.level <= spent) return null;

    if (have.R < [6, 11, 16].filter(level => now.level >= level).length) return 'R';
    const open = letter => letter !== 'R' && have[letter] < 5 && have[letter] < Math.ceil(now.level / 2);
    const want = skills.path?.[spent];

    return want && open(want) ? want : skills.order.find(open) ?? null;
}

function skillsPanel(game) {
    const { playing, style } = game;
    const skills = style?.skills;
    if (!skills?.order?.length) return '';

    const now = playing.skills;
    const spent = now ? now.q + now.w + now.e + now.r : 0;
    const next = nextSkill(skills, now);
    const coming = !next && skills.path?.[spent];
    const guide = playing.guide;

    return panel('skills', 'Skills', html`<span class="ig-max" title="Players max ${skills.order.join(', then ')}">Max ${skills.order.map((letter, i) => html`${i ? html`<i>›</i>` : ''}${ability(guide, letter, 'ability small')}`)}</span>`, html`
        ${next ? html`
            <p class="ig-point now" data-key="ig-point">${ability(guide, next)}<span><b>Next point: ${next}</b><small>${guide?.abilities?.[next]?.name ?? ''}</small></span></p>` : coming ? html`
            <p class="ig-point" data-key="ig-point">${ability(guide, coming)}<span><b>Level ${spent + 1}: ${coming}</b><small>${guide?.abilities?.[coming]?.name ?? ''}</small></span></p>` : ''}
        ${skills.path?.length ? html`
            <ol class="ig-levels" style="--n:${skills.path.length}">${skills.path.map((letter, i) => html`<li class="${letter === 'R' ? 'ult' : ''}${now && i < spent ? ' done' : ''}${i === spent && (next ?? coming) === letter ? ' next' : ''}" title="Level ${i + 1}: ${letter}">${letter}</li>`)}</ol>` : ''}`);
}

// ---- Their team: what kind of team it is, what their items give them against physical and magic damage, and what
// players finish more in games like this one (against teams like it, and after the augments taken).

const FACING = { magic: 'Mostly magic damage', physical: 'Mostly physical damage', tanky: 'Tanky' };

// A player builds armor or magic resist with this much of it from items: more than a pair of boots gives.
const BUILDS_IT = 30;

// What their items give them against physical and magic damage, said in words, with the faces of the ones who build
// it, and the totals. Three of five building it is a lot.
export function defenceLine(theirs) {
    const armor = theirs.players.filter(p => p.armor >= BUILDS_IT);
    const resist = theirs.players.filter(p => p.magicResist >= BUILDS_IT);
    const of = theirs.players.length;
    const lots = list => list.length >= 3;

    if (lots(armor) && lots(resist)) return { text: `Armor and magic resist: ${armor.length} and ${resist.length} of ${of} build them`, who: [...new Set([...armor, ...resist])] };
    if (lots(armor)) return { text: `Lots of armor: ${armor.length} of ${of} build it`, who: armor };
    if (lots(resist)) return { text: `Lots of magic resist: ${resist.length} of ${of} build it`, who: resist };
    if (armor.length || resist.length) {
        const some = [armor.length ? `${armor.length} build${armor.length === 1 ? 's' : ''} armor` : '', resist.length ? `${resist.length} magic resist` : ''].filter(Boolean);
        return { text: `A little so far: ${some.join(', ')}`, who: [...new Set([...armor, ...resist])] };
    }
    return { text: 'Hardly any armor or magic resist yet', who: [] };
}

function defences(theirs) {
    if (!theirs?.players?.length || theirs.armor + theirs.magicResist === 0) return '';
    const { text, who } = defenceLine(theirs);

    return html`
        <div class="ig-defence">
            <p class="ig-armor-line"><b>${text}.</b>${who.length ? html`<span class="ig-builders">${who.map(p => html`<span title="${p.champion.name}: ${number(p.armor)} armor, ${number(p.magicResist)} magic resist from items" data-key="ig-their-${p.champion.id || p.champion.name}">${face(p.champion)}</span>`)}</span>` : ''}</p>
            <p><span class="armor"><i></i>Armor <b>${number(theirs.armor)}</b></span><span class="resist"><i></i>Magic resist <b>${number(theirs.magicResist)}</b></span><small>from items</small></p>
        </div>`;
}

const moreItems = items => (items ?? []).slice(0, 3).map(i => html`
    <span class="ig-more" title="${i.name}: finished in ${percent(i.share)} of these games, ${percent(i.usual)} usually">${item(i.id, i.name)}<span><b>${percent(i.share)}<em>${i.name}</em></b><small>${percent(i.usual)} usually</small></span></span>`);

function themPanel(game) {
    const { playing, style } = game;
    const facing = playing.facing ?? [];
    const taken = new Set((playing.augments?.taken ?? []).map(a => a.id));
    const situations = (playing.guide?.situations ?? []).filter(s => facing.includes(s.key) && s.items?.length);
    // The augments taken last first: a long game takes many, and the newest are the ones still to build for.
    const order = (playing.augments?.taken ?? []).map(a => a.id);
    const after = (style?.augments ?? []).filter(a => taken.has(a.id) && a.items?.length).sort((a, b) => order.indexOf(b.id) - order.indexOf(a.id));
    const kinds = facing.map(key => situations.find(s => s.key === key)?.label ?? FACING[key]).filter(Boolean);
    const rows = [
        ...situations.map(s => html`<div class="ig-row" data-key="ig-against-${s.key}"><p>Against ${s.label.toLowerCase()}</p><div>${moreItems(s.items)}</div></div>`),
        ...after.map(a => html`<div class="ig-row" data-key="ig-after-${a.id}"><p>After ${a.name}</p><div>${moreItems(a.items)}</div></div>`),
    ].slice(0, 3);
    const defence = defences(playing.theirs);

    return panel('them', 'Their team', kinds.length ? html`${kinds.map(k => html`<span class="ig-kind">${k}</span>`)}` : '', html`
        ${defence}
        ${rows.length ? html`<div class="ig-rows"><small class="ig-label">Players finish more in games like this</small>${rows}</div>` : ''}
        ${!defence && !rows.length ? quiet(kinds.length ? 'Nothing players finish much more against teams like this.' : 'Nothing stands out about their team yet.') : ''}`);
}

// ---- Augments (Mayhem): the ones taken, marked here, and the ones players take most with the
// champion, by how often. Inside it, every augment of the mode by its rating, and the list to add one from. It never
// says which to take: the cards it couldn't tell apart are in the order they were on the screen.

const RARITIES = [['prismatic', 'Prismatic'], ['gold', 'Gold'], ['silver', 'Silver']];
const RATINGS = [null, 5, 4, 3, 2, 1];

// Every augment of the mode, a rarity at a time (All), or the ones to add a taken one from (Add). A rating at a time
// in All, best first: ARAM Tracker's 1 to 5 by how often it's taken next to the others of its rarity, never a win rate
// (Riot doesn't allow them for augments). Words look through every rarity.
function augmentList(game, state, ui, mode) {
    const all = mode === 'all';
    const taken = new Set((game.playing.augments?.taken ?? []).map(a => a.id));
    const pool = all ? game.playing.tiers ?? [] : (game.playing.augments?.choices ?? []).filter(a => !taken.has(a.id));
    const words = ui.augmentSearch.trim().toLowerCase();
    const rarity = ui.tierRarity;
    const tier = all ? ui.tierRating : null;
    const ofRarity = pool.filter(a => a.rarity === rarity);
    const order = all ? (a, b) => (b.rating ?? 0) - (a.rating ?? 0) || b.yours - a.yours || a.name.localeCompare(b.name) : (a, b) => a.name.localeCompare(b.name);
    const shown = (words ? pool.filter(a => a.name.toLowerCase().includes(words)) : ofRarity.filter(a => tier === null || (a.rating ?? null) === tier)).sort(order);

    const row = a => (all ? html`
        <div class="ig-aug-row${a.yours ? ' yours' : ''}" data-key="aug-${a.id}" title="${a.text ?? a.name}">
            ${augmentIcon(a)}<span class="ig-aug-name"><b>${a.name}</b>${a.yours ? html`<small>Taken most with ${game.name}</small>` : words ? html`<small>${a.rarity ?? ''}</small>` : ''}</span>
            ${a.rating ? rating(a.rating) : html`<small class="ig-unrated">Not rated</small>`}
        </div>` : html`
        <button type="button" class="ig-aug-row" data-key="pick-${a.id}" data-do="augmentTake" data-id="${a.id}">${augmentIcon(a)}<span class="ig-aug-name"><b>${a.name}</b>${words ? html`<small>${a.rarity ?? ''}</small>` : ''}</span>${icon('plus')}</button>`);

    return html`
        <div class="ig-list" data-key="ig-list-${mode}">
            <div class="ig-rarities" role="tablist">${RARITIES.map(([key, label]) => html`
                <button type="button" role="tab" class="${key}${key === rarity && !words ? ' on' : ''}" aria-selected="${key === rarity ? 'true' : 'false'}" data-do="tierRarity" data-rarity="${key}"><i></i>${label}<small>${pool.filter(a => a.rarity === key).length}</small></button>`)}
            </div>
            ${all ? html`<div class="ig-ratings" role="tablist" aria-label="Rating">${RATINGS.map(value => html`
                <button type="button" role="tab" class="${value === tier && !words ? 'on' : ''}" aria-selected="${value === tier ? 'true' : 'false'}" data-do="tierRating" data-rating="${value ?? ''}" title="${value === null ? 'Every rating' : `Rated ${value} of 5`}">${value ?? 'All'}<small>${value === null ? ofRarity.length : ofRarity.filter(a => a.rating === value).length}</small></button>`)}
            </div>` : ''}
            <label class="search ig-search">${icon('magnifying-glass')}<input type="text" id="augment-search" placeholder="${all ? 'Find one by name' : 'The one you took'}" value="${ui.augmentSearch}" autocomplete="off" spellcheck="false"></label>
            <div class="ig-aug-rows">${shown.map(row)}</div>
            ${shown.length ? '' : quiet(pool.length ? (words ? 'No augment by that name.' : 'None with that rating yet.') : 'The augments haven\'t come from ARAM Tracker yet. Give it a moment.')}
            ${all ? html`<p class="ig-small">Rated 1 to 5 by how often players take it next to the other augments of its rarity.</p>` : ''}
        </div>`;
}

function augmentsPanel(game, state, ui) {
    const { playing } = game;
    // ARAM Tracker's ratings over the game only when the player turned them on (Settings, In game).
    const rated = !!state.settings.augmentRatings;
    const seen = playing.augments;
    const listing = playing.tiers ? 'all' : seen?.choices ? 'add' : null;
    const most = [...(playing.guide?.augments ?? [])].sort((a, b) => b.games - a.games).slice(0, 6);
    const problem = seen?.cantRead
        ? 'Windows can\'t read text on this PC, so add the ones you take.'
        : seen?.cantSee ? 'League is in full screen, where the cards can\'t be read. Use Borderless, or add them.' : null;

    return panel('augments', 'Augments', html`
        ${seen ? html`<button type="button" class="ig-tool${listing === 'add' ? ' on' : ''}" data-do="augmentPicker" data-open="${listing === 'add' ? '' : '1'}" title="Add one you took">${icon('plus')}Add</button>` : ''}
        ${rated ? html`<button type="button" class="ig-tool${listing === 'all' ? ' on' : ''}" data-do="augmentTiers" data-open="${listing === 'all' ? '' : '1'}" title="Every augment, rated 1 to 5 by how often it's taken">${icon('squares-2x2')}Every augment</button>` : ''}`, html`
        ${seen?.unsure?.length ? html`
            <div class="ig-unsure">
                <p><b>Which did you take?</b><small>The cards closed before it could tell.</small></p>
                <div>${seen.unsure.map(a => html`<button type="button" class="chip" data-key="unsure-${a.id}" data-do="augmentTake" data-id="${a.id}">${augmentIcon(a)}<span>${a.name}</span></button>`)}<button type="button" class="link" data-do="augmentNone">None of these</button></div>
            </div>` : ''}
        ${seen?.taken?.length ? html`
            <div class="ig-taken">${seen.taken.map(a => html`<span class="chip" title="${a.name}">${augmentIcon(a)}<span>${a.name}</span><button type="button" class="x" data-key="taken-${a.id}" data-do="augmentRemove" data-id="${a.id}" aria-label="I didn't take ${a.name}">${icon('x-mark')}</button></span>`)}</div>` : seen && !listing ? quiet('None taken yet. Add the ones you take.') : ''}
        ${problem ? html`<p class="ig-quiet problem">${problem}</p>` : ''}
        ${listing ? augmentList(game, state, ui, listing) : most.length ? html`
            <div class="ig-most">
                <small class="ig-label">Taken most with ${game.name}</small>
                ${drawingIn === 'window' ? html`
                <div class="ig-most-rows">${most.map(a => html`
                    <div class="ig-aug-row" data-key="most-${a.id}" title="${a.text ?? a.name}">
                        ${augmentIcon(a)}<span class="ig-aug-name"><b>${a.name}</b><small>Taken in ${plural(a.games, 'game')}</small></span>
                        ${!rated ? '' : a.rating ? rating(a.rating) : html`<small class="ig-unrated">Not rated</small>`}
                    </div>`)}
                </div>` : html`
                <div>${most.map(a => html`<span class="ig-aug" title="${a.name}${rated && a.rating ? `, rated ${a.rating} of 5` : ''}: taken in ${plural(a.games, 'game')}${a.text ? `. ${a.text}` : ''}">${augmentIcon(a)}${rated ? rating(a.rating) : ''}</span>`)}</div>`}
            </div>` : ''}
        ${!seen && !most.length && !listing ? quiet(rated ? 'Every augment has them all, rated 1 to 5 by how often players take each.' : 'The ones taken most with your champion show here.') : ''}`);
}

// ---- Goals: the quests, missions and one-game achievements this game moves, as far as its numbers show.

function goalsPanel(game, state) {
    const { playing } = game;
    if (!playing.goals.length && !playing.eventName) return '';

    return panel('goals', 'Goals', playing.eventName ? eventPill(state, playing.eventName) : '', html`
        ${playing.goals.map(g => {
            const there = g.have >= g.need;
            const unit = g.unit ?? '';
            return html`
                <div class="ig-goal${there ? ' there' : ''}" data-key="ig-goal-${g.name}" title="${g.description ?? g.name}">
                    <p><b>${g.name}</b><span>${there ? html`${solid('check-circle')}Done` : html`${number(g.have)}${unit} <small>of ${number(g.need)}${unit}</small>`}</span></p>
                    ${bar(g.have / Math.max(1, g.need))}
                    <small>${g.description ? `${g.description} · ` : ''}${g.note}</small>
                </div>`;
        })}
        ${!playing.goals.length ? quiet(`${playing.eventName} counts this game.`) : ''}`);
}

const VIEWS = { next: nextPanel, build: buildPanel, skills: skillsPanel, them: themPanel, augments: augmentsPanel, goals: goalsPanel };

// Roughly how tall each panel is, to share them out between columns: a guess from what's in it, never a measure, so
// a panel doesn't jump from one column to another as its numbers change.
const HEIGHT = {
    next: game => 190 + (game.style?.start?.items?.length && game.playing.gameTime <= 150 ? 50 : 0),
    build: () => 130,
    skills: () => 115,
    them: game => 90 + (game.playing.theirs ? 80 : 0) + 70 * Math.min(3, (game.playing.facing?.length ?? 0) + (game.playing.augments?.taken?.length ?? 0)),
    augments: game => 120 + (drawingIn === 'window' ? 44 * Math.max(0, Math.min(6, game.playing.guide?.augments?.length ?? 0) - 1) : 0) + 40 * Math.ceil(((game.playing.augments?.taken?.length ?? 0) + (game.playing.augments?.unsure?.length ? 3 : 0)) / 2)
        + (game.playing.tiers || game.playing.augments?.choices ? 400 : 0),
    goals: game => 50 + 62 * game.playing.goals.length,
};

// A panel from a part of the window that isn't in every build, before the goals: its key (the game's part of the same
// name), its name and what it shows, how it's drawn and roughly how tall it is.
export function addPanel(key, name, about, view, height) {
    if (ADDED.has(key)) return;
    ADDED.add(key);
    PANELS.splice(PANELS.findIndex(([k]) => k === 'goals'), 0, [key, name, about]);
    VIEWS[key] = view;
    HEIGHT[key] = height;
}

// The panels that are on, drawn, with how tall each is about to be. Over the game, not the ones split out of the
// column: they're in windows of their own. One that has nothing to show this game (no skill order yet, say) draws
// nothing.
const panelsOf = (state, ui, over) => {
    const game = gameOf(state, ui);
    return panelsFor(state)
        .filter(([key]) => !panelOff(state, ui, key, over ? 'over' : 'window') && !(over && panelSplit(state, ui, key)))
        .map(([key]) => ({ markup: VIEWS[key](game, state, ui), height: HEIGHT[key](game) }))
        .filter(panel => panel.markup);
};

// A window of one panel split out of the column, over the game: the panel, and its switches when they're open. Until
// there's something to show in it, it says why.
export function loosePanel(state, ui, key) {
    const name = PANELS.find(([known]) => known === key)?.[1] ?? 'Panel';
    const playing = state.stage === 'playing';
    const game = playing ? gameOf(state, ui) : null;
    const off = panelOff(state, ui, key, 'over');

    drawingIn = key;
    const drawn = game && !off && panelsFor(state).some(([known]) => known === key) ? VIEWS[key](game, state, ui) : '';
    const body = drawn || panel(key, name, '', quiet(!playing ? 'Back in the next game.' : off ? 'This panel is off.' : `Nothing here for ${game.name} yet.`));
    drawingIn = 'window';

    return html`<div class="ig-loose" data-key="ig-loose">${body}${panelSwitches(state, ui, 'loose')}</div>`;
}

// As many columns as there's room for, each panel in the shortest so far, so they read in order across and down and
// no column runs on far past the others. Over the game that's one, unless it's made wider.
function columnsOf(panels, room) {
    const count = Math.max(1, Math.min(3, panels.length, Math.floor(room / 330)));
    const columns = Array.from({ length: count }, () => ({ height: 0, panels: [] }));

    for (const panel of panels) {
        const lowest = columns.reduce((low, column) => (column.height < low.height ? column : low));
        lowest.panels.push(panel.markup);
        lowest.height += panel.height;
    }

    return html`<div class="ig-panels" style="--columns:${count}">${columns.map((column, i) => html`<div class="ig-column" data-key="ig-column-${i}">${column.panels}</div>`)}</div>`;
}

// ---- Turning panels off and on

// Each panel on or off, and over the game in the column or split out into a window of its own, to put anywhere on it.
// Over the game it opens under the bar ("over"); in the window, under its button ("window"); in a split panel's own
// window, under the panel ("loose"), which grows to fit it. The window's panels are its own: splitting out is for over
// the game.
export function panelSwitches(state, ui, where = 'over') {
    if (!ui.panels || state.stage !== 'playing' || (where === 'over' && !state.app.over) || (where === 'window' && state.app.over)) return '';
    const place = where === 'window' ? 'window' : 'over';
    const split = place === 'over' ? panelsFor(state).filter(([key]) => panelSplit(state, ui, key)) : [];
    const keys = state.settings.overGame ? keysText(state.settings.overKeys) : null;

    return html`
        <div class="ig-switcher ${where}" data-key="ig-switcher">
            ${where === 'loose' ? '' : html`<button type="button" class="ig-backdrop" data-do="panels" aria-label="Close"></button>`}
            <section>
                <h4>${place === 'window' ? 'Show in the window' : 'Show over the game'}</h4>
                ${panelsFor(state).map(([key, name, text]) => {
                    const on = !panelOff(state, ui, key, place);
                    const alone = place === 'over' && panelSplit(state, ui, key);
                    return html`
                        <div class="ig-switch-row" data-key="switch-${key}">
                            <button type="button" class="ig-switch${on ? ' on' : ''}" role="switch" aria-checked="${on ? 'true' : 'false'}" data-do="panel" data-panel="${key}" data-where="${place}">
                                <span><b>${name}</b><small>${alone ? 'Split out: in a window of its own over the game' : text}</small></span><i class="switch"></i>
                            </button>
                            ${place === 'over' ? html`<button type="button" class="ig-split${alone ? ' on' : ''}" aria-pressed="${alone ? 'true' : 'false'}" data-do="split" data-panel="${key}" title="${alone ? 'Back into the column' : 'Split it out, to put anywhere over the game'}" aria-label="${alone ? `Put ${name} back into the column` : `Split ${name} out`}" ${on ? '' : html`disabled`}>${icon(alone ? 'arrows-pointing-in' : 'arrows-pointing-out')}</button>` : ''}
                        </div>`;
                })}
                ${place === 'over' ? seeThroughSlider(state, ui) : ''}
                ${split.length ? html`<button type="button" class="link ig-unsplit" data-do="unsplit">${icon('arrows-pointing-in')}Put ${split.length === 1 ? 'it' : split.length === 2 ? 'both' : `all ${split.length}`} back into the column</button>` : ''}
                <p class="ig-small">${place === 'window'
                    ? `Over the game has its own${keys ? `: ${keys} brings it, with its switches on it` : ''}.`
                    : `Split a panel out to drag it anywhere over the game by its title.${keys ? ` ${keys} brings them all and puts them away.` : ''}`}</p>
            </section>
        </div>`;
}

const switchesButton = (ui, label = false) => html`
    <button type="button" class="ig-switches${ui.panels ? ' on' : ''}${label ? ' labelled' : ''}" data-do="panels" title="Choose what shows" aria-label="Choose what shows">${icon('adjustments-horizontal')}${label ? html`<span>Panels</span>` : ''}</button>`;

// The bar over the game, after the logo: the champion's art for colour, its name and the switches.
export const overBar = (state, ui) => {
    const me = state.playing?.me;
    return html`
        ${me ? html`<span class="ig-band">${art(me, state.playing.mySkin)}</span>` : ''}
        ${me ? html`<b class="ig-who">${me.name}</b>` : ''}
        <span class="space"></span>
        ${state.stage === 'playing' ? switchesButton(ui) : ''}`;
};

// Over is the narrow panel over the game: only the panels. In the window there's room for the heading too.
export function playingView(state, ui, { over = false } = {}) {
    const { playing } = state;
    drawingIn = over ? 'over' : 'window';
    const panels = panelsOf(state, ui, over);
    drawingIn = 'window';
    const month = state.now?.month;
    const above = month?.rows?.[month.rows.findIndex(r => r.you) - 1];
    const gap = above ? Math.ceil(above.points - month.points) : null;
    const worthIt = playing.me ? ui.expected(playing.me.id) : null;

    const stake = month?.rank === 1 ? 'You\'re first. Keep it that way.'
        : gap === null ? null
        : worthIt !== null && gap <= worthIt ? `A usual game on ${playing.me.name} takes you past ${nameOf(above.name)}.`
        : `${number(gap)} points to #${above.rank}, ${nameOf(above.name)}.`;

    // The room the panels have: the window's width, less its sides in the window (as --side has them).
    const room = over ? window.innerWidth - 16 : window.innerWidth - 2 * Math.min(52, Math.max(20, window.innerWidth * 0.032));
    const shown = panels.length ? columnsOf(panels, room) : html`<p class="ig-off">${icon('eye-slash')}<span>${over && panelsFor(state).some(([key]) => !panelOff(state, ui, key, 'over')) ? 'Every panel is split out, in a window of its own.' : 'Every panel is off.'}</span><button type="button" class="link" data-do="panels">Choose what shows</button></p>`;

    return over ? html`
        <div class="view ingame ig-over">${shown}</div>` : html`
        <div class="view ingame playing">
            <div class="scene">${art(playing.me, playing.mySkin)}<div class="shade"></div></div>
            <header class="heading">
                <p class="pills">${pill(playing.started ? html`<span data-clock="${playing.gameTime}">${clock(playing.gameTime)}</span>` : 'Loading', { dot: 'live' })}${eventPill(state, playing.eventName)}</p>
                <h1>${playing.me?.name ?? 'Good luck'}.</h1>
                ${stake ? html`<p class="lead">${stake}</p>` : ''}
                <div class="ig-keys">${state.settings.overGame ? html`<span class="quiet">${keysText(state.settings.overKeys)} brings this over the game.</span>` : ''}${switchesButton(ui, true)}${panelSwitches(state, ui, 'window')}</div>
                ${lastGame(state)}
            </header>
            ${shown}
        </div>`;
}
