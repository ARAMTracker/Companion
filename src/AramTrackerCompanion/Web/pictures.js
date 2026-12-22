// Pictures fade in once they're there, and fall back to the next best one.
export function watchPictures() {
    document.addEventListener('load', event => { if (event.target.tagName === 'IMG') event.target.dataset.on = ''; }, true);
    document.addEventListener('error', event => {
        const image = event.target;
        if (image.tagName !== 'IMG') return;
        const [next, ...rest] = (image.dataset.fallback ?? '').split(' ').filter(Boolean);
        if (next) {
            image.wanted ??= image.getAttribute('src');
            image.dataset.fallback = rest.join(' ');
            image.src = next;
        }
    }, true);
}
