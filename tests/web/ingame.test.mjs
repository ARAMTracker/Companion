// The in-game panels (Web/ingame.js), drawn from a game's state the way the app sends it: what each says, which show
// where, and the list of every augment. Run by WebPageTests with node --test.
import assert from 'node:assert/strict';
import { beforeEach, describe, it } from 'node:test';
import { defenceLine, loosePanel, nextSkill, panelSwitches, playingView } from '../../src/AramTrackerCompanion/Web/ingame.js';
import { useVersion } from '../../src/AramTrackerCompanion/Web/parts.js';
import { RECIPES } from './items.mjs';

useVersion('16.24.1');

const option = (id, name, share) => ({ id, name, icon: null, games: 10, share, winRate: null });
const place = (kind, ...options) => ({ place: 1, core: kind === 'core', games: 40, kind, options, ...(kind === 'boots' ? { also: [3158, 3111] } : {}) });

// Lux's guide: Luden's Echo (or Stormsurge), Malignance, boots, Rabadon's, then Zhonya's and Morellonomicon.
const GUIDE = {
    championId: 99,
    url: null,
    patchNames: ['26.24'],
    augments: [],
    situations: [],
    abilities: { Q: { slot: 'Q', name: 'Light Binding', icon: null }, W: { slot: 'W', name: 'Prismatic Barrier', icon: null }, E: { slot: 'E', name: 'Lucent Singularity', icon: null }, R: { slot: 'R', name: 'Final Spark', icon: null } },
    sets: [{
        key: 'ap',
        label: 'AP',
        share: 90,
        core: { games: 40, share: 60, winRate: 54 },
        places: [
            place('core', option(6655, "Luden's Echo", 62), option(4646, 'Stormsurge', 24)),
            place('core', option(3118, 'Malignance', 80)),
            place('boots', option(3020, "Sorcerer's Shoes", 70)),
            place('core', option(3089, "Rabadon's Deathcap", 66)),
            place('then', option(3157, "Zhonya's Hourglass", 40)),
            place('then', option(3165, 'Morellonomicon', 30)),
        ],
        augments: [],
    }],
};

function stateWith(playing = {}, { over = true, queueId = 2400, hidden = [], loose = [] } = {}) {
    return {
        stage: 'playing',
        mode: { queueId, key: queueId === 2400 ? 'mayhem' : 'aram', label: queueId === 2400 ? 'Mayhem' : 'ARAM' },
        app: { over },
        // The hidden ones are the place's being drawn: over the game and in the window each have their own.
        settings: { hiddenPanels: hidden, hiddenOverPanels: hidden, loosePanels: loose, overGame: true, overKeys: 'Ctrl+Shift+Space' },
        now: null,
        event: null,
        last: null,
        playing: {
            started: true,
            gameTime: 600,
            me: { id: 99, alias: 'Lux', name: 'Lux' },
            mySkin: 0,
            items: [],
            gold: 1400,
            guide: structuredClone(GUIDE),
            style: null,
            goals: [{ name: 'Helping hand', description: 'Get 60 assists', kind: 'quest', have: 58, need: 60, note: '+20 this game', unit: null }],
            eventName: null,
            augments: null,
            tiers: null,
            facing: [],
            skills: null,
            recipes: RECIPES,
            theirs: null,
            ...playing,
        },
    };
}

let ui;
beforeEach(() => {
    globalThis.window = { innerWidth: 330 };
    ui = { style: null, turning: {}, splitting: {}, panels: false, tierRarity: 'prismatic', tierRating: null, augmentSearch: '', expected: () => null };
});

const drawn = (state, options = { over: state.app.over }) => playingView(state, ui, options).text;
const panels = markup => [...markup.matchAll(/data-key="ig-(next|build|skills|them|augments|goals)"/g)].map(match => match[1]);

