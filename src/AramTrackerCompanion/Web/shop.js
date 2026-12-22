// The build as it goes in a game: which of its places are done, which is next, what the next item costs from here and
// what the gold the player has buys towards it. Only numbers in here, no page, so it can be tried on its own.
//
// Recipes are the app's, from Data Dragon: { id, name, gold, from }, gold being the item's whole price and from the
// items it's built from. Owned is the player's inventory as item ids, a repeated one more than once.

const kindOf = place => place.kind ?? (place.core ? 'core' : 'then');

// The build's places, each with the item that fills it: its own when the player has it, else one finished there
// instead, or for boots any pair. Each item the player has fills one place. Next is the first place not filled yet, or
// -1 when every one is (or nothing is owned to go by).
export function placesOf(places, owned) {
    const list = (places ?? []).filter(place => place.options?.length);
    const has = id => !!owned?.includes(id);
    const filled = list.map(place => (has(place.options[0].id) ? place.options[0] : null));
    const used = new Set(filled.filter(Boolean).map(option => option.id));

    list.forEach((place, i) => {
        if (filled[i]) return;
        const pair = kindOf(place) === 'boots' ? (place.also ?? []).find(id => has(id) && !used.has(id)) : undefined;
        const instead = place.options.slice(1).find(option => has(option.id) && !used.has(option.id)) ?? (pair ? { id: pair, name: null } : null);
        if (instead) {
            filled[i] = instead;
            used.add(instead.id);
        }
    });

    const shown = list.map((place, i) => {
        const one = filled[i] ?? place.options[0];
        return { place, kind: kindOf(place), one, done: !!filled[i], others: filled[i] ? [] : place.options.filter(option => option.id !== one.id).slice(0, 3) };
    });

    return { shown, next: owned ? shown.findIndex(s => !s.done) : -1 };
}

// Deeper than this is a mistake in the data: an item is built from a few others, and those from a few more.
const DEEPEST = 4;

// What's left to pay for an item, as the shop counts it: each item the player has pays for the part of the recipe it
// is, once. Every part not paid for goes in open, with what's left to pay for it. Null for an item without a recipe.
function settle(id, pool, recipes, open, depth = 0) {
    const at = pool.indexOf(id);
    if (at >= 0) {
        pool.splice(at, 1);
        return 0;
    }

    const recipe = recipes.get(id);
    if (!recipe) return null;

    let left = recipe.gold;
    if (depth < DEEPEST) {
        for (const part of recipe.from ?? []) {
            const known = recipes.get(part);
            const rest = known ? settle(part, pool, recipes, open, depth + 1) : null;
            if (rest !== null) left -= known.gold - rest;
        }
    }

    open.push({ id, name: recipe.name, cost: left, depth });
    return left;
}

export const recipeMap = recipes => new Map((recipes ?? []).map(recipe => [recipe.id, recipe]));

// The next item from where the player is: what's paid for already by the parts they have, what's left, and the biggest
// step towards it the gold they have covers. Buy is the item itself when the gold covers it, else the dearest part
// on the way it covers, counting the parts already there; Cheapest is the part to save for when none is covered.
// After is the inventory once it's bought: the item, and what the player has that didn't go into it. Null without the
// item's recipe.
export function shopFor(id, owned, gold, recipes) {
    const recipe = recipes.get(id);
    if (!recipe) return null;

    const open = [];
    const rest = [...(owned ?? [])];
    const left = settle(id, rest, recipes, open);
    const parts = open.filter(part => part.depth > 0 && part.cost > 0);
    const known = typeof gold === 'number';
    const enough = known && gold >= left;
    const covered = known && !enough ? parts.filter(part => part.cost <= gold).sort((a, b) => b.cost - a.cost || a.depth - b.depth)[0] ?? null : null;
    const cheapest = known && !enough && !covered ? [...parts].sort((a, b) => a.cost - b.cost)[0] ?? null : null;

    return { id, name: recipe.name, gold: recipe.gold, left, paid: recipe.gold - left, enough, buy: enough ? { id, name: recipe.name, cost: left } : covered, cheapest, after: [...rest, id] };
}

// When the gold covers the next item: what's left of it after, and what that buys towards the item after that, in
// the build's next place once the first is bought. Null when there's no place after, or nothing to say about it.
export function thenFor(places, deal, gold, recipes) {
    if (!deal?.enough || typeof gold !== 'number') return null;

    const { shown, next } = placesOf(places, deal.after);
    if (next < 0) return null;

    const target = targetOf(shown[next].place.options, deal.after, recipes);
    const following = shopFor(target.id, deal.after, gold - deal.left, recipes);
    return following?.buy ? { spare: gold - deal.left, item: following.name, buy: following.buy, enough: following.enough } : null;
}

// The item the player is building at a place: the option they've paid most towards with the parts they have, or the
// place's own item when they've none of any. One they have already fills another place, so it's never the next.
export function targetOf(options, owned, recipes) {
    const open = options.filter(option => !owned?.includes(option.id));
    let best = open[0] ?? options[0];
    let most = 0;

    for (const option of open) {
        const paid = shopFor(option.id, owned, null, recipes)?.paid ?? 0;
        if (paid > most) {
            best = option;
            most = paid;
        }
    }

    return best;
}
