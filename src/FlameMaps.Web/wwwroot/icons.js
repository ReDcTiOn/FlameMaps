'use strict';

/* Monument icons for FlameMaps: shared by the site (app.js) and the reference pages.
   monIcon(m, { zone, flat }) returns an <svg class="glyph">; flat = plain 2D, no shine or highlights. */

/* Small geometry helpers for icons built from parts. Every part is wound clockwise (screen, y down) and holes
   counter-clockwise, so these icons use the "nonzero" fill rule: overlapping parts merge, holes stay open. */
const IP = {
  poly: (pts) => 'M' + pts.map(([x, y]) => `${x.toFixed(2)} ${y.toFixed(2)}`).join('L') + 'Z',
  rect(cx, cy, w, h, deg = 0, hole = false) {
    const a = (deg * Math.PI) / 180, c = Math.cos(a), s = Math.sin(a);
    const pts = [[-w / 2, -h / 2], [w / 2, -h / 2], [w / 2, h / 2], [-w / 2, h / 2]].map(([x, y]) => [cx + x * c - y * s, cy + x * s + y * c]);
    return IP.poly(hole ? pts.reverse() : pts);
  },
  bar: (x1, y1, x2, y2, w) => IP.rect((x1 + x2) / 2, (y1 + y2) / 2, Math.hypot(x2 - x1, y2 - y1), w, (Math.atan2(y2 - y1, x2 - x1) * 180) / Math.PI),
  circle: (cx, cy, r, hole = false) => `M${cx} ${cy - r}a${r} ${r} 0 1 ${hole ? 0 : 1} 0 ${2 * r}a${r} ${r} 0 1 ${hole ? 0 : 1} 0 ${-2 * r}Z`,
};
function snowflakePath() {
  let d = '';
  for (const deg of [90, 30, 150]) d += IP.rect(12, 12, 21.4, 2.6, deg);
  for (let k = 0; k < 6; k++) {
    const th = ((k * 60 - 90) * Math.PI) / 180;
    const px = 12 + Math.cos(th) * 6, py = 12 + Math.sin(th) * 6;
    for (const off of [-45, 45]) {
      const a = th + (off * Math.PI) / 180;
      d += IP.bar(px, py, px + Math.cos(a) * 4.2, py + Math.sin(a) * 4.2, 2.1);
    }
  }
  d += IP.poly(Array.from({ length: 6 }, (_, i) => { const a = ((i * 60 - 90) * Math.PI) / 180; return [12 + 3.6 * Math.cos(a), 12 + 3.6 * Math.sin(a)]; }));
  return d;
}
/* Tiny round holes are drawn as dark dots on top instead: Chrome leaves the middle of a hole unpainted when the
   3-unit outline is wider than the hole itself, so the zone colour would show through as a coloured speck. */
const IP_DOTS = (pts) => pts.map(([x, y]) => `M${x} ${y}h.01`).join('');
// Offshore platform (Rust oil rigs): lattice derrick, deck house with windows, crane, legs with bracing, waves.
const OILRIG_PATH = 'M16.1 1.4H17.9L20.2 12.8H13.8Z'
  + 'M16.5 4L16.1 7.4H17.9L17.5 4Z' + 'M15.8 8.6L15.2 11.6H18.8L18.2 8.6Z'
  + 'M1.5 12.6H22.5V15.2H1.5Z'
  + 'M3 9.2H12.6V12.6H3Z' + 'M4.2 10.2V11.6H5.8V10.2Z' + 'M7 10.2V11.6H8.6V10.2Z' + 'M9.8 10.2V11.6H11.4V10.2Z'
  + IP.bar(4.4, 9.4, 10.6, 3.2, 1.6)
  + 'M3.8 15H5.6V20.8H3.8Z' + 'M11.1 15H12.9V20.8H11.1Z' + 'M18.4 15H20.2V20.8H18.4Z'
  + IP.bar(5.2, 15.6, 11.5, 20.2, 1.1) + IP.bar(12.5, 15.6, 18.8, 20.2, 1.1)
  + 'M1 20.8q1.5-1.4 3 0t3 0t3 0t3 0t3 0t3 0t3 0v2.4H1z';
