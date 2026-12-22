// The window's own pages (Web/*.js). In December 2026 a slip of the keyboard in the settings' text kept the whole
// window on its logo, and every other test passed: so each script is read here, and each page is drawn from states the
// app really made (states/, from WindowTests' made-up evening).
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync, readdirSync } from 'node:fs';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { playingView } from '../../src/AramTrackerCompanion/Web/ingame.js';
import { pickPanel, pickView, resultView } from '../../src/AramTrackerCompanion/Web/moments.js';
import { solid } from '../../src/AramTrackerCompanion/Web/icons.js';
import { useVersion } from '../../src/AramTrackerCompanion/Web/parts.js';
import { championsView, gamesView, minimalView, nowView, raceView, settingsView, welcomeView } from '../../src/AramTrackerCompanion/Web/views.js';

useVersion('16.24.1');

// Some pages ask how wide the window is.
globalThis.window ??= { innerWidth: 1180, matchMedia: () => ({ matches: false }) };

const WEB = fileURLToPath(new URL('../../src/AramTrackerCompanion/Web/', import.meta.url));
const STATES = fileURLToPath(new URL('./states/', import.meta.url));
const state = name => JSON.parse(readFileSync(STATES + name + '.json', 'utf8'));

// What app.js keeps for itself between draws, as it starts out.
const ui = (more = {}) => ({
    page: 'now', tierRarity: 'prismatic', tierRating: null, back: 'games', compare: null, style: null, sort: 'expected', role: null,
    search: '', shelf: '', code: '', startWithWindows: true, layout: 'full', sure: false, byCode: false,
    panels: false, turning: {}, splitting: {}, augmentSearch: '', step: 3, mySkin: 0, solid, championById: () => null, expected: () => null, ...more,
});

describe('every script', () => {
    for (const file of readdirSync(WEB).filter(name => name.endsWith('.js'))) {
        it(`${file} can be read`, () => {
            execFileSync(process.execPath, ['--input-type=module', '--check'], { input: readFileSync(WEB + file), stdio: ['pipe', 'pipe', 'pipe'] });
        });
    }
});

describe('every page', () => {
    const pages = {
        now: ['ready', (s, u) => nowView(s, u)],
        month: ['ready', (s, u) => raceView(s, u)],
        champions: ['champions', (s, u) => championsView(s, u)],
        games: ['ready', s => gamesView(s)],
        settings: ['ready', (s, u) => settingsView(s, u)],
        'the first run': ['ready', (s, u) => welcomeView(s, u)],
        'the minimal app': ['ready', (s, u) => minimalView(s, u)],
        'the minimal app in a game': ['playing', (s, u) => minimalView(s, u)],
        'champion select': ['pick', (s, u) => pickView(s, u)],
        'champion select beside the client': ['pick', (s, u) => pickPanel(s, u)],
        'in game': ['playing', (s, u) => playingView(s, u)],
        result: ['result', (s, u) => resultView(s.result, s, u, { step: u.step })],
    };

    for (const [name, [from, draw]] of Object.entries(pages)) {
        it(`${name} is drawn`, () => {
            const text = draw(state(from), ui()).text;
            assert.ok(text.length > 200, `only ${text.length} characters`);
            assert.ok(!/undefined|\[object Object\]|NaN/.test(text.replace(/<[^>]+>/g, ' ')), 'a value is missing from its words');
        });
    }

    it('the settings have the switch for augment ratings, in words', () => {
        assert.match(settingsView(state('ready'), ui({ settingsTab: 'ingame' })).text, /Augment ratings over the game<\/b><small>ARAM Tracker(&#39;|')s 1 to 5 rating/);
    });

    // One section at a time, each listed beside it, and one that isn't there is the first.
    const SECTIONS = ['general', 'account', 'games', 'pick', 'ingame', 'notifications', 'discord', 'about'];

    it('the settings open on General when the section is unknown', () => {
        assert.match(settingsView(state('ready'), ui({ settingsTab: 'nothing' })).text, /class="on" data-do="settingsTab" data-tab="general"/);
    });

    it('the first run asks for the full app or the minimal one', () => {
        const text = welcomeView(state('ready'), ui({ layout: 'minimal' })).text;
        assert.match(text, /aria-checked="true" data-do="pickLayout" data-value="minimal"/);
        assert.match(text, /aria-checked="false" data-do="pickLayout" data-value="full"/);
    });

    it('the settings switch to the minimal app, and the minimal app back', () => {
        assert.match(settingsView(state('ready'), ui()).text, /data-do="layout" data-layout="minimal"/);
        assert.match(minimalView(state('ready'), ui()).text, /data-do="layout" data-layout="full"/);
    });

    // Only how the sending goes: none of the full app's pages, builds or switches for what the minimal app never does.
    it('the minimal app shows the sending and nothing of the full app', () => {
        const text = minimalView(state('playing'), ui()).text;
        assert.match(text, /In a game/);
        assert.match(text, /data-sending/);
        assert.doesNotMatch(text, /data-setting="(overGame|openOnChampSelect|discordStatus|notifyGames|notifyNews)"/);
        assert.doesNotMatch(text, /data-page=/);
    });
});
