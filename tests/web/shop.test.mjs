// The build as it goes in a game (Web/shop.js): which places are done, what the next item costs from here and what
// the gold buys towards it, on real items. Run by WebPageTests with node --test.
import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { placesOf, recipeMap, shopFor, targetOf, thenFor } from '../../src/AramTrackerCompanion/Web/shop.js';
import { RECIPES } from './items.mjs';

const recipes = recipeMap(RECIPES);

const LUDENS = 6655;
const LOST_CHAPTER = 3802;
const ALTERNATOR = 3145;
const TOME = 1052;
const MALIGNANCE = 3118;
const STORMSURGE = 4646;

describe('what the next item costs from here', () => {
    it('costs its whole price with none of its parts', () => {
        const deal = shopFor(LUDENS, [], 1400, recipes);
        assert.equal(deal.left, 2750);
        assert.equal(deal.paid, 0);
        assert.equal(deal.enough, false);
    });

    it('is paid for in part by the parts the player has', () => {
        assert.equal(shopFor(LUDENS, [LOST_CHAPTER], 0, recipes).paid, 1200);
        // A part of a part counts too: the Tome in the Lost Chapter.
        assert.equal(shopFor(LUDENS, [TOME], 0, recipes).paid, 400);
    });

    it('counts each part the player has once, and two of a part when the recipe has two', () => {
        assert.equal(shopFor(ALTERNATOR, [TOME, TOME], 0, recipes).paid, 800);
        assert.equal(shopFor(ALTERNATOR, [TOME], 0, recipes).paid, 400);
    });

    it('counts plain Boots towards the boots players finish', () => {
        const deal = shopFor(3020, [1001], 900, recipes);
        assert.equal(deal.left, 800);
        assert.equal(deal.enough, true);
    });

    it('has nothing to say about an item it has no recipe for', () => {
        assert.equal(shopFor(999999, [], 5000, recipes), null);
    });
});

describe('what the gold buys towards it', () => {
    it('buys the dearest part the gold covers', () => {
        const deal = shopFor(LUDENS, [], 1400, recipes);
        assert.deepEqual([deal.buy.id, deal.buy.cost], [LOST_CHAPTER, 1200]);
    });

    it('prices a part less the parts of it the player has', () => {
        // With a Tome, the Lost Chapter is 800 from here.
        const deal = shopFor(LUDENS, [TOME], 850, recipes);
        assert.deepEqual([deal.buy.id, deal.buy.cost], [LOST_CHAPTER, 800]);
    });

    it('is the item itself when the gold covers it', () => {
        const deal = shopFor(LUDENS, [LOST_CHAPTER, ALTERNATOR], 5000, recipes);
        assert.equal(deal.enough, true);
        assert.deepEqual([deal.buy.id, deal.buy.cost], [LUDENS, 450]);
    });

    it('names the cheapest part to save for when the gold covers none', () => {
        const deal = shopFor(LUDENS, [], 100, recipes);
        assert.equal(deal.buy, null);
        assert.deepEqual([deal.cheapest.name, deal.cheapest.cost], ['Glowing Mote', 250]);
    });

    it('says nothing about buying without the gold on hand', () => {
        const deal = shopFor(LUDENS, [], null, recipes);
        assert.deepEqual([deal.buy, deal.cheapest, deal.enough], [null, null, false]);
    });
});

describe('the gold left after the next item', () => {
    const build = [{ kind: 'core', options: [{ id: LUDENS, name: "Luden's Echo" }] }, { kind: 'core', options: [{ id: MALIGNANCE, name: 'Malignance' }] }];

    it('buys towards the item after it, from the inventory once it is bought', () => {
        const deal = shopFor(LUDENS, [LOST_CHAPTER], 2000, recipes);
        const then = thenFor(build, deal, 2000, recipes);
        assert.equal(then.spare, 450);
        assert.equal(then.item, 'Malignance');
        assert.deepEqual([then.buy.name, then.buy.cost], ['Amplifying Tome', 400]);
        // The Lost Chapter went into Luden's, so it doesn't pay for Malignance's as well.
        assert.ok(deal.after.includes(LUDENS) && !deal.after.includes(LOST_CHAPTER));
    });

    it('covers the item after it too when there is enough', () => {
        const deal = shopFor(LUDENS, [LOST_CHAPTER], 9000, recipes);
        assert.equal(thenFor(build, deal, 9000, recipes).enough, true);
    });

    it('has nothing to say without enough for the first, or with no place after it', () => {
        assert.equal(thenFor(build, shopFor(LUDENS, [], 100, recipes), 100, recipes), null);
        const deal = shopFor(LUDENS, [LOST_CHAPTER], 9000, recipes);
        assert.equal(thenFor(build.slice(0, 1), deal, 9000, recipes), null);
    });
});

describe('the build\'s places', () => {
    const places = [
        { kind: 'core', options: [{ id: LUDENS }, { id: STORMSURGE }] },
        { kind: 'core', options: [{ id: MALIGNANCE }] },
        { kind: 'boots', options: [{ id: 3020 }], also: [3158, 3111] },
        { kind: 'then', options: [{ id: 3089 }] },
    ];

    it('are done with their own item, one finished there instead, or any pair of boots', () => {
        const { shown, next } = placesOf(places, [STORMSURGE, 3111]);
        assert.deepEqual(shown.map(s => s.done), [true, false, true, false]);
        assert.equal(next, 1);
    });

    it('take each item the player has once, its own place first', () => {
        // Stormsurge is the second place's own item here, so it can't fill the first as well.
        const both = [{ kind: 'core', options: [{ id: LUDENS }, { id: STORMSURGE }] }, { kind: 'core', options: [{ id: STORMSURGE }] }];
        assert.deepEqual(placesOf(both, [STORMSURGE]).shown.map(s => s.done), [false, true]);
    });

    it('have no next place without an inventory to go by', () => {
        assert.equal(placesOf(places, null).next, -1);
    });

    it('lean towards the option the player holds parts of, never one they have already', () => {
        assert.equal(targetOf([{ id: STORMSURGE }, { id: MALIGNANCE }], [LOST_CHAPTER], recipes).id, MALIGNANCE);
        assert.equal(targetOf([{ id: 3222 }, { id: LUDENS }], [LUDENS], recipes).id, 3222);
        assert.equal(targetOf([{ id: STORMSURGE }, { id: MALIGNANCE }], [], recipes).id, STORMSURGE);
    });
});