// Quarry (the in-game mining quarry machine): hopper, engine body with flywheel and vents, exhaust,
// legs, drill boring into the ground and a pile of ore next to it.
const QUARRY_PATH = 'M3.5 1.8h11l-2.6 4.8H6.1z' + 'M2.6 6.4h12.6v7.6H2.6z'
  + IP.circle(6.8, 10.2, 2.6, true) + IP.circle(6.8, 10.2, 1.1)
  + IP.rect(12.2, 8.3, 3.2, 1.1, 0, true) + IP.rect(12.2, 10.2, 3.2, 1.1, 0, true) + IP.rect(12.2, 12.1, 3.2, 1.1, 0, true)
  + 'M15.2 3.4h2v10.6h-2z' + IP.rect(16.2, 2.9, 3.2, 1.4)
  + 'M3.4 14h1.8v6.8H3.4z' + 'M12.6 14h1.8v6.8h-1.8z'
  + 'M7.9 14h2v2.4h-2z' + 'M6.6 16.2h4.6L8.9 21.6z'
  + 'M1 20.6h22v2.6H1z' + 'M15.6 20.6l1.4-2.8 1.8-1 1.4.8 1.4-.6 1.6 3.6z';
const ANCHOR_PATH = IP.circle(12, 4.1, 2.9)
  + 'M10.8 6.4h2.4v14.4h-2.4z' + IP.rect(12, 9.6, 10.6, 2.2)
  + 'M4.6 12.2A7.6 7.6 0 0 0 19.4 12.2L21.6 12.2A9.8 9.8 0 0 1 2.4 12.2Z'
  + 'M1 13.6L4.4 9.4L6.4 13.2Z' + 'M23 13.6L17.6 13.2L19.6 9.4Z';
const CART_PATH = 'M1 2.6h4.6l.8 2.6H1z' + IP.bar(5.6, 4.6, 8.6, 16.6, 1.8)
  + 'M5.4 6.2h17.2l-2.6 9.6H8.2z'
  + IP.rect(9.8, 9.3, 2.6, 2.4, 0, true) + IP.rect(13.6, 9.3, 2.6, 2.4, 0, true) + IP.rect(17.4, 9.3, 2.6, 2.4, 0, true)
  + IP.rect(10.4, 12.8, 2.2, 2, 0, true) + IP.rect(13.6, 12.8, 2.2, 2, 0, true) + IP.rect(16.8, 12.8, 2.2, 2, 0, true)
  + 'M7.6 16.2h12.4v1.8H7.6z' + IP.circle(9.6, 20.4, 2) + IP.circle(18.2, 20.4, 2);
const HORSESHOE_PATH = 'M3.6 21.4V12A8.4 8.4 0 0 1 20.4 12V21.4H15.8V12A3.8 3.8 0 0 0 8.2 12V21.4Z'
  + IP.rect(4.3, 21.2, 4, 2.4) + IP.rect(19.7, 21.2, 4, 2.4);
const WELL_PATH = 'M2.5 8.2 12 2.6l9.5 5.6z' + 'M5 8h1.8v6H5z' + 'M17.2 8h1.8v6h-1.8z' + IP.rect(12, 10.4, 14, 1.4)
  + 'M3.6 13.4h16.8v9H3.6z';
// Abandoned military base: A-frame army tent with a dark doorway and a pennant, sandbags stacked in front.
const pill = (cx, cy, w, h) => { const r = h / 2, s = w - h; return `M${cx - s / 2} ${cy - r}h${s}a${r} ${r} 0 0 1 0 ${h}h${-s}a${r} ${r} 0 0 1 0 ${-h}z`; };
const MILBASE_PATH = 'M11.3 .8h1.4v4h-1.4z' + 'M12.7 1h5.4l-1.5 1.6 1.5 1.6h-5.4z'
  + 'M12 3.6 22.4 15.4H1.6z' + 'M12 8.2 10.6 15.4h2.8z'
  + [6.7, 12, 17.3].map((x) => pill(x, 17.3, 5.1, 3)).join('')
  + [4, 9.35, 14.65, 20].map((x) => pill(x, 20.6, 5.1, 3)).join('');
const SUBWAY_PATH = 'M2 22V12a10 10 0 0 1 20 0v10h-5.5v-8.5a4.5 4.5 0 0 0-9 0V22z'
  + IP.bar(9.2, 22.4, 10.8, 14.4, 1.4) + IP.bar(14.8, 22.4, 13.2, 14.4, 1.4) + IP.rect(12, 20.4, 7, 1.2) + IP.rect(12, 17.2, 5.4, 1.2);

