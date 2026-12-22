// Cold Aisle draws its world through a lens of 360 rows of big pixels, so a world drawn at the
// full height of a large screen is shaded only to be averaged away. Unless the link already says
// otherwise, cap the world's render scale at about 540 rows (one and a half screen pixels to a
// lens pixel) and let Mantis's dynamic resolution go lower when frames run long. The HUD still
// draws at full size.
(() => {
    const url = new URL(location.href);
    if (url.searchParams.has('scale') || url.searchParams.has('tick')) return;
    const rows = Math.min(1080, Math.round(innerHeight * Math.min(devicePixelRatio || 1, 2)));
    const step = x => Math.min(1, Math.max(.25, Math.ceil(x * 20) / 20));
    const hi = step(540 / Math.max(rows, 1)), lo = step(hi * .6);
    url.searchParams.set('scale', lo === hi ? `${hi}` : `${lo}-${hi}`);
    history.replaceState(history.state, '', url);
})();
