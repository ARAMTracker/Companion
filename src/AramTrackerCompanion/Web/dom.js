// Drawing the page: html`...` makes safe markup, and morph() changes the page into it in place, so nothing that stayed
// the same is redrawn, loses its focus or starts its animation again.

class Markup {
    constructor(text) {
        this.text = text;
    }
}

const ENTITIES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

const print = value => {
    if (value === null || value === undefined || value === false || value === true) return '';
    if (Array.isArray(value)) return value.map(print).join('');
    if (value instanceof Markup) return value.text;
    return String(value).replace(/[&<>"']/g, c => ENTITIES[c]);
};

export const raw = text => new Markup(text);

export const html = (strings, ...values) => new Markup(strings.reduce((out, part, i) => out + part + (i < values.length ? print(values[i]) : ''), ''));

const keyOf = node => (node.nodeType === 1 ? node.dataset.key || node.id || null : null);

const alike = (a, b) => a.nodeType === b.nodeType && a.nodeName === b.nodeName && keyOf(a) === keyOf(b);

function morphAttributes(from, to) {
    for (const { name, value } of [...to.attributes]) {
        if (from.getAttribute(name) !== value) from.setAttribute(name, value);
    }
    for (const { name } of [...from.attributes]) {
        // "on" is the page's own mark for a picture that has loaded.
        if (!to.hasAttribute(name) && name !== 'data-on') from.removeAttribute(name);
    }
}

function morphNode(from, to) {
    if (from.nodeType !== 1) {
        if (from.nodeValue !== to.nodeValue) from.nodeValue = to.nodeValue;
        return;
    }

    if (from.nodeName === 'IMG') {
        // One that fell back to another picture still stands for the one that was asked for.
        const wanted = to.getAttribute('src');
        if ((from.wanted ?? from.getAttribute('src')) === wanted) {
            from.className = to.className;
            return;
        }
        from.wanted = wanted;
        from.removeAttribute('data-on');
    }

    morphAttributes(from, to);

    if (from.nodeName === 'INPUT') {
        if (from.type === 'checkbox') {
            from.checked = to.hasAttribute('checked');
            return;
        }
        if (from !== document.activeElement && from.value !== (to.getAttribute('value') ?? '')) from.value = to.getAttribute('value') ?? '';
        return;
    }

    // A number that counts by itself writes its own text.
    if (!from.hasAttribute('data-count')) morphChildren(from, to);
}

function morphChildren(from, to) {
    const keyed = new Map();
    for (const child of from.childNodes) {
        const key = keyOf(child);
        if (key) keyed.set(key, child);
    }

    let here = from.firstChild;

    for (const next of [...to.childNodes]) {
        const key = keyOf(next);
        let match = null;

        if (key) {
            const known = keyed.get(key);
            if (known && known.nodeName === next.nodeName) match = known;
        } else {
            let probe = here;
            while (probe && keyOf(probe)) probe = probe.nextSibling;
            if (probe && alike(probe, next)) match = probe;
        }

        if (match) {
            if (match !== here) from.insertBefore(match, here);
            else here = here.nextSibling;
            morphNode(match, next);
            if (key) keyed.delete(key);
        } else {
            from.insertBefore(next, here);
        }
    }

    while (here) {
        const gone = here;
        here = here.nextSibling;
        gone.remove();
    }
}

export function morph(root, markup) {
    const template = document.createElement('template');
    template.innerHTML = markup.text;
    morphChildren(root, template.content);
}