// Own silhouette for every monument, picked by prefab path (order matters: ferry terminal lives in harbor/).
// d: the shape (evenodd: holes such as eye sockets show the colour beneath); nz: built from parts, nonzero rule.
// detail: dark lines over the icon (dw = width); dots: dark round dots (dotw); hl: light highlight lines (hw).
const MON_ICONS = {
  bolt: { color: '#ffd23f', d: 'M13.5 1.5 4 14h6.5L9 22.5 20 9.5h-6.5z', detail: 'M12.4 4.6 7.6 11.6M11.6 19.4l5.6-7.2', dw: 1.1, hl: 'M12.2 3.4 5.8 12.4', hw: 1.2 },
  drop: { color: '#4fb3ff', d: 'M12 2C9 7 5 11 5 15a7 7 0 0 0 14 0c0-4-4-8-7-13z', hl: 'M8.6 14.8a3.4 3.4 0 0 0 3.4 3.4M9.6 9.4c.7-1.2 1.4-2.3 2.4-3.6', hw: 1.4 },
  plane: { color: '#f1ece4', d: 'M12 1.5c1 0 1.6 1.1 1.6 2.6v4.6l8.4 4.8v2.6l-8.4-2.6v4.7l2.7 2v2.1L12 21.2l-4.3 1.1v-2.1l2.7-2v-4.7L2 16.1v-2.6l8.4-4.8V4.1c0-1.5.6-2.6 1.6-2.6z',
    detail: 'M11.2 4.8h1.6M5.4 14.1l5-2.8M18.6 14.1l-5-2.8M10.4 19.7h3.2M12 7v10', dw: 1, dots: 'M7 13.9h.01M17 13.9h.01', dotw: 2.4 },
  rocket: { color: '#f1ece4', d: 'M12 1c3.2 2.6 4.6 6.6 4.4 11.5L19 15.5v5.5l-3.4-2.3H8.4L5 21v-5.5l2.6-3C7.4 7.6 8.8 3.6 12 1zm0 6.4a1.9 1.9 0 1 0 0 3.8 1.9 1.9 0 0 0 0-3.8z',
    detail: 'M12 13.8v4.6M9.4 4.6h5.2', dw: 1, hl: 'M10.4 4.8c-.9 1.6-1.4 3.6-1.4 6', hw: 1.1 },
  tunnel: { color: '#b7a98f', d: 'M2 22V12a10 10 0 0 1 20 0v10h-5.5v-8.5a4.5 4.5 0 0 0-9 0V22z', detail: 'M2 15h5.5M16.5 15H22M2 18.5h5.5M16.5 18.5H22M5.6 6.4l3.3 3.3M18.4 6.4l-3.3 3.3M12 2v5.5', dw: .9, hl: 'M3.6 10.6a8.4 8.4 0 0 1 4-5.4', hw: 1.1 },
  train: { color: '#c9c2b5', d: 'M6.5 2h11A2.5 2.5 0 0 1 20 4.5v11a2.5 2.5 0 0 1-2 2.45L20 22h-3l-2-4H9l-2 4H4l2-4.05A2.5 2.5 0 0 1 4 15.5v-11A2.5 2.5 0 0 1 6.5 2zM7 5v5h10V5zm1 7.5a1.5 1.5 0 1 0 0 3 1.5 1.5 0 0 0 0-3zm8 0a1.5 1.5 0 1 0 0 3 1.5 1.5 0 0 0 0-3z', detail: 'M9.6 3.4h4.8M12 10v6', dw: 1 },
  excavator: { color: '#e0a83a', nz: true, d: 'M1.5 18h13v4h-13zM3 17l2-6h7v6zM11.5 11.5 16.5 3l3.5 2.2-3.2 6.3H21l1 4.5h-6zM10.5 15.5h5.5v3h-5.5z', detail: 'M6.4 12.2v3.6h4.4v-3.6z', dw: .9, dots: 'M4 20h.01M8 20h.01M12 20h.01', dotw: 2 },
  rad: { color: '#ffd23f', d: 'M12 10.3a1.7 1.7 0 1 1 0 3.4 1.7 1.7 0 0 1 0-3.4zM10.4 9.2 7.2 3.6A10 10 0 0 0 2 12h6.4a3.6 3.6 0 0 1 2-2.8zM13.6 9.2a3.6 3.6 0 0 1 2 2.8H22a10 10 0 0 0-5.2-8.4zM13.8 15.2l3.2 5.6a10 10 0 0 1-10 0l3.2-5.6a3.6 3.6 0 0 0 3.6 0z' },
  snow: { color: '#bfe6ff', nz: true, d: snowflakePath(), dots: IP_DOTS([[12, 12]]), dotw: 2.6 },
  silo: { color: '#e8e2d6', d: 'M12 1l3 4.2V15l2 2.6V20h-3.2l-.8-1.6h-2l-.8 1.6H7v-2.4L9 15V5.2zM3 21h18v2H3z', detail: 'M9 9.2h6M12 11v4', dw: 1, hl: 'M10.6 6.4v7.4', hw: .9 },
  sphere: { color: '#d9d4cc', d: 'M12 2.5a8.5 8.5 0 0 1 8.5 8.5h-17A8.5 8.5 0 0 1 12 2.5zM3.5 12h17l-1 2.2h-15zM5.6 15.2h2.3L7 22H4.8zM16.1 15.2h2.3l.8 6.8H17zM10.9 15.2h2.2V22h-2.2z', detail: 'M6.6 7.4c3.4 1.6 7.4 1.6 10.8 0M12 2.6v8.4', dw: .9, hl: 'M7 6a7.4 7.4 0 0 1 4-2.4', hw: 1.1 },
  dish: { color: '#d9d4cc', d: 'M2.5 5.5a13 13 0 0 0 16 16zM10.6 13.4l6.6-6.6 1.4 1.4-6.6 6.6zM18.5 3a2.5 2.5 0 1 1 0 5 2.5 2.5 0 0 1 0-5zM7 18.5l-3.5 4h8z', detail: 'M5.4 10.4a10 10 0 0 0 8.2 8.2', dw: .9 },
  car: { color: '#c47c4a', d: 'M2 17.5v-5.2L5 6h14l3 6.3v5.2h-2.2V20h-3.1v-2.5H7.3V20H4.2v-2.5zM6.2 11.5h11.6l-1.4-2.8H7.6zm-.2 2.2a1.6 1.6 0 1 0 0 3.2 1.6 1.6 0 0 0 0-3.2zm12 0a1.6 1.6 0 1 0 0 3.2 1.6 1.6 0 0 0 0-3.2z', detail: 'M12 8.7v2.8M9.4 15.4h5.2', dw: .9 },
  pipe: { color: '#8fa08a', d: 'M1.5 3.5h4.5v2.3h5.8a7.7 7.7 0 0 1 7.7 7.7V18h2.2v4.5H13V18h2.3v-4.5a3.5 3.5 0 0 0-3.5-3.5H6v2.3H1.5z', dots: 'M3.7 4.8h.01M3.7 10.6h.01M14.9 20.3h.01M20.5 20.3h.01', dotw: 1.8, hl: 'M7 6.9h4.6a6.4 6.4 0 0 1 6.4 6.4', hw: 1 },
  ship: { color: '#f1ece4', d: 'M1.5 14.5h21L19 21.5H5zM5 13.5v-5h14v5zM9 7.5v-4h6v4z', detail: 'M3.6 17.6h16.8', dw: 1, dots: 'M7.5 11h.01M10.5 11h.01M13.5 11h.01M16.5 11h.01M12 5.6h.01', dotw: 1.8 },
  anchor: { color: '#79c0ff', nz: true, d: ANCHOR_PATH, dots: IP_DOTS([[12, 4.1]]), dotw: 2.6, hl: 'M5.4 14.6a7 7 0 0 0 3.4 3.8', hw: 1 },
  fish: { color: '#79c0ff', d: 'M1.5 12c3.2-5 9.3-7 14.5-3.2L22.5 4.5v15L16 15.2C10.8 19 4.7 17 1.5 12zm6.3-1.4a1.3 1.3 0 1 0 0 2.6 1.3 1.3 0 0 0 0-2.6z',
    detail: 'M10.1 8.4c1.3 2.2 1.3 5 0 7.2M16 9v6M12.4 10.4c.9.6.9 2.6 0 3.2M14.2 10.6c.7.5.7 2.3 0 2.8M19 8.6l1.6 1M19 15.4l1.6-1', dw: 1, hl: 'M4.6 10.2c2.4-2.4 5.6-3.5 8.8-2.8', hw: 1.1 },
  lighthouse: { color: '#f1ece4', d: 'M10 1.5h4v2h1.2v3.3h-1.1L15.3 20H17v2.5H7V20h1.7L9.9 6.8H8.8V3.5H10z', detail: 'M9.6 11.3h4.8M9.2 15.6h5.6', dw: 2, hl: 'M10.9 8.4 10.3 19', hw: .9 },
  oilrig: { color: '#e0a83a', nz: true, d: OILRIG_PATH, detail: 'M10.4 3.6v3.4M9.6 7h1.6', dw: .8 },
  diving: { color: '#5ad1c8', d: 'M12 2.5a8.5 8.5 0 0 1 8.5 8.5v6h-17v-6A8.5 8.5 0 0 1 12 2.5zm0 4a4.3 4.3 0 1 0 0 8.6 4.3 4.3 0 0 0 0-8.6zM5.5 18h13v3.5h-13z', dots: 'M8.4 19.8h.01M12 19.8h.01M15.6 19.8h.01M5.6 11h.01M18.4 11h.01', dotw: 1.6, hl: 'M6.4 7.8a6.4 6.4 0 0 1 3.2-3', hw: 1.1 },
  shield: { color: '#9bd25a', d: 'M12 1.5l9.2 3.6v6.6c0 5.8-4.1 9.5-9.2 10.8-5.1-1.3-9.2-5-9.2-10.8V5.1z', detail: 'M12 3.9l7 2.7v5.1c0 4.5-3.1 7.4-7 8.5-3.9-1.1-7-4-7-8.5V6.6zM8.4 12.1l2.6 2.6 4.6-4.8', dw: 1.1, hl: 'M5 6.4l5.4-2.1', hw: 1.2 },
  skull: { color: '#e8e2d6', d: 'M12 1.5a8.5 8.5 0 0 1 8.5 8.5v4.2l-2 1.6v4.7h-3.3v-2.1h-2v2.1h-2.4v-2.1h-2v2.1H5.5v-4.7l-2-1.6V10A8.5 8.5 0 0 1 12 1.5zM8.9 8.3a2.1 2.1 0 1 0 0 4.2 2.1 2.1 0 0 0 0-4.2zM15.1 8.3a2.1 2.1 0 1 0 0 4.2 2.1 2.1 0 0 0 0-4.2zM12 13.2l-1.2 2.2h2.4z',
    detail: 'M14.6 2.4 13.7 4.6l1.1 1.1M5.5 15.8h13', dw: 1, hl: 'M6.4 6.2a7 7 0 0 1 3-2.6', hw: 1.1 },
  quarry: { color: '#c9c2b5', nz: true, d: QUARRY_PATH, detail: 'M7.5 17.8l2.8-.9M8.2 19.6l1.4-.5M5.6 3.6h6.8', dw: .8 },
  drill: { color: '#e0a83a', d: 'M8.5 1.5h7v8.5h-7zM5.5 11h13L12 23z', detail: 'M8.4 14.2h7.2M10 17.6h4M10.5 4.4h3', dw: 1 },
  fuel: { color: '#e05a4a', d: 'M3.5 2.5h11v17h1v3h-13v-3h1zm2.5 2.5v4.5h6V5zM15.5 7.5h2.2l3.3 3.3v7.7a2.5 2.5 0 0 1-5 0V15h1.8v3.5a.7.7 0 0 0 1.4 0v-7l-2.2-2.2h-1.5z', detail: 'M6 13h6M6 16h6', dw: .9 },
  cart: { color: '#f1ece4', nz: true, d: CART_PATH, dots: IP_DOTS([[9.6, 20.4], [18.2, 20.4]]), dotw: 1.8 },
  box: { color: '#c9a27a', d: 'M2.5 7.5 12 2l9.5 5.5V22h-19zM9 22v-6.5h6V22z', detail: 'M2.5 7.5h19M12 2.4v5M5 11h4.5M14.5 11H19', dw: 1.1 },
  horseshoe: { color: '#c9a27a', nz: true, d: HORSESHOE_PATH, dots: IP_DOTS([[5.9, 16.6], [5.9, 12.3], [7.7, 7.7], [16.3, 7.7], [18.1, 12.3], [18.1, 16.6]]), dotw: 1.7, hl: 'M4.8 12a7.2 7.2 0 0 1 4-6.2', hw: 1 },
  barn: { color: '#c0533a', d: 'M1.5 10 12 2.5 22.5 10v12.5h-21zM8.5 22.5v-7h7v7z', detail: 'M8.5 15.5l7 7M15.5 15.5l-7 7M10.6 9.4h2.8v2.8h-2.8z', dw: 1.2, hl: 'M3 10.6 12 4.2', hw: 1 },
  building: { color: '#c9c2b5', d: 'M4.5 1.5h15v21h-15zM7.5 4.5v2.5h3V4.5zm6 0v2.5h3V4.5zm-6 4.5v2.5h3V9zm6 0v2.5h3V9zm-6 4.5V16h3v-2.5zm6 0V16h3v-2.5zM10 18.5v4h4v-4z', detail: 'M4.5 8h15M4.5 12.5h15M4.5 17h15M12 1.5v2', dw: .8, hl: 'M5.6 2.6h12.8', hw: 1 },
  cabin: { color: '#b08a5a', d: 'M.8 12.2 12 3l11.2 9.2h-3V22H3.8v-9.8zm9.2 9.8v-6h4v6z', detail: 'M3.8 14.4h6.2M14 14.4h6.2M3.8 17.4h6.2M14 17.4h6.2M3.8 20.2h6.2M14 20.2h6.2', dw: .8 },
  milbase: { color: '#8fae4a', nz: true, d: MILBASE_PATH, detail: 'M7.2 15.2 11 6.6M16.8 15.2 13 6.6', dw: .7, hl: 'M10.4 6.4 4.4 13.4', hw: 1 },
  pyramid: { color: '#c2ad6c', d: 'M1.5 22.5h21v-3.6h-21zM3.8 17.9h16.4v-3.6H3.8zM6.1 13.3h11.8V9.7H6.1zM8.4 8.7h7.2V5.1H8.4zM10.5 4.1h3V1.2h-3z', detail: 'M10.8 22.5v-3.6h2.4v3.6M11 17.9v-3.6h2v3.6', dw: .9 },
  cave: { color: '#9a8f80', d: 'M1 22c1-9.5 5.8-16.5 11-16.5S22 12.5 23 22zm7.6 0h6.8c0-4.5-1.5-8-3.4-8s-3.4 3.5-3.4 8z', detail: 'M5 14.6l2-1.2M18.4 13l1.4 1.6M12 6.6v2.6', dw: .9, hl: 'M3.8 15.6c1.4-4.4 4-7.6 7-8.6', hw: 1.1 },
  well: { color: '#79c0ff', nz: true, d: WELL_PATH, detail: 'M3.6 15.6h16.8M3.6 18.2h16.8M8.4 13.4v2.2M15.6 13.4v2.2M12 15.6v2.6M8.4 18.2v4.2M15.6 18.2v4.2', dw: .8 },
  subway: { color: '#b7a98f', nz: true, d: SUBWAY_PATH, hl: 'M3.6 10.6a8.4 8.4 0 0 1 4-5.4', hw: 1.1 },
  dot: { color: '#d9d4cc', d: 'M12 4.5 19.5 12 12 19.5 4.5 12z' },
};
// Quarries share the quarry machine; the colour tells the resource, like the in-game ore.
const QUARRY_COLORS = [[/sulfur/i, '#ffd23f'], [/hqm|high quality/i, '#8fb7ff'], [/stone/i, '#c9c2b5']];
// Matched against "prefab path + English name": some prefabs are misleading (Sewer Branch is radtown_small_3,
// Large Barn is stables_b), so name-based rules come first.
const MON_ICON_RULES = [
  [/sewer/, 'pipe'], [/large barn|barn/, 'barn'], [/tunnel-entrance|entrance_bunker|train_tunnel|train tunnel/, 'subway'],
  [/airfield/, 'plane'], [/launch_site/, 'rocket'], [/military_tunnel/, 'tunnel'], [/power_plant|powerplant/, 'bolt'],
  [/water_treatment/, 'drop'], [/trainyard/, 'train'], [/excavator/, 'excavator'], [/radtown/, 'rad'],
  [/arctic_research|arctic_base/, 'snow'], [/missile_silo|nuclear/, 'silo'], [/sphere_tank/, 'sphere'], [/satellite/, 'dish'],
  [/junkyard/, 'car'], [/sewer/, 'pipe'], [/ferry_terminal/, 'ship'], [/harbor/, 'anchor'], [/fishing_village/, 'fish'],
  [/lighthouse/, 'lighthouse'], [/oilrig|offshore/, 'oilrig'], [/underwater_lab/, 'diving'], [/compound/, 'shield'],
  [/bandit/, 'skull'], [/quarry/, 'quarry'], [/mining_outpost/, 'drill'], [/gas_station/, 'fuel'], [/supermarket/, 'cart'],
  [/warehouse/, 'box'], [/stables|ranch/, 'horseshoe'], [/barn/, 'barn'], [/apartment/, 'building'], [/cabin/, 'cabin'],
  [/military/, 'milbase'], [/ziggurat/, 'pyramid'], [/cave/, 'cave'], [/water_well/, 'well'],
];
const monIconKey = (m) => {
  const s = `${m.prefab || ''} ${m.name || ''}`.toLowerCase();
  return (MON_ICON_RULES.find(([re]) => re.test(s)) || [null, 'dot'])[1];
};
// Zone of a monument: PvP (red), safe zone with turrets (green), or both (apartments: red/green diagonal).
const ZONES = {
  pvp: { ru: 'PvP-зона', color: '#d8432f' },
  safe: { ru: 'Безопасная зона', color: '#5fb83a' },
  mixed: { ru: 'PvP + безопасная', color: 'url(#fm-mixed)' },
};
function zoneOf(m) {
  const s = `${m.prefab || ''} ${m.name || ''}`.toLowerCase();
  if (/apartment/.test(s)) return 'mixed';
  // Whole words only: "Sewer Branch" must not match "ranch".
  if (/compound|bandit|fishing[_ ]village|stables|\branch\b|\bbarn\b/.test(s)) return 'safe';
  return 'pvp';
}