describe('the next item', () => {
    it('says what it costs from here and what the gold on hand buys towards it', () => {
        const markup = drawn(stateWith({ items: [], gold: 1400 }));
        assert.match(markup, /Luden&#39;s Echo/);
        assert.match(markup, /<b>2,750<\/b> gold to go/);
        assert.match(markup, /Your <b>1,400<\/b> gold buys <b>Lost Chapter<\/b>, 1,200\./);
    });

    it('says what is left of the gold after it buys towards the item after it', () => {
        const markup = drawn(stateWith({ items: [3802], gold: 2000 }));
        assert.match(markup, /Your <b>2,000<\/b> gold covers it, and the 450 left buys <b>Amplifying Tome<\/b> towards Malignance\./);
    });

    it('says when the build is done', () => {
        const markup = drawn(stateWith({ items: [6655, 3118, 3020, 3089, 3157, 3165] }));
        assert.match(markup, /Your build is done\./);
    });

    it('goes by what the player finished at a place instead', () => {
        // Stormsurge fills the first place, so Malignance is next.
        const markup = drawn(stateWith({ items: [4646], gold: 0 }));
        assert.match(markup, /data-key="ig-next-3118"/);
    });
});

describe('the next skill point', () => {
    const skills = { order: ['Q', 'E', 'W'], path: 'QEWQQRQEQERQEEWRWW'.split(''), games: 80, share: 70, winRate: 55 };

    it('is the ultimate when one is open, else the path\'s ability while it can take one', () => {
        assert.equal(nextSkill(skills, { level: 6, q: 3, w: 1, e: 1, r: 0 }), 'R');
        assert.equal(nextSkill(skills, { level: 4, q: 1, w: 1, e: 1, r: 0 }), 'Q');
        assert.equal(nextSkill(skills, { level: 5, q: 3, w: 1, e: 0, r: 0 }), 'E');
        // No point to spend.
        assert.equal(nextSkill(skills, { level: 5, q: 3, w: 1, e: 1, r: 0 }), null);
    });

    it('shows in its panel, which isn\'t there without a skill order', () => {
        const state = stateWith({ skills: { level: 6, q: 3, w: 1, e: 1, r: 0 } });
        assert.ok(!panels(drawn(state)).includes('skills'));
        state.playing.guide.sets[0].skills = skills;
        assert.match(drawn(state), /Next point: R/);
    });
});

describe('which panels show where', () => {
    it('leaves out the ones turned off', () => {
        assert.deepEqual(panels(drawn(stateWith({}, { hidden: ['them', 'goals'] }))), ['next', 'build', 'augments']);
    });

    it('has augments only in Mayhem', () => {
        assert.ok(!panels(drawn(stateWith({}, { queueId: 450 }))).includes('augments'));
    });

    it('takes a split panel out of the column over the game, and keeps it in the window', () => {
        assert.ok(!panels(drawn(stateWith({}, { loose: ['next'] }))).includes('next'));
        assert.ok(panels(drawn(stateWith({}, { over: false, loose: ['next'] }))).includes('next'));
    });

    it('draws a split panel alone in its own window, with its tools, or says why it\'s empty', () => {
        const alone = loosePanel(stateWith({}, { loose: ['next'] }), ui, 'next').text;
        assert.deepEqual(panels(alone), ['next']);
        assert.match(alone, /data-do="split" data-panel="next"/);
        assert.match(loosePanel(stateWith({}, { hidden: ['next'], loose: ['next'] }), ui, 'next').text, /This panel is off\./);
    });

    it('lays them out in as many columns as there\'s room for', () => {
        assert.match(drawn(stateWith()), /--columns:1/);
        globalThis.window.innerWidth = 1320;
        assert.match(drawn(stateWith(), { over: false }), /--columns:3/);
    });

    it('has its own panels over the game and in the window, with splitting only over the game', () => {
        const state = stateWith({}, { over: false });
        state.settings.hiddenPanels = [];
        state.settings.hiddenOverPanels = ['build', 'goals'];

        assert.deepEqual(panels(drawn(state, { over: true })), ['next', 'them', 'augments']);
        assert.deepEqual(panels(drawn(state, { over: false })), ['next', 'build', 'them', 'augments', 'goals']);

        ui.panels = true;
        const switches = panelSwitches(state, ui, 'window').text;
        assert.match(switches, /data-do="panel" data-panel="build" data-where="window"/);
        assert.doesNotMatch(switches, /data-do="split"/);
        assert.match(switches, /Show in the window/);
    });

    it('has a switch and a way to split each panel this game has', () => {
        ui.panels = true;
        const switches = panelSwitches(stateWith({}, { queueId: 450 }), ui).text;
        assert.match(switches, /data-key="switch-next"/);
        assert.match(switches, /data-do="split" data-panel="next"/);
        assert.doesNotMatch(switches, /switch-augments/);
    });

    it('has how see-through they are over the game, as the app keeps it or as it\'s being moved, and not in the window', () => {
        ui.panels = true;
        const state = stateWith();
        state.settings.overOpacity = 70;

        assert.match(panelSwitches(state, ui).text, /data-see-through min="0" max="50" step="10" value="30"[^>]*>\s*<small>30%<\/small>/);
        ui.seeThrough = 0;
        assert.match(panelSwitches(state, ui).text, /value="0"[^>]*>\s*<small>Solid<\/small>/);

        state.app.over = false;
        assert.doesNotMatch(panelSwitches(state, ui, 'window').text, /data-see-through/);
    });
});

describe('their team', () => {
    const more = id => [{ id, name: `Item ${id}`, games: 10, share: 40, usual: 10 }];

    it('shows at most three kinds of game, the augments taken last first', () => {
        const augments = [{ id: 1, name: 'First' }, { id: 2, name: 'Second' }, { id: 3, name: 'Third' }];
        const state = stateWith({ facing: ['magic'], augments: { reading: true, cantSee: false, cantRead: false, taken: augments, unsure: [], choices: null } });
        state.playing.guide.situations = [{ key: 'magic', label: 'Mostly magic damage', games: 30, items: more(3102) }];
        state.playing.guide.sets[0].augments = augments.map(a => ({ ...a, rarity: 'gold', games: 20, items: more(3165) }));
        const rows = [...drawn(state).matchAll(/data-key="ig-(against|after)-(\w+)"/g)].map(match => match[2]);
        assert.deepEqual(rows, ['magic', '3', '2']);
    });

    it('says in words what their items give them, with the faces of the ones who build it', () => {
        const champion = id => ({ id, alias: `C${id}`, name: `Champion ${id}` });
        const players = (armor, resist) => armor.map((a, i) => ({ champion: champion(i + 1), armor: a, magicResist: resist[i] }));

        assert.equal(defenceLine({ players: players([60, 45, 80, 25, 0], [0, 0, 25, 0, 0]) }).text, 'Lots of armor: 3 of 5 build it');
        assert.equal(defenceLine({ players: players([60, 0, 0, 0, 0], [0, 40, 0, 0, 0]) }).text, 'A little so far: 1 builds armor, 1 magic resist');
        assert.equal(defenceLine({ players: players([25, 0, 0, 0, 0], [0, 25, 0, 0, 0]) }).text, 'Hardly any armor or magic resist yet');

        const state = stateWith({ theirs: { armor: 185, magicResist: 25, players: players([60, 45, 80, 0, 0], [0, 0, 25, 0, 0]) } });
        const markup = drawn(state);
        assert.match(markup, /Lots of armor: 3 of 5 build it\./);
        assert.equal([...markup.matchAll(/data-key="ig-their-/g)].length, 3);
    });
});

describe('every augment', () => {
    const augment = (id, name, rarity, rating) => ({ id, name, icon: null, rarity, rating, yours: false, text: null });
    const tiers = [
        augment(1, 'Goliath', 'prismatic', 5),
        augment(2, 'Mad Scientist', 'prismatic', 4),
        augment(3, 'Goliath', 'gold', 3),
        augment(4, 'Tank Engine', 'gold', 5),
        augment(5, 'Feel The Burn', 'gold', 5),
        augment(6, '<img src=x onerror=alert(1)>', 'silver', 2),
    ];
    const rows = markup => [...markup.matchAll(/class="ig-aug-row[^"]*" data-key="aug-(\d+)"/g)].map(match => Number(match[1]));

    it('shows a rarity at a time, best rated first', () => {
        ui.tierRarity = 'gold';
        assert.deepEqual(rows(drawn(stateWith({ tiers }))), [5, 4, 3]);
    });

    it('shows a rating at a time', () => {
        ui.tierRarity = 'gold';
        ui.tierRating = 5;
        assert.deepEqual(rows(drawn(stateWith({ tiers }))), [5, 4]);
    });

    it('finds one by name in every rarity', () => {
        ui.augmentSearch = 'gol';
        assert.deepEqual(rows(drawn(stateWith({ tiers }))).sort(), [1, 3]);
    });

    it('never puts an augment\'s name in the page as markup', () => {
        ui.tierRarity = 'silver';
        const markup = drawn(stateWith({ tiers }));
        assert.doesNotMatch(markup, /<img src=x/);
        assert.match(markup, /&lt;img src=x onerror=alert\(1\)&gt;/);
    });

    it('leaves the ones taken out of the list to add one from', () => {
        const all = tiers.map(({ id, name, icon, rarity }) => ({ id, name, icon, rarity }));
        const markup = drawn(stateWith({ augments: { reading: true, cantSee: false, cantRead: false, taken: [all[0]], unsure: [], choices: all } }));
        const offered = [...markup.matchAll(/data-key="pick-(\d+)"/g)].map(match => Number(match[1]));
        assert.deepEqual(offered, [2]);
    });
});

describe('the augments taken most', () => {
    it('are named in the window, and icons over the game', () => {
        const state = stateWith();
        state.playing.guide.augments = [{ id: 7, name: 'Warlock Juicebox', rarity: 'gold', games: 41, rating: 4, icon: null }];

        assert.match(drawn(state, { over: false }), /<b>Warlock Juicebox<\/b><small>Taken in 41 games<\/small>/);
        assert.doesNotMatch(drawn(state, { over: true }), /<b>Warlock Juicebox<\/b>/);
    });
});