/* "Icon in icon": the inner icon is the plain silhouette in its own colour; the outer one is the SAME silhouette
   inflated by a uniform thickness in the zone colour. The zone band is equally wide all around, so the inner icon
   never touches the edge. Every icon is a filled silhouette, so every one gets a full zone-coloured outer shape. */
const ICON_W = { border: 10.4, zone: 7.8, inner: 3 };
const ICON_FIT = (24 / (24 + ICON_W.border)).toFixed(3);
const GREEN_THEMES = ['#9bd25a', '#8fae4a'];

// Flat 2D: same silhouettes and zone rings, solid colours only (no shine gradient, no highlight strokes).
function monIcon(m, { zone = true, flat = false } = {}) {
  const key = monIconKey(m);
  const g = MON_ICONS[key];
  const theme = key === 'quarry' ?((QUARRY_COLORS.find(([re]) => re.test(m.name || m.prefab || '')) || [])[1] || g.color) : g.color;
  const z = zone ? zoneOf(m) : null;
  const zc = z ? ZONES[z].color : null;
  // A green icon on a green safe zone would blend in: its inner copy goes light.
  const inner = z === 'safe' && GREEN_THEMES.includes(theme) ? '#eaf6dc' : theme;
  const extras = (g.hl && !flat ? `<path class="g-hl" d="${g.hl}" stroke-width="${g.hw}"/>` : '')
    + (g.detail ? `<path class="g-detail" d="${g.detail}" stroke-width="${g.dw}"/>` : '')
    + (g.dots ? `<path class="g-detail" d="${g.dots}" stroke-width="${g.dotw}"/>` : '');
  // Icons assembled from overlapping parts (IP helpers) need the nonzero rule; drawn ones use evenodd (CSS).
  const fr = g.nz ? ' style="fill-rule:nonzero"' : '';
  const band = (w, c) => `<path d="${g.d}" fill="${c}" stroke="${c}" stroke-width="${w}" stroke-linejoin="round"/>`;
  const shape = `<path class="g-o" d="${g.d}"${fr} fill="#15130f" stroke-width="${ICON_W.inner}"/>`
    + `<path class="g-f" d="${g.d}"${fr} fill="${inner}"/>`
    + (flat ? '' : `<path class="g-f" d="${g.d}"${fr} fill="url(#fm-shine)"/>`) + extras;
  const zoneShine = flat ? '' : `<path d="${g.d}" fill="url(#fm-shine)" stroke="url(#fm-shine)" stroke-width="${ICON_W.zone}" stroke-linejoin="round"/>`;
  const body = zc
    ? `<g transform="translate(12 12) scale(${ICON_FIT}) translate(-12 -12)">${band(ICON_W.border, '#15130f')}${band(ICON_W.zone, zc)}${zoneShine}${shape}</g>`
    : shape;
  return `<svg class="glyph" viewBox="0 0 24 24" aria-hidden="true">${body}</svg>`;
}
