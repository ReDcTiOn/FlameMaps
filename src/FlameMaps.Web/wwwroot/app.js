'use strict';

/* =========================================================================
   FlameMaps UI — Rust-style, three sections:
     #/maps         catalogue with filters (like a server browser)
     #/generate     crafting-style generation, live terminal, queue/history
     #/map/{id}     the open map with layers, overlays, heatmaps and info
   ========================================================================= */

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

// Monument names follow the page language, like the game client does.
const LANG = (document.documentElement.lang || 'en').toLowerCase();

/* ---------- Icons: square caps and mitred joins to match the game's blocky UI ---------- */
const ICONS = {
  flame: '<path d="M12 2c1 4 6 6 6 12a6 6 0 0 1-12 0c0-3 2-5 3-7 0 3 1.5 4 3 4-1-3 0-6 0-9z"/>',
  hammer: '<path d="M14 4h6v5h-6zM14 6.5H9l-2 2M17 9v11"/>',
  back: '<path d="M15 5 8 12l7 7"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="m20 20-4-4"/>',
  dice: '<rect x="4" y="4" width="16" height="16"/><path d="M9 9h.01M15 15h.01M15 9h.01M9 15h.01" stroke-width="3"/>',
  grid: '<path d="M3 3h18v18H3zM3 9h18M3 15h18M9 3v18M15 3v18"/>',
  diamond: '<path d="M12 3 21 12 12 21 3 12z"/>',
  text: '<path d="M4 6h16M4 12h10M4 18h6"/>',
  layers: '<path d="M12 3 22 8 12 13 2 8z"/><path d="m2 13 10 5 10-5M2 18l10 5 10-5"/>',
  plus: '<path d="M5 12h14M12 5v14"/>',
  minus: '<path d="M5 12h14"/>',
  fit: '<path d="M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5"/>',
  chip: '<rect x="3" y="7" width="18" height="10"/><path d="M7 7V4M12 7V4M17 7V4M7 20v-3M12 20v-3M17 20v-3"/>',
  pulse: '<path d="M3 12h4l2-6 4 12 2-6h6"/>',
  list: '<path d="M4 6h16M4 12h16M4 18h10"/>',
  check: '<path d="M5 12l5 5 9-10"/>',
  x: '<path d="M6 6l12 12M18 6 6 18"/>',
  alert: '<path d="M12 3 22 21H2z"/><path d="M12 10v5M12 18h.01"/>',
  clock: '<circle cx="12" cy="12" r="8"/><path d="M12 8v4l3 2"/>',
  copy: '<path d="M9 9h11v11H9z"/><path d="M5 15H4V4h11v1"/>',
  download: '<path d="M12 3v12M7 10l5 5 5-5M4 20h16"/>',
  image: '<path d="M3 4h18v16H3z"/><path d="m3 17 5-5 4 4 3-3 6 6"/><path d="M15 8h.01" stroke-width="3"/>',
  file: '<path d="M6 2h9l5 5v15H6z"/><path d="M14 2v6h6M9 13h7M9 17h7"/>',
  refresh: '<path d="M20 4v6h-6"/><path d="M20 10A8 8 0 1 0 18 17"/>',
  trash: '<path d="M4 6h16M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7M14 10v7"/>',
  link: '<path d="M10 14 14 10M8 12l-3 3a3 3 0 0 0 4 4l3-3M16 12l3-3a3 3 0 0 0-4-4l-3 3"/>',
  logout: '<path d="M10 4H4v16h6M15 8l4 4-4 4M19 12H9"/>',
  upload: '<path d="M12 16V4M7 9l5-5 5 5M4 20h16"/>',
  open: '<path d="M14 4h6v6M20 4l-9 9M18 14v6H4V6h6"/>',
  castle: '<path d="M4 21V9h3v2h3V9h4v2h3V9h3v12z"/><path d="M10 21v-4a2 2 0 0 1 4 0v4M12 9V3l4 1.5L12 6"/>',
  // Lucide "settings" (ISC licence); drawn with round joins like the original set.
  gear: '<g stroke-linecap="round" stroke-linejoin="round"><path d="M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z"/><circle cx="12" cy="12" r="3"/></g>',
  route: '<path d="M6 19a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM18 9a2 2 0 1 0 0-4 2 2 0 0 0 0 4z"/><path d="M8 17h7a3 3 0 0 0 0-6H9a3 3 0 0 1 0-6h7"/>',
};
const icon = (name, cls = '') => `<svg class="i ${cls}" viewBox="0 0 24 24" aria-hidden="true">${ICONS[name] || ''}</svg>`;
function hydrateIcons(root = document) {
  $$('[data-icon]', root).forEach((el) => { if (!el.querySelector('svg')) el.insertAdjacentHTML('afterbegin', icon(el.dataset.icon)); });
}

/* ---------- Formatting ---------- */
const nf = new Intl.NumberFormat('ru');
const nf1 = new Intl.NumberFormat('ru', { maximumFractionDigits: 1 });
const rtf = new Intl.RelativeTimeFormat('ru', { numeric: 'auto' });
const fmt = (n) => nf.format(Math.round(n ?? 0));
const fmt1 = (n) => nf1.format(n ?? 0);
const fmtDur = (sec) => { const s = Math.max(0, Math.round(sec)); return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`; };
const fmtMB = (b) => `${(b / 1048576).toFixed(0)} МБ`;
const fmtGB = (b) => (b / 1073741824).toFixed(1).replace('.', ',');
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
function ago(iso) {
  if (!iso) return '';
  const diff = (new Date(iso) - Date.now()) / 1000;
  const abs = Math.abs(diff);
  if (abs < 60) return 'только что';
  if (abs < 3600) return rtf.format(Math.round(diff / 60), 'minute');
  if (abs < 86400) return rtf.format(Math.round(diff / 3600), 'hour');
  return rtf.format(Math.round(diff / 86400), 'day');
}
const plural = (n, one, few, many) => { const m10 = n % 10, m100 = n % 100; return m10 === 1 && m100 !== 11 ? one : m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14) ? few : many; };

/* ---------- Domain ---------- */
const BIOME = {
  Arid: { ru: 'Пустыня', color: '#d6b46c' },
  Temperate: { ru: 'Лес', color: '#6a9a4c' },
  Tundra: { ru: 'Тундра', color: '#8c9a86' },
  Arctic: { ru: 'Снег', color: '#dde4e6' },
  Jungle: { ru: 'Джунгли', color: '#3a8a5a' },
};
const ENTITY_RU = {
  TreeEntity: 'Деревья', BushEntity: 'Кусты', OreResourceEntity: 'Руда', CollectibleEntity: 'Подбираемое',
  ResourceEntity: 'Ресурсы', LootContainer: 'Ящики', MetalDetectorSource: 'Клады', JunkPile: 'Мусорные кучи',
  JunkPileWater: 'Мусор на воде', Door: 'Двери', TrainSignal: 'Ж/д сигналы', VineSwingingTree: 'Лианы',
  DoorManipulator: 'Механизмы дверей', NPCPlayer: 'NPC', DiveSite: 'Места для дайвинга',
};
// FPS-heavy prefab groups in the .map (trees/bushes are server entities, counted separately).
const HEAVY_PREFAB = /rock|cliff|formation/;
const HEAVY_ENTITIES = ['TreeEntity', 'BushEntity'];
const SIZE_PRESETS = [3000, 3500, 4000, 4500];

// Monument categories by prefab path; the game's own MonumentType is too inconsistent for colouring.
const CATS = [
  { id: 'safe', ru: 'Безопасные зоны', color: '#9bc45a', test: /compound|bandit_town|outpost\b/ },
  { id: 'sea', ru: 'Побережье и море', color: '#79acd6', test: /harbor|fishing_village|lighthouse|ferry_terminal|oilrig|offshore|underwater_lab/ },
  { id: 'big', ru: 'Крупные монументы', color: '#f1ece4', test: /airfield|launch_site|military|power_plant|powerplant|water_treatment|trainyard|excavator|radtown|arctic_research|missile_silo|nuclear|sphere_tank|satellite|junkyard|ziggurat|sewer/ },
  { id: 'quarry', ru: 'Карьеры', color: '#d8b23c', test: /quarry/ },
  { id: 'settle', ru: 'Поселения и фермы', color: '#c9a27a', test: /stables|ranch|barn|apartment|cabin/ },
  { id: 'road', ru: 'Придорожные', color: '#a8a29a', test: /gas_station|supermarket|warehouse|mining_outpost|roadside/ },
];
const OTHER = { id: 'other', ru: 'Прочие', color: '#d9d4cc' };
const catOf = (m) => CATS.find((c) => c.test.test((m.prefab || '').toLowerCase())) || OTHER;

// Every monument the procedural generator can place, for the "on this map / missing" checklist. A map monument
// matches by its English name (map.json); the prefab fragment is only a fallback for one exported without a name
// (names are unambiguous, prefabs are not: Sewer Branch is radtown_small_3). [id, Russian, English names, prefab]
const MONUMENT_CATALOG = [
  ['outpost', 'Аванпост', ['Outpost'], 'monument/medium/compound'],
  ['bandit', 'Лагерь бандитов', ['Bandit Camp'], 'bandit_town'],
  ['fishing', 'Рыбацкая деревня', ['Fishing Village'], 'fishing_village_b'],
  ['fishing_large', 'Большая рыбацкая деревня', ['Large Fishing Village'], 'fishing_village_a'],
  ['ranch', 'Ранчо', ['Ranch'], 'stables_a'],
  ['barn', 'Большой амбар', ['Large Barn'], 'stables_b'],
  ['harbor', 'Порт', ['Harbor', 'Large Harbor', 'Small Harbor'], 'harbor/harbor_'],
  ['ferry', 'Паромный терминал', ['Ferry Terminal'], 'ferry_terminal'],
  ['lighthouse', 'Маяк', ['Lighthouse'], 'monument/lighthouse/'],
  ['oilrig', 'Нефтяная вышка', ['Oil Rig'], 'oilrig_2'],
  ['oilrig_large', 'Большая нефтяная вышка', ['Large Oil Rig'], 'oilrig_1'],
  ['underwater_lab', 'Подводная лаборатория', ['Underwater Lab'], 'underwater_lab'],
  ['launch_site', 'Космодром', ['Launch Site'], 'launch_site'],
  ['airfield', 'Аэродром', ['Airfield'], 'monument/large/airfield'],
  ['military_tunnel', 'Военные туннели', ['Military Tunnel'], 'military_tunnel'],
  ['powerplant', 'Электростанция', ['Power Plant'], 'powerplant'],
  ['water_treatment', 'Очистные сооружения', ['Water Treatment Plant'], 'water_treatment_plant'],
  ['trainyard', 'Железнодорожное депо', ['Train Yard'], 'trainyard'],
  ['excavator', 'Гигантский экскаватор', ['Giant Excavator Pit'], 'excavator'],
  ['arctic_base', 'Арктическая база', ['Arctic Research Base'], 'arctic_research_base'],
  ['missile_silo', 'Ракетная шахта', ['Missile Silo'], 'nuclear_missile_silo'],
  ['military_base', 'Заброшенная военная база', ['Abandoned Military Base'], 'military_bases/'],
  ['dome', 'Сфера', ['The Dome'], 'sphere_tank'],
  ['satellite', 'Спутниковая тарелка', ['Satellite Dish'], 'satellite_dish'],
  ['junkyard', 'Свалка', ['Junkyard'], 'monument/medium/junkyard'],
  ['sewer', 'Канализационный отвод', ['Sewer Branch'], ''],
  ['radtown', 'Радтаун', ['Radtown'], ''],
  ['ziggurat', 'Зиккурат в джунглях', ['Jungle Ziggurat'], 'jungle_ziggurat'],
  ['apartments', 'Жилой комплекс', ['Apartment Complex'], 'apartments_complex'],
  ['quarry_sulfur', 'Серный карьер', ['Sulfur Quarry'], ''],
  ['quarry_stone', 'Каменный карьер', ['Stone Quarry'], ''],
  ['quarry_hqm', 'Карьер МВК', ['HQM Quarry'], ''],
  ['gas_station', 'Заправка Oxum', ["Oxum's Gas Station"], 'gas_station'],
  ['supermarket', 'Заброшенный супермаркет', ['Abandoned Supermarket'], 'supermarket'],
  ['mining_outpost', 'Шахтёрский пост', ['Mining Outpost'], 'roadside/warehouse'],
  ['cabins', 'Заброшенные хижины', ['Abandoned Cabins'], 'swamp_c'],
].map(([id, ru, names, prefab]) => {
  // What the icon and category are drawn from: the prefab plus the name (the icon rules look at both).
  const sample = { prefab: `${prefab || id} ${names[0]}`.toLowerCase(), name: names[0] };
  // Category from the prefab alone when it tells ("Mining Outpost" must not land among the safe zones), else from the name.
  const byPrefab = prefab ? catOf({ prefab }) : OTHER;
  return { id, ru, names: names.map((n) => n.toLowerCase()), prefab, en: names[0], sample, cat: byPrefab !== OTHER ? byPrefab : catOf(sample) };
});
const catalogMatch = (c, m) => {
  const name = (m.name || '').trim().toLowerCase();
  return name ? c.names.includes(name) : !!c.prefab && (m.prefab || '').toLowerCase().includes(c.prefab);
};

const OVERLAYS = [
  { id: 'roads', ru: 'Дороги', color: '#d7c49a', style: { weight: 2.5, opacity: 0.9 } },
  { id: 'rails', ru: 'Железная дорога', color: '#1d1b18', style: { weight: 3.5, opacity: 0.95, dashArray: '6 4' } },
  { id: 'rivers', ru: 'Реки', color: '#5fa8d3', style: { weight: 3, opacity: 0.85 } },
  { id: 'powerlines', ru: 'ЛЭП', color: '#f0d060', style: { weight: 1.5, opacity: 0.9, dashArray: '2 5' } },
  // The cargo ship's loop around the island (the server computes it at start). Drawn like the game / RustMaps:
  // faint wide dashes cut in metres (see cargoDashes / styleCargo).
  { id: 'cargo', ru: 'Путь карго', color: '#c3cfd0', style: { weight: 1, opacity: 0.11, lineCap: 'butt', lineJoin: 'round' } },
];
const HEATS = [
  { id: 'trees', ru: 'Деревья', hint: 'главная нагрузка на FPS' },
  { id: 'bushes', ru: 'Кусты', hint: '' },
  { id: 'ores', ru: 'Руда', hint: 'камни с ресурсами' },
];

// Generation checklist: ranges follow the backend's progress markers.
const STEPS = [
  { to: 16, ru: 'Запуск сервера и Oxide' },
  { to: 38, ru: 'Рельеф и эрозия' },
  { to: 58, ru: 'Реки, монументы, дороги' },
  { to: 79, ru: 'Скалы, пещеры, детали' },
  { to: 87, ru: 'Сохранение мира' },
  { to: 93, ru: 'Спавн объектов, навмеш' },
  { to: 100, ru: 'Рендер и экспорт карты' },
];
// A map whose .map is edited runs the server twice: generation and editing are 0–75% of the bar (measured: ~3/4 of
// the time), the check of the edited map 75–100%.
const STEPS_TWO_PASS = [
  ...STEPS.slice(0, 6).map((s) => ({ to: Math.round(s.to * 0.75), ru: s.ru })),
  { to: 75, ru: 'Правка карты: джунгли, леса, скалы' },
  { to: 83, ru: 'Проверка: загрузка готовой карты' },
  { to: 97, ru: 'Проверка: спавн объектов' },
  { to: 100, ru: 'Рендер и экспорт карты' },
];
// An uploaded map is only loaded and measured (the backend's LoadStages).
const STEPS_LOAD = [
  { to: 5, ru: 'Запуск сервера и Oxide' },
  { to: 32, ru: 'Загрузка карты' },
  { to: 88, ru: 'Спавн объектов, навмеш' },
  { to: 100, ru: 'Рендер и экспорт карты' },
];
const STATUS_RU = { Queued: 'В очереди', Running: 'Генерация', Done: 'Готово', Failed: 'Ошибка' };

/* "Lightness" for the condition bar: fewer trees/bushes/rocks per km² = longer, greener bar. */
function lightness(m) {
  const d = m.summary?.density;
  if (!d) return null;
  const t = clamp((14000 - d) / 12000, 0.06, 1);
  return { pct: Math.round(t * 100), color: t > 0.5 ? '#8ab04a' : t > 0.25 ? '#d8b23c' : '#c5503a' };
}

/* ---------- State ---------- */
const prefs = loadPrefs();
const DEFAULT_FILTERS = () => ({ q: '', status: 'all', kind: 'all', size: 'all', densityMax: 14000, biomeMax: { Arid: 100, Temperate: 100, Tundra: 100, Arctic: 100, Jungle: 100 }, mons: [] });
const state = {
  page: 'maps', mapId: null, lastMapId: prefs.lastMapId || null,
  maps: [], sig: '', status: null, names: {}, meta: {}, extra: {},
  filters: DEFAULT_FILTERS(), sort: prefs.sort || 'new', view: prefs.view || 'grid',
  tab: prefs.tab || 'overview', activeMon: null, monCheck: 'all',
  statusPrev: null, infoSig: '', curSig: '', viewerFor: null, fitZoom: 0,
  layers: {
    grid: true, labels: false,
    cats: { safe: true, sea: true, big: true, quarry: true, settle: true, road: true, other: true, minor: false },
    overlays: { roads: false, rails: false, rivers: false, powerlines: false, cargo: true },
    heat: null,
    ...(prefs.layers || {}),
  },
  size: prefs.size || '4000', customSize: prefs.customSize || 3750,
};
// Layers saved before the cargo path existed: it starts switched on, like on the in-game map.
if (state.layers.overlays.cargo === undefined) state.layers.overlays = { ...state.layers.overlays, cargo: true };
let leaflet = null;
const L_ = { grid: null, cats: {}, overlays: {}, heat: null, pins: new Map(), bounds: null, proj: null };

function loadPrefs() { try { return JSON.parse(localStorage.getItem('flamemaps.prefs') || '{}'); } catch { return {}; } }
function savePrefs() {
  try {
    localStorage.setItem('flamemaps.prefs', JSON.stringify({
      tab: state.tab, layers: state.layers, size: state.size, customSize: state.customSize, sort: state.sort, view: state.view, lastMapId: state.lastMapId,
      lighten: state.lighten, genTab: state.genTab, logOpen: !!prefs.logOpen,
    }));
  } catch { /* private mode */ }
}

/* ---------- API ---------- */
async function api(path, opts = {}) {
  // X-FlameMaps marks requests from our own page; the server rejects mutating calls without it.
  const res = await fetch(path, { headers: { 'Content-Type': 'application/json', 'X-FlameMaps': '1' }, ...opts });
  if (res.status === 204) return null;
  const body = await res.json().catch(() => null);
  if (!res.ok) throw new Error(body?.error || `Ошибка ${res.status}`);
  return body;
}
async function loadNames() {
  if (LANG === 'en') return;
  try { state.names = await api(`/api/names/${encodeURIComponent(LANG)}`); } catch { /* English fallback */ }
}
// Admins read raw files; a viewer with a shared link only gets the public copies under /p/{publicId}/.
const fileUrl = (job, name) => (state.mode === 'viewer'
  ? `/p/${encodeURIComponent(job.publicId)}/${encodeURIComponent(name)}`
  : `/files/${encodeURIComponent(job.id)}/${encodeURIComponent(name)}`) + `?v=${encodeURIComponent(job.finishedAt || '')}`;
const shareUrl = (job) => `${location.origin}/m/${encodeURIComponent(job.publicId)}`;
const thumbUrl = (job) => fileUrl(job, job.hasThumb ? 'thumb.jpg' : 'map.jpg');
const ruName = (en) => state.names[en] || en;
const byId = (id) => state.maps.find((m) => m.id === id);

// Generated maps are named by their seed; uploaded ones by the name the admin gave them.
const isCustom = (m) => m.kind === 'Custom';
const isLight = (m) => !!(m.lighten || m.lightened);
// Uploaded and lightened maps are files of their own: a server loads them through server.levelurl.
const needsLevelUrl = (m) => isCustom(m) || isLight(m);
const kindTag = (m) => (isCustom(m) ? '<span class="kind">Загружена</span>' : isLight(m) ? '<span class="kind light">Настроенная</span>' : '');
const mapTitle = (m) => (isCustom(m) ? m.name || 'Загруженная карта' : `Сид ${m.seed}`);
const mapLabel = (m) => (isCustom(m) ? `${m.name || 'карта'}${m.size ? ` · ${m.size}` : ''}` : `${m.size} · ${m.seed}`);
const sizeTxt = (m) => m.size || '—';
const sizeM = (m) => (m.size ? `${m.size} м` : 'размер после обработки');
const kindTxt = (m) => (isCustom(m) ? 'Загруженная карта' : isLight(m) ? 'Процедурная карта со своими настройками' : 'Процедурная карта');
// The map's own download link on this site (uploaded and edited maps, panel generator with a public address);
// null when the server cannot hand it out, then the admin hosts the .map elsewhere.
const levelUrl = (m) => (state.status?.levelBase && m.levelToken && m.mapFile
  ? `${state.status.levelBase}/internal/level/${encodeURIComponent(m.levelToken)}.map` : null);
const levelUrlOrPlaceholder = (m) => levelUrl(m) || `https://ваш-хостинг/${m.mapFile || 'map.map'}`;
const cfgText = (m) => (needsLevelUrl(m) ? `server.levelurl "${levelUrlOrPlaceholder(m)}"` : `server.seed ${m.seed}\nserver.worldsize ${m.size}`);

/* ---------- Routing ---------- */
function parseRoute() {
  const h = decodeURIComponent(location.hash.replace(/^#/, ''));
  if (h.startsWith('/map/')) return { page: 'map', id: h.slice(5) };
  if (h.startsWith('/build/')) return { page: 'build', id: h.slice(7) };
  // Old addresses of the sections that were inside Generation.
  if (h === '/upload' || h === '/generate/upload') return { page: 'upload' };
  if (h === '/monuments' || h === '/generate/monuments') return { page: 'monuments' };
  if (h.startsWith('/generate')) return { page: 'generate' };
  if (/^\d+-\d+$/.test(h)) return { page: 'map', id: h }; // old links: #3500-12345
  return { page: 'maps' };
}
const go = (hash) => { if (location.hash !== hash) location.hash = hash; else applyRoute(); };

function applyRoute() {
  if (state.mode !== 'admin') return; // viewer and locked pages have a single fixed screen
  const r = parseRoute();
  if ((r.page === 'map' || r.page === 'build') && state.maps.length && !byId(r.id)) { go('#/maps'); return; }
  // A map still being made opens on its build page; a finished one on its map page.
  if (r.page === 'map' && byId(r.id) && byId(r.id).status !== 'Done') { go(`#/build/${r.id}`); return; }
  if (r.page === 'build' && byId(r.id)?.status === 'Done') { go(`#/map/${r.id}`); return; }
  const changedMap = (r.page === 'map' || r.page === 'build') && r.id !== state.mapId;
  state.page = r.page;
  if (r.page === 'map' || r.page === 'build') {
    if (changedMap) { state.mapId = r.id; state.activeMon = null; state.infoSig = ''; state.buildSig = ''; }
  }
  if (r.page === 'map') {
    state.lastMapId = r.id;
    savePrefs();
  }
  $$('.page').forEach((p) => { p.hidden = p.id !== `page-${state.page}`; });
  renderNav();
  renderPage(true);
  window.scrollTo(0, 0);
}
window.addEventListener('hashchange', applyRoute);

function renderPage(force = false) {
  if (state.page === 'maps') renderCatalogue();
  else if (state.page === 'generate') renderGenerate(force);
  else if (state.page === 'upload') { /* static page */ }
  else if (state.page === 'monuments') { renderCustomPanel(); loadGenMonuments(); }
  else if (state.page === 'build') renderBuild(force);
  else renderMapPage(force);
}

/* ---------- Polling ---------- */
async function refresh() {
  let active = false;
  try {
    const [status, maps] = await Promise.all([api('/api/status'), api('/api/maps')]);
    state.status = status;
    active = maps.some((m) => m.status === 'Queued' || m.status === 'Running');
    const sig = JSON.stringify(maps);
    if (sig !== state.sig) await applyMaps(maps, sig);
    renderHud();
  } catch (e) {
    state.status = null;
    renderHud(e.message);
  }
  setTimeout(refresh, active ? 2000 : 8000);
}

async function applyMaps(maps, sig) {
  const prevDone = state.maps.filter((m) => m.status === 'Done').length;
  notifyTransitions(maps);
  state.maps = maps;
  state.sig = sig;
  if (maps.filter((m) => m.status === 'Done').length !== prevDone) await loadNames();
  if ((state.page === 'map' || state.page === 'build') && !byId(state.mapId)) { go('#/maps'); return; }
  if (state.lastMapId && !byId(state.lastMapId)) { state.lastMapId = null; savePrefs(); }
  renderNav();
  renderPage();
}

function notifyTransitions(maps) {
  const prev = state.statusPrev;
  state.statusPrev = Object.fromEntries(maps.map((m) => [m.id, m.status]));
  if (!prev) return;
  for (const m of maps) {
    const was = prev[m.id];
    if (!was || was === m.status) continue;
    // Watching that very job: its page switches to the map by itself, no toast needed.
    const watching = state.page === 'build' && state.mapId === m.id;
    if (m.status === 'Done' && !watching) toast(`${isCustom(m) ? 'Карта обработана' : `Карта ${m.seed} готова`}`, { kind: 'ok', sign: '+1', onAction: () => go(`#/map/${m.id}`) });
    if (m.status === 'Failed' && !watching) toast('Генерация сорвалась', { kind: 'err', sign: '!', onAction: () => go(`#/build/${m.id}`) });
  }
}

/* ---------- Top bar ---------- */
function renderNav() {
  // A map's page belongs to the catalogue; a job being made, to generation.
  const navPage = state.page === 'build' ? 'generate' : state.page === 'map' ? 'maps' : state.page;
  $$('.nav a[data-page]').forEach((a) => a.classList.toggle('on', a.dataset.page === navPage));
  const done = state.maps.filter((m) => m.status === 'Done').length;
  $('#navMapsN').textContent = done || '';
  const activeN = state.maps.filter((m) => m.status === 'Running' || m.status === 'Queued').length;
  $('#navGenN').hidden = !activeN;
  $('#navGenN').textContent = activeN;
}

function setVital(id, pct, text, bad = false) {
  const el = $(id);
  el.classList.toggle('bad', bad);
  el.querySelector('.track i').style.width = `${clamp(pct, 0, 100)}%`;
  el.querySelector('.track span').textContent = text;
}
function renderHud(error) {
  const s = state.status;
  if (error || !s) {
    setVital('#vRam', 0, 'Нет связи с сервисом', true);
    setVital('#vGen', 0, '—');
    setVital('#vQueue', 0, '—');
    return;
  }
  const used = s.serverRamBytes || 0;
  const total = s.totalRamBytes || 1;
  setVital('#vRam', (used / total) * 100, used ? `RAM ${fmtGB(used)} / ${fmtGB(total)} ГБ` : 'RAM · сервер выключен');
  const cur = state.maps.find((m) => m.id === s.current);
  if (s.problem) setVital('#vGen', 0, s.problem, true);
  else setVital('#vGen', cur ? cur.progress : 0, cur ? `Генерация ${cur.progress}%` : 'Генерация · простой');
  setVital('#vQueue', (s.queued / 5) * 100, `Очередь ${s.queued}`);
  // An open job list follows the progress.
  if (!$('#queuePop').hidden) $('#queuePop').innerHTML = queuePopHtml();
}

/* ---------- Shared bits ---------- */
const queued = () => state.maps.filter((m) => m.status === 'Queued').sort((a, b) => new Date(a.createdAt) - new Date(b.createdAt));
const queuePosition = (job) => queued().findIndex((m) => m.id === job.id) + 1;
function avgDuration(size) {
  const done = state.maps.filter((m) => m.status === 'Done' && m.startedAt && m.finishedAt);
  const pick = done.filter((m) => m.size === size);
  const src = pick.length ? pick : done;
  if (!src.length) return 300;
  return src.reduce((a, m) => a + (new Date(m.finishedAt) - new Date(m.startedAt)) / 1000, 0) / src.length;
}
const remaining = (job) => avgDuration(job.size) - (job.startedAt ? (Date.now() - new Date(job.startedAt)) / 1000 : 0);

function slotHtml(m, { tag = 'div', extra = '' } = {}) {
  const title = `${mapLabel(m)} — ${STATUS_RU[m.status]}`;
  const open = `<${tag} class="slot ${m.status === 'Failed' ? 'failed' : ''} ${extra}" title="${esc(title)}">`;
  const close = `</${tag}>`;
  if (m.status === 'Done') {
    const l = lightness(m);
    return `${open}<img src="${thumbUrl(m)}" alt="" loading="lazy" decoding="async"><span class="amt">${m.size}</span>${l ? `<span class="cond" style="height:${l.pct}%;background:${l.color}"></span>` : ''}${close}`;
  }
  if (m.status === 'Running') return `${open}<span class="craft" style="height:${m.progress || 0}%"></span><span class="timer" data-eta="${esc(m.id)}">${fmtDur(Math.max(0, remaining(m)))}</span>${close}`;
  if (m.status === 'Queued') return `${open}<span class="q">${queuePosition(m)}</span><span class="ic-mid">${icon('clock')}</span><span class="amt">${m.size}</span>${close}`;
  return `${open}<span class="ic-mid">${icon('alert')}</span><span class="amt">${m.size}</span>${close}`;
}

function biomeBar(biomes, cls = '') {
  const e = Object.entries(biomes || {});
  if (!e.length) return '';
  return `<div class="biomes ${cls}">${e.map(([k, v]) => `<i style="width:${(v * 100).toFixed(2)}%;background:${BIOME[k]?.color || '#888'}" title="${esc(BIOME[k]?.ru || k)} ${(v * 100).toFixed(0)}%"></i>`).join('')}</div>`;
}

/* =========================================================================
   Catalogue
   ========================================================================= */
function filtersActive() {
  const f = state.filters;
  return !!(f.q || f.status !== 'all' || f.kind !== 'all' || f.size !== 'all' || f.densityMax < 14000 || f.mons.length || Object.values(f.biomeMax).some((v) => v < 100));
}

function passes(m) {
  const f = state.filters;
  if (f.q && !String(m.seed).includes(f.q.trim()) && !(m.name || '').toLowerCase().includes(f.q.trim().toLowerCase())) return false;
  if (f.kind === 'Light' ? !isLight(m) : f.kind !== 'all' && (m.kind || 'Procedural') !== f.kind) return false;
  if (f.status === 'done' && m.status !== 'Done') return false;
  if (f.status === 'active' && !(m.status === 'Running' || m.status === 'Queued')) return false;
  if (f.status === 'failed' && m.status !== 'Failed') return false;
  if (f.size !== 'all') {
    if (f.size === 'other' ? SIZE_PRESETS.includes(m.size) : m.size !== Number(f.size)) return false;
  }
  const needsData = f.densityMax < 14000 || f.mons.length || Object.values(f.biomeMax).some((v) => v < 100);
  if (needsData) {
    const s = m.summary;
    if (!s) return false;
    if (f.densityMax < 14000 && s.density > f.densityMax) return false;
    for (const [k, max] of Object.entries(f.biomeMax)) if (max < 100 && (s.biomes?.[k] || 0) * 100 > max) return false;
    for (const name of f.mons) if (!(s.monumentNames || []).includes(name)) return false;
  }
  return true;
}

function sorted(list) {
  const by = {
    new: (a, b) => new Date(b.createdAt) - new Date(a.createdAt),
    light: (a, b) => (a.summary?.density ?? 1e9) - (b.summary?.density ?? 1e9),
    monuments: (a, b) => (b.summary?.monuments ?? -1) - (a.summary?.monuments ?? -1),
    size: (a, b) => a.size - b.size || new Date(b.createdAt) - new Date(a.createdAt),
  }[state.sort];
  return [...list].sort(by);
}

let filtersSig = '';
function renderFilterControls() {
  const done = state.maps.filter((m) => m.status === 'Done' && m.summary);
  // Rebuild dynamic option lists only when the set of maps changes.
  const sig = state.maps.map((m) => m.id + m.status).join() + '|' + Object.keys(state.names).length;
  if (sig === filtersSig) return;
  filtersSig = sig;

  const f = state.filters;
  const sizes = [...new Set([...SIZE_PRESETS, ...state.maps.map((m) => m.size)])].sort((a, b) => a - b);
  const cnt = (s) => state.maps.filter((m) => m.size === s).length;
  const other = state.maps.filter((m) => !SIZE_PRESETS.includes(m.size)).length;
  $('#fSize').innerHTML = [`<button type="button" data-v="all" class="${f.size === 'all' ? 'on' : ''}">Любой</button>`]
    .concat(SIZE_PRESETS.map((s) => `<button type="button" data-v="${s}" class="${f.size === String(s) ? 'on' : ''}">${s}<span class="n">${cnt(s) || ''}</span></button>`))
    .concat(other || sizes.some((s) => !SIZE_PRESETS.includes(s)) ? [`<button type="button" data-v="other" class="${f.size === 'other' ? 'on' : ''}">Другие<span class="n">${other || ''}</span></button>`] : [])
    .join('');

  $('#fBiomes').innerHTML = Object.entries(BIOME).map(([k, b]) => `
    <label class="brange"><span><i style="--c:${b.color}"></i>${b.ru}</span><input type="range" min="0" max="100" step="5" value="${f.biomeMax[k]}" data-biome="${k}" aria-label="${b.ru}, не больше"><b>${f.biomeMax[k] < 100 ? f.biomeMax[k] + '%' : 'любой'}</b></label>`).join('');

  const counts = new Map();
  done.forEach((m) => (m.summary.monumentNames || []).forEach((n) => counts.set(n, (counts.get(n) || 0) + 1)));
  const names = [...counts.keys()].sort((a, b) => ruName(a).localeCompare(ruName(b), 'ru'));
  $('#fMons').innerHTML = names.length
    ? names.map((n) => `<label class="check ${f.mons.includes(n) ? 'on' : ''}"><input type="checkbox" data-mon="${esc(n)}" ${f.mons.includes(n) ? 'checked' : ''}>${esc(ruName(n))}<span class="n">${counts.get(n)}</span></label>`).join('')
    : '<p class="muted-p">Появится после первой готовой карты.</p>';
}

function renderCatalogue() {
  renderFilterControls();
  const list = sorted(state.maps.filter(passes));
  $('#foundN').textContent = state.maps.length ? `Найдено ${list.length} из ${state.maps.length}` : '';

  // Latest finished map as a banner, unless the user is filtering.
  const latest = [...state.maps].filter((m) => m.status === 'Done').sort((a, b) => new Date(b.finishedAt) - new Date(a.finishedAt))[0];
  $('#hero').innerHTML = latest && !filtersActive() ? heroBanner(latest) : '';

  const box = $('#cards');
  box.className = `cards ${state.view === 'list' ? 'list' : ''}`;
  if (!state.maps.length) {
    box.innerHTML = `<div class="cards-empty"><h3>Карт пока нет</h3><p>Создайте первую — RustDedicated соберёт её за несколько минут.</p><a class="btn green" href="#/generate">${icon('hammer')}К генерации</a><span class="note">начни отсюда ↑</span></div>`;
    return;
  }
  if (!list.length) {
    box.innerHTML = `<div class="cards-empty"><h3>Ничего не найдено</h3><p>Ослабьте фильтры слева.</p><button class="btn" type="button" data-reset>Сбросить фильтры</button></div>`;
    return;
  }
  box.innerHTML = state.view === 'list'
    ? `<div class="list-head"><span></span><span>Карта</span><span>Монументы</span><span>Деревья</span><span>Нагрузка</span><span>Пещеры</span><span>Статус</span></div>${list.map(listRow).join('')}`
    : list.map(card).join('');
}

function heroBanner(m) {
  const s = m.summary || {};
  const l = lightness(m);
  return `
    <div class="hero-banner">
      <a class="hero-img" href="#/map/${esc(m.id)}"><img src="${thumbUrl(m)}" alt="">${l ? `<span class="cond" style="height:${l.pct}%;background:${l.color}"></span>` : ''}</a>
      <div class="hero-text">
        <span class="hero-kicker">Последняя карта · ${ago(m.finishedAt)}</span>
        <h2>${esc(mapTitle(m))}</h2>
        <p>${kindTxt(m)} ${sizeM(m)}${s.biomes ? ' · ' + Object.entries(s.biomes).slice(0, 3).map(([k, v]) => `${BIOME[k]?.ru || k} ${(v * 100).toFixed(0)}%`).join(', ') : ''}</p>
        <div class="hero-stats">
          <div><small>Суша</small><b>${fmt1(s.landKm2)} км²</b></div>
          <div><small>Монументы</small><b>${s.monuments ?? '—'}</b></div>
          <div><small>Деревья</small><b>${fmt(s.trees)}</b></div>
          <div><small>Нагрузка</small><b>${fmt(s.density)}</b></div>
          <div><small>Пещеры</small><b>${s.caves ?? '—'}</b></div>
        </div>
        <div class="hero-actions">
          <a class="btn green" href="#/map/${esc(m.id)}">${icon('open')}Открыть карту</a>
          ${m.mapFile ? `<a class="btn" href="${fileUrl(m, m.mapFile)}" download>${icon('download')}.map · ${fmtMB(m.mapFileBytes)}</a>` : ''}
          <button class="btn" type="button" data-copycfg="${esc(m.id)}">${icon('copy')}server.cfg</button>
        </div>
      </div>
    </div>`;
}

function card(m) {
  const s = m.summary || {};
  const href = `#/map/${esc(m.id)}`;
  let img, body;
  if (m.status === 'Done') {
    const l = lightness(m);
    img = `<div class="mcard-img"><img src="${thumbUrl(m)}" alt="" loading="lazy" decoding="async">${kindTag(m)}<span class="size">${sizeTxt(m)}</span>${l ? `<span class="cond" style="height:${l.pct}%;background:${l.color}"></span>` : ''}</div>`;
    body = `<div class="mcard-meta">${fmt1(s.landKm2)} км² суши · ${s.monuments ?? '—'} ${plural(s.monuments || 0, 'монумент', 'монумента', 'монументов')} · ${ago(m.finishedAt)}</div>
      <div class="mini"><div><small>Деревья</small><b>${fmt(s.trees)}</b></div><div><small>Нагрузка</small><b>${fmt(s.density)}</b></div><div><small>Пещеры</small><b>${s.caves ?? '—'}</b></div></div>
      ${biomeBar(s.biomes)}`;
  } else if (m.status === 'Running') {
    // Once the server has drawn the terrain, the card shows the map itself instead of the empty crafting slot.
    const prev = m.previewVersion ? `<img src="${fileUrl(m, 'preview.jpg')}&p=${m.previewVersion}" alt="" decoding="async">` : `<span class="craft" style="height:${m.progress || 0}%"></span>`;
    img = `<div class="mcard-img ${m.previewVersion ? 'has-prev' : ''}">${prev}<span class="timer" data-eta="${esc(m.id)}">${fmtDur(Math.max(0, remaining(m)))}</span><span class="status Running">Генерация ${m.progress}%</span><span class="size">${sizeTxt(m)}</span></div>`;
    body = `<div class="mcard-meta">${esc(m.stage || '')}</div><div class="pbar"><i style="width:${m.progress}%"></i></div>`;
  } else if (m.status === 'Queued') {
    img = `<div class="mcard-img"><span class="ic-mid">${icon('clock')}</span><span class="status Queued">В очереди №${queuePosition(m)}</span><span class="size">${sizeTxt(m)}</span></div>`;
    body = `<div class="mcard-meta">Ожидание ≈ ${Math.ceil((avgDuration(m.size) * queuePosition(m)) / 60)} мин</div>`;
  } else {
    img = `<div class="mcard-img failed"><span class="ic-mid">${icon('alert')}</span><span class="status Failed">Ошибка</span><span class="size">${sizeTxt(m)}</span></div>`;
    body = `<div class="mcard-meta">${esc(m.error || '')}</div>`;
  }
  // The kind tag sits on the picture (top left, like the size on the right), so every title is one line and cards line up.
  return `<a class="mcard" href="${href}">${img}<div class="mcard-body"><div class="mcard-title" title="${esc(mapTitle(m))}">${esc(mapTitle(m))}</div>${body}</div></a>`;
}

function listRow(m) {
  const s = m.summary || {};
  const l = lightness(m);
  const dens = m.status === 'Done' ? `<span class="v ${l && l.pct > 50 ? 'good' : l && l.pct <= 25 ? 'bad' : ''}">${fmt(s.density)}</span>` : '<span class="v">—</span>';
  const state_ = m.status === 'Running' ? `${STATUS_RU.Running} ${m.progress}%` : m.status === 'Queued' ? `№${queuePosition(m)} в очереди` : STATUS_RU[m.status];
  return `<a class="lrow" href="#/map/${esc(m.id)}">
    ${slotHtml(m)}
    <span class="lrow-main"><b>${esc(mapTitle(m))}</b><small>${kindTag(m)}${sizeM(m)} ${biomeBar(s.biomes)} ${m.status === 'Done' ? ago(m.finishedAt) : esc(m.stage || m.error || '')}</small></span>
    <span class="v">${s.monuments ?? '—'}</span>
    <span class="v">${m.status === 'Done' ? fmt(s.trees) : '—'}</span>
    ${dens}
    <span class="v">${m.status === 'Done' ? s.caves ?? '—' : '—'}</span>
    <span><span class="status ${m.status}">${state_}</span></span>
  </a>`;
}

// Catalogue controls
$('#q').addEventListener('input', (e) => { state.filters.q = e.target.value; renderCatalogue(); });
function bindChips(sel, apply) {
  $(sel).addEventListener('click', (e) => {
    const b = e.target.closest('button[data-v]');
    if (!b) return;
    $$(`${sel} button`).forEach((x) => x.classList.toggle('on', x === b));
    apply(b.dataset.v);
  });
}
bindChips('#fStatus', (v) => { state.filters.status = v; renderCatalogue(); });
bindChips('#fKind', (v) => { state.filters.kind = v; renderCatalogue(); });
bindChips('#fSize', (v) => { state.filters.size = v; renderCatalogue(); });
bindChips('#fSort', (v) => { state.sort = v; savePrefs(); renderCatalogue(); });
bindChips('#fView', (v) => { state.view = v; savePrefs(); renderCatalogue(); });
$('#fDensity').addEventListener('input', (e) => {
  state.filters.densityMax = Number(e.target.value);
  $('#fDensityVal').textContent = state.filters.densityMax < 14000 ? `${fmt(state.filters.densityMax)} / км²` : 'любая';
  renderCatalogue();
});
$('#fBiomes').addEventListener('input', (e) => {
  const k = e.target.dataset.biome;
  if (!k) return;
  state.filters.biomeMax[k] = Number(e.target.value);
  e.target.nextElementSibling.textContent = e.target.value < 100 ? `${e.target.value}%` : 'любой';
  renderCatalogue();
});
$('#fMons').addEventListener('change', (e) => {
  const n = e.target.dataset.mon;
  if (!n) return;
  const set = new Set(state.filters.mons);
  e.target.checked ? set.add(n) : set.delete(n);
  state.filters.mons = [...set];
  e.target.closest('.check').classList.toggle('on', e.target.checked);
  renderCatalogue();
});
function resetFilters() {
  state.filters = DEFAULT_FILTERS();
  $('#q').value = '';
  $('#fDensity').value = 14000;
  $('#fDensityVal').textContent = 'любая';
  $$('#fStatus button, #fKind button').forEach((b) => b.classList.toggle('on', b.dataset.v === 'all'));
  filtersSig = '';
  renderCatalogue();
}
$('#fReset').addEventListener('click', (e) => { e.stopPropagation(); resetFilters(); });
// On narrow screens the filter column collapses into its header.
$('.filters-panel .panel-head').addEventListener('click', () => $('.filters-panel').classList.toggle('open'));
$('#page-maps').addEventListener('click', (e) => {
  if (e.target.closest('[data-reset]')) resetFilters();
  const c = e.target.closest('[data-copycfg]');
  if (c) { const m = byId(c.dataset.copycfg); if (m) copy(cfgText(m), 'Конфиг скопирован'); }
});

/* =========================================================================
   Generation
   ========================================================================= */
const genSize = () => (state.size === 'custom' ? Number($('#customSize').value) : Number(state.size));
function syncSizeUi() {
  $$('#sizes button').forEach((b) => b.setAttribute('aria-checked', String(b.dataset.size === state.size)));
  $('#customWrap').hidden = state.size !== 'custom';
  $('#customSize').value = state.customSize;
  $('#customLabel').textContent = state.size === 'custom' ? state.customSize : '…';
}
$('#sizes').addEventListener('click', (e) => {
  const b = e.target.closest('button[data-size]');
  if (!b) return;
  state.size = b.dataset.size;
  syncSizeUi();
  savePrefs();
  if (state.size === 'custom') $('#customSize').focus();
  renderSettings(); // the railway option depends on the size
});
$('#customSize').addEventListener('input', (e) => { state.customSize = Number(e.target.value) || 3750; $('#customLabel').textContent = e.target.value || '…'; savePrefs(); renderSettings(); });
$('#seed').addEventListener('input', (e) => { e.target.value = e.target.value.replace(/\D/g, ''); renderSummary(); });
$('#rnd').addEventListener('click', () => { $('#seed').value = Math.floor(Math.random() * 2147483646) + 1; $('#seed').focus(); renderSummary(); });

$('#gen').addEventListener('submit', async (e) => {
  e.preventDefault();
  const seedRaw = $('#seed').value.trim();
  const size = genSize();
  if (!(size >= 1000 && size <= 6000)) { toast('Размер: от 1000 до 6000', { kind: 'err', sign: '!' }); $('#customSize').focus(); return; }
  if (seedRaw && Number(seedRaw) > 2147483647) { toast('Сид слишком большой', { kind: 'err', sign: '!' }); $('#seed').focus(); return; }
  const btn = $('#genBtn');
  btn.disabled = true;
  try {
    // "Как в игре" is sent too: the server turns settings that change nothing into a plain seed map.
    const job = await api('/api/maps', { method: 'POST', body: JSON.stringify({ size, seed: seedRaw === '' ? null : Number(seedRaw), lighten: { ...state.lighten } }) });
    if (job.status === 'Done') toast('Такая карта уже есть — открываю её', { kind: 'info', sign: '•' });
    $('#seed').value = '';
    const maps = await api('/api/maps');
    await applyMaps(maps, JSON.stringify(maps));
    // Straight to the job: its build page while it is made, the map page once it is done.
    go(job.status === 'Done' ? `#/map/${job.id}` : `#/build/${job.id}`);
  } catch (err) {
    toast(err.message, { kind: 'err', sign: '!' });
  } finally {
    btn.disabled = false;
  }
});

/* ---------- Generator settings ----------
   Biomes, roads, rivers, power lines, rails and monuments go to Rust's own generator (world config); jungle,
   forest area per biome and rocks are edited in the generated .map. Trees follow biome + forest area on any server. */
const GAME_DEFAULTS = {
  biomeArid: 40, biomeTemperate: 15, biomeTundra: 15, biomeArctic: 30,
  mainRoads: true, sideRoads: true, trails: true, rivers: true, powerlines: true,
  aboveGroundRails: true, railsOnSmallMaps: false, belowGroundRails: true, underwaterLabs: true, disabledMonuments: [],
  disabledObjects: [], extraBlacklist: [], prefabWhitelist: [], tier0: 30, tier1: 30, tier2: 40, customMonuments: [], customOptions: {},
  jungleMaxPct: 100, jungleKeepMonuments: true,
  forestTemperatePct: 100, forestTundraPct: 100, forestArcticPct: 100, forestJunglePct: 100, forestAridPct: 100,
  smallCliffsPct: 0, rockFormationsPct: 0, hillCliffsPct: 0, removeRiverSounds: false,
  // Applied by the plugin while the world is generated (relief, rivers, sides, monument rules) or in the .map.
  ringRoadOnSmallMaps: false, lakes: null, oases: null, canyons: null, mountainMonuments: null, largePowerlines: true,
  riverCount: null, riverWidthPct: 100, arcticSide: null, tier2Side: null, mountainsPct: 100, hillsPct: 100, landSizePct: 100,
  removeSmallIslands: false, shallowShore: false, relaxMonuments: false, monumentRules: {},
  buildOnRoads: false, jungleBeachSpawns: false, heightDiv: 1, splatDiv: 1, mapName: '',
};
const SIDES = [['nw', 'СЗ'], ['n', 'С'], ['ne', 'СВ'], ['w', 'З'], [null, 'Авто'], ['e', 'В'], ['sw', 'ЮЗ'], ['s', 'Ю'], ['se', 'ЮВ']];
const SIDE_RU = { n: 'севере', ne: 'северо-востоке', e: 'востоке', se: 'юго-востоке', s: 'юге', sw: 'юго-западе', w: 'западе', nw: 'северо-западе' };
const ONOFF = [[null, 'Как в игре'], ['on', 'Есть'], ['off', 'Нет']];
const reliefFmt = (v) => (v === 100 ? 'как в игре' : `${v}%`);
const BIOME_KEYS = [['temperate', 'Лес'], ['tundra', 'Тундра'], ['arctic', 'Снег'], ['arid', 'Пустыня'], ['jungle', 'Джунгли']];
const BUILTIN_PRESETS = [
  { id: 'game', name: 'Как в игре', hint: 'Обычная генерация Rust, без изменений', settings: { ...GAME_DEFAULTS } },
  // Measured on the MagicRust map against its seed: rocks −70/−75/−30%, jungle 10→3%, forest 25→17%, no rivers/power lines.
  { id: 'magic', name: 'Облегчённая', hint: 'Меньше скал и джунглей, без рек и ЛЭП — по замерам карты MagicRust',
    settings: { ...GAME_DEFAULTS, smallCliffsPct: 70, rockFormationsPct: 75, hillCliffsPct: 30, jungleMaxPct: 3, forestTemperatePct: 70, rivers: false, powerlines: false } },
  { id: 'max', name: 'Максимум', hint: 'Самая лёгкая карта: без джунглей, леса сильно сокращены',
    settings: { ...GAME_DEFAULTS, smallCliffsPct: 90, rockFormationsPct: 90, hillCliffsPct: 50, jungleMaxPct: 0, jungleKeepMonuments: false,
      forestTemperatePct: 50, forestTundraPct: 60, forestArcticPct: 60, rivers: false, powerlines: false, trails: false } },
  // "Quiet" lightening measured on the MagicRust MAIN map: only the rock clutter goes.
  { id: 'soft', name: 'Мягко', hint: 'Только каменная мелочь и звуки рек: лес, реки и ЛЭП остаются',
    settings: { ...GAME_DEFAULTS, smallCliffsPct: 50, rockFormationsPct: 100, hillCliffsPct: 25, removeRiverSounds: true } },
];
const keepFmt = (v) => (v >= 100 ? 'как есть' : `${v}%`);
const cutFmt = (v) => (v ? `−${v}%` : 'нет');
const isDefault = (k, v) => JSON.stringify(v) === JSON.stringify(GAME_DEFAULTS[k]);
// Row kinds: range (default), bool, mons. `cap`: the slider's right end means "leave as generated".
const GEN_TABS = [
  { id: 'biomes', ru: 'Биомы', hint: 'Доли задаёт сам генератор Rust, сумма четырёх приводится к 100%. Джунгли генератор добавляет поверх; лишние убираются из готовой карты, остаток — одним массивом.',
    rows: [
      { k: 'biomeArid', ru: 'Пустыня', fmt: (v) => biomeShare(v) },
      { k: 'biomeTemperate', ru: 'Лес', fmt: (v) => biomeShare(v) },
      { k: 'biomeTundra', ru: 'Тундра', fmt: (v) => biomeShare(v) },
      { k: 'biomeArctic', ru: 'Снег', fmt: (v) => biomeShare(v) },
      { k: 'jungleMaxPct', ru: 'Джунгли, не больше', fmt: (v) => (v >= 100 ? 'как есть' : `${v}% суши`), max: 15, cap: true },
      { k: 'jungleKeepMonuments', ru: 'Зиккурат внутри джунглей', hint: 'массив джунглей остаётся вокруг него', bool: true },
      { k: 'jungleBeachSpawns', ru: 'Спавн на пляжах джунглей', hint: 'игроки без спальника появляются и там; пальмы на этих пляжах пропадут', bool: true },
      { k: 'arcticSide', compass: true, ru: 'Где снег', hint: 'пустыня — с противоположной стороны, лес и тундра между ними' },
    ] },
  { id: 'terrain', ru: 'Рельеф', hint: 'Высоты правятся сразу после того, как игра построила карту высот, — биомы, тиры, реки и монументы строятся уже по новому рельефу.',
    rows: [
      { k: 'mountainsPct', ru: 'Горы', hint: 'высота гор и снежных холмов', fmt: reliefFmt, min: 0, max: 250 },
      { k: 'hillsPct', ru: 'Холмы', hint: 'холмистость между горами', fmt: reliefFmt, min: 0, max: 250 },
      { k: 'landSizePct', ru: 'Размер суши', hint: 'остров сжимается к центру, вокруг — море', fmt: reliefFmt, min: 50, max: 100 },
      { k: 'removeSmallIslands', ru: 'Без мелких островов', hint: 'клочки суши в море уходят под воду', bool: true },
      { k: 'shallowShore', ru: 'Мелководье у берега', hint: 'пологое дно ~250 м от берега: место для баз на воде', bool: true },
      { k: 'tier2Side', compass: true, ru: 'Где тир 2', hint: 'крупные монументы; тир 0 и спавн игроков — напротив' },
      { k: 'lakes', choice: ONOFF, ru: 'Озёра', hint: 'игра ставит от 4000' },
      { k: 'oases', choice: ONOFF, ru: 'Оазисы', hint: 'в пустыне, игра ставит от 4000' },
      { k: 'canyons', choice: ONOFF, ru: 'Каньоны', hint: 'игра ставит от 4500' },
      { k: 'mountainMonuments', choice: ONOFF, ru: 'Горы-монументы', hint: 'большие горы с пещерами, игра ставит от 5000' },
    ] },
  { id: 'forests', ru: 'Леса', hint: 'Сколько площади лесов оставить от сгенерированной. Деревья сервер растит только в лесу и на опушке, поэтому 70% леса — это примерно −30% лесных деревьев.',
    rows: [
      { k: 'forestTemperatePct', ru: 'Умеренный лес', fmt: keepFmt },
      { k: 'forestTundraPct', ru: 'Тундра', fmt: keepFmt },
      { k: 'forestArcticPct', ru: 'Снег', fmt: keepFmt },
      { k: 'forestJunglePct', ru: 'Джунгли', fmt: keepFmt },
      { k: 'forestAridPct', ru: 'Пустыня (пальмы)', fmt: keepFmt },
    ] },
  { id: 'rocks', ru: 'Скалы', hint: 'Какую долю декоративных скал и камней убрать. На добычу руды не влияет: рудные камни сервер ставит отдельно.',
    rows: [
      { k: 'smallCliffsPct', ru: 'Мелкие скалы', fmt: cutFmt },
      { k: 'rockFormationsPct', ru: 'Каменные россыпи', fmt: cutFmt },
      { k: 'hillCliffsPct', ru: 'Скалы на холмах', fmt: cutFmt },
    ] },
  { id: 'infra', ru: 'Дороги и реки', hint: 'Отмеченное будет на карте. Это настройки самого генератора Rust.',
    rows: [
      { k: 'mainRoads', ru: 'Главные дороги', bool: true },
      { k: 'sideRoads', ru: 'Второстепенные дороги', bool: true },
      { k: 'trails', ru: 'Тропы', bool: true },
      { k: 'riverWidthPct', ru: 'Ширина рек', fmt: reliefFmt, min: 50, max: 300, needs: 'rivers' },
      { k: 'riverCount', choice: [[null, 'Как в игре'], [1, '1'], [2, '2'], [3, '3'], [4, '4'], [5, '5'], [6, '6']], ru: 'Сколько рек', hint: 'игра: 2 на картах до 4000, иначе 3; реки, впадающие в джунгли, сверх счёта', needs: 'rivers' },
      { k: 'rivers', ru: 'Реки', bool: true },
      { k: 'powerlines', ru: 'ЛЭП', bool: true },
      { k: 'largePowerlines', ru: 'Большие ЛЭП', hint: 'вышки с проводами через весь остров; столбы у дорог — на вкладке «Объекты»', bool: true, needs: 'powerlines' },
      { k: 'ringRoadOnSmallMaps', ru: 'Кольцевая дорога на карте меньше 4000', hint: 'дорога вдоль всего побережья', bool: true, needs: 'mainRoads' },
      { k: 'buildOnRoads', ru: 'Строить на дорогах', hint: 'игра больше не запрещает дома на асфальте', bool: true },
      { k: 'belowGroundRails', ru: 'Метро', hint: 'подземная железная дорога', bool: true },
      { k: 'aboveGroundRails', ru: 'Наземная железная дорога', hint: 'игра строит её на картах от 4250', bool: true },
      { k: 'railsOnSmallMaps', ru: 'Железная дорога на карте меньше 4250', hint: 'кольцо вокруг острова с ветками, как на больших картах', bool: true, needs: 'aboveGroundRails' },
      { k: 'removeRiverSounds', ru: 'Убрать звуки рек', hint: 'реки остаются, меньше нагрузки', bool: true, needs: 'rivers' },
    ] },
  { id: 'mons', ru: 'Монументы', hint: '«Хочу» — монумент ставится до остальных, с запасом места. «Нет» — генератор его не ставит. Шестерёнка — сколько штук, в каких биомах и тирах, как далеко от других, сглаживание и камни вокруг.',
    rows: [
      { k: 'relaxMonuments', ru: 'Ослабить правила спавна', hint: 'нужные монументы встают и вне своих биомов и тиров, если иначе места нет', bool: true },
      { k: 'disabledMonuments', mons: true }, { k: 'monumentRules', rules: true }, { k: 'customMonuments', customs: true }] },
  { id: 'objs', ru: 'Объекты', hint: 'Природные места и придорожные мелочи, которые генератор не должен ставить (чёрный список префабов Rust).',
    rows: [
      { k: 'disabledObjects', objs: true },
      { k: 'extraBlacklist', list: true, ru: 'Свои префабы', hint: 'По одному на строку — часть пути префаба, например <code>electrical_box_</code> или <code>decor/busstop</code>. Генератор не поставит всё, в пути чего есть эта строка.' },
    ] },
  { id: 'adv', ru: 'Для опытных', hint: 'Настройки генератора Rust, которые легко испортят карту. Меняйте, только если понимаете, что делаете.',
    rows: [
      { k: 'tier0', ru: 'Тир 0', fmt: (v) => tierShare(v), min: 10, hint: 'спавн игроков, мелкие монументы' },
      { k: 'tier1', ru: 'Тир 1', fmt: (v) => tierShare(v) },
      { k: 'tier2', ru: 'Тир 2', fmt: (v) => tierShare(v), hint: 'крупные монументы' },
      { k: 'heightDiv', choice: [[1, 'Полное'], [2, '½'], [4, '¼']], ru: 'Разрешение высот в .map', hint: 'меньше — файл легче, рельеф и вода грубее' },
      { k: 'splatDiv', choice: [[1, 'Полное'], [2, '½'], [4, '¼']], ru: 'Разрешение текстур, биомов и топологии', hint: 'меньше — файл легче, границы грубее; на свой риск' },
      { k: 'mapName', text: true, ru: 'Имя файла карты', hint: 'без .map; подставляются {size}, {seed}, {date}, {key}. Пусто — 4000_123_light_ab12cd', placeholder: 'flamerust_{size}_{seed}' },
      { k: 'prefabWhitelist', list: true, ru: 'Белый список префабов', danger: true, hint: 'Если задан, генератор ставит <b>только</b> то, в пути чего есть эти строки: всё прочее (скалы, монументы, декор) пропадёт, а чёрный список и отключения на вкладках «Монументы» и «Объекты» не применяются. Обычно не нужен.' },
    ] },
];
const ALL_ROWS = GEN_TABS.flatMap((t) => t.rows);
// Monument groups on the «Монументы» tab, the same as in RustMaps' custom generator (and in its order).
const MON_GROUPS = [
  ['oilrigs', 'Нефтяные вышки', ['oilrig_large', 'oilrig_small']],
  ['uwlabs', 'Подводные лаборатории', ['underwater_lab']],
  ['safe', 'Безопасные зоны', ['outpost', 'bandit', 'fishing', 'ranch', 'barn']],
  ['large', 'Крупные монументы', ['airfield', 'apartments', 'excavator', 'junkyard', 'launch_site', 'military_tunnel', 'missile_silo', 'powerplant', 'radtown', 'satellite', 'dome', 'trainyard', 'water_treatment', 'ziggurat']],
  ['small', 'Малые монументы', ['gas_station', 'supermarket', 'warehouse', 'lighthouse', 'sewer', 'swamp_cabins', 'military_base', 'arctic_base']],
  ['harbors', 'Порты', ['harbor', 'ferry']],
  ['quarries', 'Карьеры', ['quarries']],
];
// Monuments out at sea: only count, the map centre and distances make sense for them (no biomes, tiers, flattening).
const SEA_MONUMENTS = new Set(['underwater_lab']);
function biomeShare(v) {
  const s = state.lighten;
  const sum = s.biomeArid + s.biomeTemperate + s.biomeTundra + s.biomeArctic;
  return sum ? `${Math.round((100 * v) / sum)}%` : '—';
}
function tierShare(v) {
  const s = state.lighten;
  const sum = s.tier0 + s.tier1 + s.tier2;
  return sum ? `${Math.round((100 * v) / sum)}%` : '—';
}
const parseList = (text) => [...new Set(String(text || '').split(/[\n,;]+/).map((x) => x.trim().toLowerCase().replace(/\\/g, '/')).filter((x) => /^[a-z0-9_\-./ ]{3,80}$/.test(x)))].sort().slice(0, 40);
const pickSettings = (src) => {
  const s = Object.fromEntries(Object.keys(GAME_DEFAULTS).map((k) => [k, structuredClone(src?.[k] ?? GAME_DEFAULTS[k])]));
  // Underwater labs used to be a switch on «Дороги и реки»; now they are a monument («Нет» on the monuments tab).
  if (s.underwaterLabs === false) { s.underwaterLabs = true; s.disabledMonuments = [...new Set([...(s.disabledMonuments || []), 'underwater_lab'])].sort(); }
  return s;
};
// Settings saved before the generator rework had another shape: start those from the light preset.
state.lighten = pickSettings(prefs.lighten && 'biomeArid' in prefs.lighten ? prefs.lighten : BUILTIN_PRESETS[1].settings);
state.genTab = GEN_TABS.some((t) => t.id === prefs.genTab) ? prefs.genTab : 'biomes';
state.genMonuments = [];
state.genObjects = [];
state.monEdit = null;
state.customMonuments = [];
state.userPresets = [];

const sameSettings = (a, b) => Object.keys(GAME_DEFAULTS).every((k) => JSON.stringify(a[k] ?? GAME_DEFAULTS[k]) === JSON.stringify(b[k] ?? GAME_DEFAULTS[k]));
const allPresets = () => [...BUILTIN_PRESETS, ...state.userPresets.map((p) => ({ ...p, user: true }))];
const activePreset = () => allPresets().find((p) => sameSettings(p.settings, state.lighten));
const tabChanges = (t) => t.rows.reduce((n, r) => n + (Array.isArray(GAME_DEFAULTS[r.k]) ? (state.lighten[r.k] || []).length
  : r.k === 'monumentRules' ? Object.keys(state.lighten.monumentRules || {}).length
  : isDefault(r.k, state.lighten[r.k]) ? 0 : 1), 0);
// Mirrors LightenSettings.HasPostProcess: these are edited in the generated .map, which costs a second server run.
const needsSecondPass = (s) => s.smallCliffsPct > 0 || s.rockFormationsPct > 0 || s.hillCliffsPct > 0 || s.jungleMaxPct < 100 || s.removeRiverSounds
  || [s.forestTemperatePct, s.forestTundraPct, s.forestArcticPct, s.forestJunglePct, s.forestAridPct].some((v) => v < 100)
  || (s.customMonuments || []).length > 0 || s.buildOnRoads || s.jungleBeachSpawns || s.heightDiv > 1 || s.splatDiv > 1
  || Object.values(s.monumentRules || {}).some((r) => r.clearRocks > 0);

function saveLighten() {
  prefs.lighten = state.lighten;
  prefs.genTab = state.genTab;
  savePrefs();
}

function presetsHtml() {
  const active = activePreset();
  const btn = (p) => `<span class="preset ${active?.id === p.id ? 'on' : ''} ${p.user ? 'user' : ''}">
      <button type="button" data-p="${esc(p.id)}" title="${esc(p.hint || 'Мой пресет')}" aria-pressed="${active?.id === p.id}">${esc(p.name)}</button>${p.user
    ? `<button type="button" class="del" data-del="${esc(p.id)}" title="Удалить пресет" aria-label="Удалить пресет ${esc(p.name)}">${icon('x')}</button>` : ''}</span>`;
  return BUILTIN_PRESETS.map(btn).join('')
    + (state.userPresets.length ? `<span class="preset-sep" aria-hidden="true"></span>${state.userPresets.map((p) => btn({ ...p, user: true })).join('')}` : '')
    + `<button type="button" class="preset-add" data-save title="Сохранить текущие настройки как свой пресет">${icon('plus')}Сохранить как пресет</button>`;
}

function tabsHtml() {
  return GEN_TABS.map((t) => {
    const n = tabChanges(t);
    return `<button type="button" role="tab" data-tab="${t.id}" aria-selected="${t.id === state.genTab}">${t.ru}${n ? `<i title="Изменено настроек: ${n}">${n}</i>` : ''}</button>`;
  }).join('');
}

function rowHtml(r) {
  const s = state.lighten;
  const v = s[r.k];
  if (r.customs) {
    // Variants of a monument from the list above live in its settings (gear). Here: objects of their own (arenas…)
    // with where they go, and variants of things outside the list (caves…).
    const known = new Set(state.genMonuments.map((m) => m.key));
    const objs = state.customMonuments.filter((c) => c.standalone);
    const others = state.customMonuments.filter((c) => !c.standalone && (!c.anchorKey || !known.has(c.anchorKey)));
    return `<div id="lgObjects">
      <p class="label" style="margin-top:16px">Свои объекты <span class="lbl-note">арены, ивент-зоны — <a href="#/monuments">загрузить</a></span></p>
      ${objs.length ? `<div class="obj-rows">${objs.map(objectRowHtml).join('')}</div>`
        : '<p class="hint-p">Пока нет. Объект строится на пустой карте в RustEdit и загружается на странице «Монументы».</p>'}
      ${others.length ? `<p class="label" style="margin-top:14px">Свои варианты других объектов</p><div class="set-checks">${others.map(cmPickHtml).join('')}</div>` : ''}
    </div>`;
  }
  if (r.mons) {
    if (!state.genMonuments.length) return '<p class="hint-p">Список загружается…</p>';
    const off = new Set(s.disabledMonuments || []);
    const rules = s.monumentRules || {};
    const row = (m) => {
      const st = off.has(m.key) ? 'off' : rules[m.key]?.prefer ? 'want' : 'auto';
      const n = ruleDetails(rules[m.key]) + customsOn(m.key);
      const tri = [['want', 'Хочу'], ['auto', '—'], ['off', 'Нет']].map(([val, label]) => {
        const no = val === 'want' && !m.rules;
        return `<button type="button" data-mstate="${m.key}" data-v="${val}" class="${st === val ? 'on' : ''}" aria-pressed="${st === val}" ${no ? 'disabled title="Ставится отдельным шагом игры (у дорог или в море): только выключить"' : `title="${val === 'want' ? 'Поставить обязательно' : val === 'off' ? 'Не ставить' : 'Как решит игра'}"`}>${label}</button>`;
      }).join('');
      return { st, n, html: `<div class="mrule ${st} ${state.monEdit === m.key ? 'edit' : ''}"><span class="nm" title="${esc(m.ru)}">${esc(m.ru)}</span><span class="tri" role="group" aria-label="${esc(m.ru)}">${tri}</span>
        <button type="button" class="gear ${n ? 'set' : ''}" data-medit="${m.key}" ${st === 'off' ? 'disabled' : ''} aria-expanded="${state.monEdit === m.key}" title="Настройки: ${esc(m.ru)}">${icon('gear')}${n ? `<i>${n}</i>` : ''}</button></div>` };
    };
    // Groups as in RustMaps' custom generator; anything new from the server lands in «Прочее».
    const byKey = new Map(state.genMonuments.map((m) => [m.key, m]));
    const placed = new Set();
    const groups = MON_GROUPS.map(([id, ru, keys]) => {
      const list = keys.map((k) => byKey.get(k)).filter(Boolean);
      list.forEach((m) => placed.add(m.key));
      return { id, ru, list };
    });
    groups.push({ id: 'other', ru: 'Прочее', list: state.genMonuments.filter((m) => !placed.has(m.key)) });
    return `<div class="mgroups">${groups.filter((g) => g.list.length).map((g) => {
      const rows = g.list.map(row);
      const want = rows.filter((r) => r.st === 'want').length, no = rows.filter((r) => r.st === 'off').length, tuned = rows.filter((r) => r.n && r.st !== 'off').length;
      const sum = [want && `<span class="want">${want} хочу</span>`, no && `<span class="off">${no} нет</span>`, tuned && `<span class="tuned">${tuned} настроено</span>`].filter(Boolean).join('');
      return `<section class="mgroup"><h4 class="mgroup-h">${g.ru}<b>${g.list.length}</b>${sum}</h4><div class="mrules">${rows.map((r) => r.html).join('')}</div></section>`;
    }).join('')}</div>`;
  }
  if (r.rules) return state.monEdit && !(s.disabledMonuments || []).includes(state.monEdit) ? ruleEditorHtml(state.monEdit) : '';
  if (r.objs) {
    const off = new Set(v || []);
    return state.genObjects.length
      ? `<div class="lg-mons">${state.genObjects.map((m) => `<label class="${off.has(m.key) ? 'on' : ''}" ${m.hint ? `title="${esc(m.hint)}"` : ''}><input type="checkbox" data-obj="${m.key}" ${off.has(m.key) ? 'checked' : ''}>${esc(m.ru)}</label>`).join('')}</div>`
      : '<p class="hint-p">Список загружается…</p>';
  }
  const blocked = r.needs && !s[r.needs];
  if (r.compass) {
    const btns = SIDES.map(([val, label]) => `<button type="button" data-choice="${r.k}" data-v='${JSON.stringify(val)}' class="${v === val ? 'on' : ''} ${val ? '' : 'auto'}" aria-pressed="${v === val}" title="${val ? `На ${SIDE_RU[val]}` : 'Как выпадет по сиду'}">${label}</button>`).join('');
    return `<div class="set-choice compass-row"><span><b>${r.ru}</b>${r.hint ? `<small>${r.hint}</small>` : ''}</span><div class="compass" role="group" aria-label="${r.ru}">${btns}</div></div>`;
  }
  if (r.choice) {
    const btns = r.choice.map(([val, label]) => `<button type="button" data-choice="${r.k}" data-v='${JSON.stringify(val)}' class="${JSON.stringify(v) === JSON.stringify(val) ? 'on' : ''}" ${blocked ? 'disabled' : ''}>${label}</button>`).join('');
    return `<div class="set-choice ${blocked ? 'disabled' : ''}"><span><b>${r.ru}</b>${r.hint ? `<small>${r.hint}</small>` : ''}</span><div class="seg">${btns}</div></div>`;
  }
  if (r.text) {
    return `<label class="set-choice"><span><b>${r.ru}</b>${r.hint ? `<small>${r.hint}</small>` : ''}</span>
      <input class="set-text" type="text" maxlength="80" data-text="${r.k}" value="${esc(v || '')}" placeholder="${esc(r.placeholder || '')}" spellcheck="false"></label>`;
  }
  if (r.list) {
    return `<div class="set-list ${r.danger ? 'danger' : ''}"><label for="lst-${r.k}"><b>${r.ru}</b></label><p class="hint-p">${r.hint}</p>
      <textarea id="lst-${r.k}" data-list="${r.k}" rows="3" spellcheck="false" placeholder="по одному на строку">${esc((v || []).join('\n'))}</textarea></div>`;
  }
  if (r.bool) {
    let disabled = blocked;
    let hint = r.hint;
    if (r.k === 'railsOnSmallMaps' && genSize() >= 4250) { disabled = true; hint = `на карте ${genSize()} дорога строится и так`; }
    if (r.k === 'ringRoadOnSmallMaps' && genSize() >= 4000) { disabled = true; hint = `на карте ${genSize()} кольцо строится и так`; }
    return `<label class="set-check ${disabled ? 'disabled' : ''}"><input type="checkbox" data-lk="${r.k}" ${v ? 'checked' : ''} ${disabled ? 'disabled' : ''}><span class="box"></span><span><b>${r.ru}</b>${hint ? `<small>${hint}</small>` : ''}</span></label>`;
  }
  const max = r.max ?? 100, min = r.min ?? 0;
  return `<label class="set-row ${isDefault(r.k, v) ? 'off' : ''} ${blocked ? 'disabled' : ''}"><span>${r.ru}${r.hint ? `<small>${r.hint}</small>` : ''}</span><input type="range" min="${min}" max="${max}" step="1" value="${Math.min(Math.max(v, min), max)}" data-lk="${r.k}" aria-label="${r.ru}" ${blocked ? 'disabled' : ''}><b>${r.fmt(v)}</b></label>`;
}

// One custom monument (RustEdit template): use it on this map, and whether it replaces the original monument.
function cmPickHtml(c) {
  const on = (state.lighten.customMonuments || []).includes(c.id);
  const repl = cOpt(c.id).replaceOriginal;
  return `<div class="cm-pick"><label class="set-check"><input type="checkbox" data-cm="${esc(c.id)}" ${on ? 'checked' : ''}><span class="box"></span>
    <span><b>${esc(c.name)}</b><small>${repl ? 'вместо' : 'вокруг'}: ${esc(c.anchorRu)} · ${fmt(c.itemCount)} ${plural(c.itemCount, 'объект', 'объекта', 'объектов')}</small></span></label>
    <label class="cm-repl ${on ? '' : 'off'}" title="Оригинальный монумент убирается, остаются только объекты шаблона — для монумента, разобранного на части в RustEdit"><input type="checkbox" data-cmrepl="${esc(c.id)}" ${repl ? 'checked' : ''} ${on ? '' : 'disabled'}>Вместо оригинала</label></div>`;
}

// How a custom monument is used on this map (part of the generation settings, saved with presets).
const COPT_DEFAULT = { replaceOriginal: false, placement: 'ne', edgeMargin: 100, heightMode: 'template' };
const cOpt = (id) => ({ ...COPT_DEFAULT, ...(state.lighten.customOptions?.[id] || {}) });
function setCOpt(id, patch) {
  const all = { ...(state.lighten.customOptions || {}) };
  const o = { ...cOpt(id), ...patch };
  if (Object.keys(COPT_DEFAULT).every((k) => o[k] === COPT_DEFAULT[k])) delete all[id]; else all[id] = o;
  state.lighten.customOptions = all;
  saveLighten();
}

// An object of its own (arena…): use it on this map, where, how far from the edge, at what height.
const PLACES = [['nw', 'СЗ'], ['n', 'С'], ['ne', 'СВ'], ['w', 'З'], ['center', 'Центр'], ['e', 'В'], ['sw', 'ЮЗ'], ['s', 'Ю'], ['se', 'ЮВ']];
const PLACE_RU = { nw: 'северо-западный угол', n: 'северный край', ne: 'северо-восточный угол', w: 'западный край', center: 'центр карты',
  e: 'восточный край', sw: 'юго-западный угол', s: 'южный край', se: 'юго-восточный угол' };
const HEIGHTS = [['template', 'Как в RustEdit'], ['surface', 'На воду / землю'], ['island', 'Свой остров']];
function objectRowHtml(c) {
  const on = (state.lighten.customMonuments || []).includes(c.id);
  const o = cOpt(c.id);
  const compass = PLACES.map(([v, l]) => `<button type="button" data-coplace="${esc(c.id)}" data-v="${v}" class="${o.placement === v ? 'on' : ''} ${v === 'center' ? 'auto' : ''}" aria-pressed="${o.placement === v}" title="${PLACE_RU[v]}" ${on ? '' : 'disabled'}>${l}</button>`).join('');
  return `<div class="obj-row ${on ? 'on' : ''}">
    <label class="set-check"><input type="checkbox" data-cm="${esc(c.id)}" ${on ? 'checked' : ''}><span class="box"></span>
      <span><b>${esc(c.name)}</b><small>${on ? PLACE_RU[o.placement] : 'не ставится'} · ${fmt(c.itemCount)} ${plural(c.itemCount, 'объект', 'объекта', 'объектов')}, радиус ${Math.round(c.radius || 0)} м</small></span></label>
    <div class="obj-opts">
      <div class="compass" role="group" aria-label="Где поставить">${compass}</div>
      <div class="obj-opts-r">
        <label class="cm-margin ${!on || o.placement === 'center' ? 'off' : ''}"><span>От края карты</span><input type="range" min="0" max="600" step="10" value="${o.edgeMargin}" data-comargin="${esc(c.id)}" ${!on || o.placement === 'center' ? 'disabled' : ''} aria-label="Отступ от края"><b>${o.edgeMargin} м</b></label>
        <div class="seg cm-height">${HEIGHTS.map(([v, l]) => `<button type="button" data-coheight="${esc(c.id)}" data-v="${v}" class="${o.heightMode === v ? 'on' : ''}" ${on ? '' : 'disabled'}>${l}</button>`).join('')}</div>
        <small class="hint-p" style="margin:0">${o.heightMode === 'island' ? 'Под объектом поднимется плоский песчаный остров. ' : o.heightMode === 'surface' ? 'Нижняя часть встанет на землю, над морем — на воду. ' : 'Высоты — как построено в RustEdit. '}Скалы и айсберги под ним уберутся.</small>
      </div>
    </div>
  </div>`;
}
const customsFor = (key) => state.customMonuments.filter((c) => c.anchorKey === key);
const customsOn = (key) => customsFor(key).filter((c) => (state.lighten.customMonuments || []).includes(c.id)).length;

/* ---------- Monument rules (RustMaps-style monument settings) ---------- */
// How many details a rule has beyond "want it" (the gear's badge).
function ruleDetails(r) {
  if (!r) return 0;
  return (r.count > 0) + (r.biomes?.length > 0) + (r.tiers?.length > 0) + (r.distances?.length || 0) + !!r.center + (r.flatten > 0) + (r.clearRocks > 0);
}
const ruleOf = (key) => ({ prefer: false, count: 0, biomes: [], tiers: [], distances: [], center: false, flatten: 0, clearRocks: 0, ...(state.lighten.monumentRules?.[key] || {}) });
function setRule(key, rule) {
  const rules = { ...(state.lighten.monumentRules || {}) };
  if (!rule.prefer && !ruleDetails(rule)) delete rules[key]; else rules[key] = rule;
  state.lighten.monumentRules = rules;
}
function ruleEditorHtml(key) {
  const m = state.genMonuments.find((x) => x.key === key);
  if (!m) return '';
  const r = ruleOf(key);
  const chip = (attr, val, label, on) => `<button type="button" ${attr}="${val}" class="${on ? 'on' : ''}" aria-pressed="${on}">${label}</button>`;
  const range = (field, label, max, fmtv, hint) => `<label class="set-row ${r[field] ? '' : 'off'}"><span>${label}${hint ? `<small>${hint}</small>` : ''}</span><input type="range" min="0" max="${max}" step="${field === 'count' ? 1 : 10}" value="${r[field]}" data-rf="${field}" aria-label="${label}"><b>${fmtv(r[field])}</b></label>`;
  const others = state.genMonuments.filter((x) => x.rules && x.key !== key);
  const dist = (r.distances || []).map((d, i) => `<div class="rdist"><select data-rdo="${i}" aria-label="Монумент">${others.map((o) => `<option value="${o.key}" ${o.key === d.other ? 'selected' : ''}>${esc(o.ru)}</option>`).join('')}</select>
      <label class="rdist-m">не ближе <input type="number" min="50" max="3000" step="50" value="${d.min}" data-rdm="${i}" aria-label="Метров"> м</label>
      <button type="button" class="icon-btn" data-rdx="${i}" title="Убрать правило" aria-label="Убрать правило">${icon('x')}</button></div>`).join('');
  const capable = m.rules;
  const sea = SEA_MONUMENTS.has(key);
  return `<div class="redit" data-redit="${key}">
    <div class="redit-head"><b>${esc(m.ru)}</b><span>${!capable ? 'ставится отдельным шагом игры — доступна только расчистка' : sea ? 'в море: модули лаборатории игра достраивает сама' : 'настройки монумента'}</span>
      <button type="button" class="icon-btn" data-rclose title="Закрыть" aria-label="Закрыть">${icon('x')}</button></div>
    ${capable ? `
    <div class="set-rows">
      ${range('count', 'Сколько штук', 15, (x) => (x ? `${x} шт.` : 'как в игре'), sea ? 'игра ставит, сколько поместится в глубокой воде' : 'игра ставит по одному каждого вида')}
      ${sea ? '' : range('flatten', 'Сгладить землю вокруг', 200, (x) => (x ? `${x} м` : 'нет'), 'без обрывов у забора')}
      ${sea ? '' : range('clearRocks', 'Убрать скалы и камни вокруг', 400, (x) => (x ? `${x} м` : 'нет'))}
    </div>
    ${sea ? '' : `<div class="redit-row"><span>Биомы <small>пусто — где угодно</small></span><div class="seg">${BIOME_KEYS.map(([b, ru]) => chip('data-rb', b, ru, r.biomes.includes(b))).join('')}</div></div>
    <div class="redit-row"><span>Тиры <small>пусто — как у монумента в игре</small></span><div class="seg">${[0, 1, 2].map((t) => chip('data-rt', t, `Тир ${t}`, r.tiers.includes(t))).join('')}</div></div>`}
    <label class="set-check"><input type="checkbox" data-rc ${r.center ? 'checked' : ''}><span class="box"></span><span><b>Ближе к центру карты</b><small>ищет место от середины острова наружу</small></span></label>
    <div class="redit-row col"><span>Дистанции <small>держать дальше от других монументов</small></span>${dist}
      <button type="button" class="btn sm" data-radd ${others.length ? '' : 'disabled'}>${icon('plus')}Добавить правило</button></div>`
    : `<div class="set-rows">${range('clearRocks', 'Убрать скалы и камни вокруг', 400, (x) => (x ? `${x} м` : 'нет'))}</div>`}
    ${sea ? '' : `<div class="redit-row col"><span>Свои варианты <small>объекты из RustEdit вокруг этого монумента или вместо него; новый шаблон — в панели «Свои монументы»</small></span>
      ${customsFor(key).length ? `<div class="set-checks">${customsFor(key).map(cmPickHtml).join('')}</div>` : '<p class="hint-p">Для этого монумента вариантов пока нет.</p>'}
      <a class="btn sm" href="#/monuments">${icon('upload')}Загрузить свой вариант</a></div>`}
    <button type="button" class="tab-reset" data-rreset ${ruleDetails(r) || r.prefer ? '' : 'hidden'}>${icon('refresh')}Сбросить настройки монумента</button>
  </div>`;
}

function biomePreviewHtml() {
  const s = state.lighten;
  const sum = s.biomeArid + s.biomeTemperate + s.biomeTundra + s.biomeArctic;
  if (!sum) return '';
  return biomeBar({ Arid: s.biomeArid / sum, Temperate: s.biomeTemperate / sum, Tundra: s.biomeTundra / sum, Arctic: s.biomeArctic / sum }, 'lg');
}

function tabBodyHtml() {
  const t = GEN_TABS.find((x) => x.id === state.genTab);
  const special = (r) => r.bool || r.mons || r.objs || r.list || r.customs || r.rules || r.compass || r.choice || r.text;
  const ranges = t.rows.filter((r) => !special(r));
  const bools = t.rows.filter((r) => r.bool);
  const choices = t.rows.filter((r) => r.compass || r.choice || r.text);
  const chips = t.rows.filter((r) => r.mons || r.objs || r.customs || r.rules);
  const lists = t.rows.filter((r) => r.list);
  // A whitelist overrides every blacklist: say so where the blacklists are edited.
  const wl = (state.lighten.prefabWhitelist || []).length && (t.id === 'mons' || t.id === 'objs')
    ? '<p class="set-warn">Задан белый список префабов (вкладка «Для опытных»): отключения здесь сейчас не применяются.</p>' : '';
  // Shown/hidden by refreshSettingsMeta while the sliders move.
  const tiersLow = t.id === 'adv' ? '<p class="set-warn" id="tierWarn" hidden>Мало тира 0 (меньше 20%): игрокам может не хватить мест для спавна, часть монументов не встанет.</p>' : '';
  return `<p class="hint-p tab-hint">${t.hint}</p>${wl}${tiersLow}
    ${t.id === 'biomes' ? `<div id="biomePrev">${biomePreviewHtml()}</div>` : ''}
    ${ranges.length ? `<div class="set-rows">${ranges.map(rowHtml).join('')}</div>` : ''}
    ${bools.length ? `<div class="set-checks">${bools.map(rowHtml).join('')}</div>` : ''}
    ${choices.length ? `<div class="set-choices">${choices.map(rowHtml).join('')}</div>` : ''}
    ${chips.map(rowHtml).join('')}
    ${lists.map(rowHtml).join('')}
    <button type="button" class="tab-reset" data-reset="${t.id}" ${tabChanges(t) ? '' : 'hidden'}>${icon('refresh')}Вернуть «${t.ru}» как в игре</button>`;
}

// Everything around the controls: presets, tab badges, header and the summary. Cheap, runs on every change.
function refreshSettingsMeta() {
  $('#lgPresets').innerHTML = presetsHtml();
  $('#lgTabs').innerHTML = tabsHtml();
  const total = GEN_TABS.reduce((n, t) => n + tabChanges(t), 0);
  $('#lgSub').textContent = activePreset()?.name || (total ? `свои настройки · изменено ${total}` : '');
  const reset = $('#lgRows .tab-reset');
  if (reset) reset.hidden = !tabChanges(GEN_TABS.find((t) => t.id === state.genTab));
  const bp = $('#biomePrev');
  if (bp) bp.innerHTML = biomePreviewHtml();
  const tw = $('#tierWarn');
  if (tw) { const s = state.lighten; tw.hidden = (100 * s.tier0) / Math.max(1, s.tier0 + s.tier1 + s.tier2) >= 20; }
  renderSummary();
}
function renderSettings() {
  $('#lgRows').innerHTML = tabBodyHtml();
  refreshSettingsMeta();
}

// What differs from a plain Rust map, as short chips for the summary.
function settingChips(s, size) {
  const out = [];
  if (!['biomeArid', 'biomeTemperate', 'biomeTundra', 'biomeArctic'].every((k) => isDefault(k, s[k]))) {
    const sum = s.biomeArid + s.biomeTemperate + s.biomeTundra + s.biomeArctic || 1;
    const p = (v) => Math.round((100 * v) / sum);
    out.push(`Биомы: пустыня ${p(s.biomeArid)} · лес ${p(s.biomeTemperate)} · тундра ${p(s.biomeTundra)} · снег ${p(s.biomeArctic)}`);
  }
  if (s.jungleMaxPct < 100) out.push(s.jungleMaxPct === 0 ? 'Без джунглей' : `Джунгли ≤ ${s.jungleMaxPct}%`);
  [['forestTemperatePct', 'Лес'], ['forestTundraPct', 'Леса тундры'], ['forestArcticPct', 'Леса в снегу'], ['forestJunglePct', 'Лес джунглей'], ['forestAridPct', 'Пальмы']]
    .forEach(([k, ru]) => { if (s[k] < 100) out.push(`${ru} ${s[k]}%`); });
  [['smallCliffsPct', 'Мелкие скалы'], ['rockFormationsPct', 'Россыпи'], ['hillCliffsPct', 'Скалы на холмах']]
    .forEach(([k, ru]) => { if (s[k] > 0) out.push(`${ru} −${s[k]}%`); });
  [['mainRoads', 'главных дорог'], ['sideRoads', 'второстепенных дорог'], ['trails', 'троп'], ['rivers', 'рек'], ['powerlines', 'ЛЭП'],
    ['underwaterLabs', 'подводных лаб'], ['belowGroundRails', 'метро'], ['aboveGroundRails', 'наземной ж/д']]
    .forEach(([k, ru]) => { if (!s[k]) out.push(`Без ${ru}`); });
  if (s.removeRiverSounds && s.rivers) out.push('Без звуков рек');
  if (s.railsOnSmallMaps && s.aboveGroundRails && size < 4250) out.push('Железная дорога на малой карте');
  const many = (xs) => `${xs.slice(0, 3).join(', ')}${xs.length > 3 ? ` и ещё ${xs.length - 3}` : ''}`;
  if ((s.prefabWhitelist || []).length) {
    out.push(`Белый список: ${many(s.prefabWhitelist)}`);
  } else {
    const mons = (s.disabledMonuments || []).map((k) => state.genMonuments.find((m) => m.key === k)?.ru || k);
    if (mons.length) out.push(`Не ставить: ${many(mons)}`);
    const objs = (s.disabledObjects || []).map((k) => state.genObjects.find((m) => m.key === k)?.ru || k);
    if (objs.length) out.push(`Без: ${many(objs.map((x) => x.toLowerCase()))}`);
    if ((s.extraBlacklist || []).length) out.push(`Свои префабы: ${many(s.extraBlacklist)}`);
  }
  if (s.tier0 !== 30 || s.tier1 !== 30 || s.tier2 !== 40) out.push(`Тиры ${tierShare(s.tier0)} / ${tierShare(s.tier1)} / ${tierShare(s.tier2)}`);
  const cms = (s.customMonuments || []).map((id) => state.customMonuments.find((c) => c.id === id)?.name).filter(Boolean);
  if (cms.length) out.push(`Свои монументы: ${many(cms)}`);
  // Relief and world.
  if (s.mountainsPct !== 100) out.push(`Горы ${s.mountainsPct}%`);
  if (s.hillsPct !== 100) out.push(`Холмы ${s.hillsPct}%`);
  if (s.landSizePct < 100) out.push(`Суша ${s.landSizePct}%`);
  if (s.removeSmallIslands) out.push('Без мелких островов');
  if (s.shallowShore) out.push('Мелководье у берега');
  if (s.arcticSide) out.push(`Снег на ${SIDE_RU[s.arcticSide]}`);
  if (s.tier2Side) out.push(`Тир 2 на ${SIDE_RU[s.tier2Side]}`);
  [['lakes', 'озёра'], ['oases', 'оазисы'], ['canyons', 'каньоны'], ['mountainMonuments', 'горы-монументы']]
    .forEach(([k, ru]) => { if (s[k] === 'on') out.push(`Есть ${ru}`); if (s[k] === 'off') out.push(`Без: ${ru}`); });
  if (s.rivers && s.riverCount != null) out.push(`Рек: ${s.riverCount}`);
  if (s.rivers && s.riverWidthPct !== 100) out.push(`Реки шире: ${s.riverWidthPct}%`);
  if (s.powerlines && s.largePowerlines === false) out.push('Без больших ЛЭП');
  if (s.ringRoadOnSmallMaps && s.mainRoads && size < 4000) out.push('Кольцевая дорога');
  if (s.buildOnRoads) out.push('Строить на дорогах');
  if (s.jungleBeachSpawns) out.push('Спавн на пляжах джунглей');
  const rules = Object.entries(s.monumentRules || {});
  const want = rules.filter(([, r]) => r.prefer).map(([k]) => state.genMonuments.find((m) => m.key === k)?.ru || k);
  if (want.length) out.push(`Хочу: ${many(want)}`);
  const tuned = rules.filter(([, r]) => ruleDetails(r)).length;
  if (tuned) out.push(`Настроено монументов: ${tuned}`);
  if (s.relaxMonuments) out.push('Ослабленные правила спавна');
  if (s.heightDiv > 1 || s.splatDiv > 1) out.push(`Разрешение: высоты 1/${s.heightDiv}, текстуры 1/${s.splatDiv}`);
  if (s.mapName) out.push(`Файл: ${s.mapName}.map`);
  return out;
}

// Average run time of finished maps of the same kind (one or two server runs), same size first.
function estimateSeconds(size, twoPass) {
  const done = state.maps.filter((m) => m.status === 'Done' && m.startedAt && m.finishedAt && m.kind !== 'Custom' && !!(m.lighten && needsSecondPass(pickSettings(m.lighten))) === twoPass);
  const pick = done.filter((m) => m.size === size);
  const src = pick.length ? pick : done;
  if (!src.length) return twoPass ? 540 : 300;
  return src.reduce((a, m) => a + (new Date(m.finishedAt) - new Date(m.startedAt)) / 1000, 0) / src.length;
}

function renderSummary() {
  const box = $('#genSummary');
  if (!box) return;
  const s = state.lighten;
  const size = genSize();
  const seed = $('#seed').value.trim();
  const chips = settingChips(s, size);
  const preset = activePreset();
  box.innerHTML = `
    <div class="sum-head">
      <div><small>Размер</small><b>${size >= 1000 && size <= 6000 ? size : '—'}</b></div>
      <div><small>Сид</small><b>${seed || 'случайный'}</b></div>
      <div><small>Пресет</small><b>${esc(preset?.name || 'свои настройки')}</b></div>
    </div>
    ${chips.length ? `<ul class="sum-chips">${chips.map((c) => `<li>${esc(c)}</li>`).join('')}</ul>` : '<p class="muted-p">Обычная карта Rust по сиду, без изменений.</p>'}`;
  const twoPass = needsSecondPass(s);
  const busy = state.maps.filter((m) => m.status === 'Running' || m.status === 'Queued').length;
  $('#genHint').textContent = `${twoPass ? 'Два прохода сервера (генерация, затем правка и проверка)' : 'Один проход сервера'}, примерно ${Math.max(1, Math.round(estimateSeconds(size, twoPass) / 60))} мин.`
    + (busy ? ` Сервер занят: карта встанет в очередь, перед ней ${busy}.` : '');
}

async function loadGenMonuments() {
  if (state.genMonuments.length && state.genObjects.length) return;
  try {
    [state.genMonuments, state.genObjects] = await Promise.all([api('/api/gen/monuments'), api('/api/gen/objects')]);
    renderSettings();
    renderCustomPanel();
  } catch { /* shown as loading */ }
}
async function loadUserPresets() {
  try { state.userPresets = (await api('/api/gen/presets')).map((p) => ({ id: p.id, name: p.name, settings: pickSettings(p.settings) })); refreshSettingsMeta(); } catch { /* built-in presets still work */ }
}

function openPresetSave(open) {
  $('#presetSave').hidden = !open;
  if (!open) return;
  const cur = activePreset();
  $('#presetName').value = cur?.user ? cur.name : '';
  $('#presetName').focus();
}
async function savePreset() {
  const name = $('#presetName').value.trim();
  if (!name) { $('#presetName').focus(); return; }
  if (BUILTIN_PRESETS.some((p) => p.name.toLowerCase() === name.toLowerCase())) { toast('Это название занято встроенным пресетом', { kind: 'err', sign: '!' }); return; }
  try {
    const existed = state.userPresets.some((p) => p.name.toLowerCase() === name.toLowerCase());
    await api('/api/gen/presets', { method: 'POST', body: JSON.stringify({ name, settings: state.lighten }) });
    await loadUserPresets();
    openPresetSave(false);
    toast(existed ? `Пресет «${name}» обновлён` : `Пресет «${name}» сохранён`, { kind: 'ok', sign: '✓' });
  } catch (err) { toast(err.message, { kind: 'err', sign: '!' }); }
}
$('#presetSaveBtn').addEventListener('click', savePreset);
$('#presetCancelBtn').addEventListener('click', () => openPresetSave(false));
$('#presetName').addEventListener('keydown', (e) => {
  if (e.key === 'Enter') { e.preventDefault(); savePreset(); }
  if (e.key === 'Escape') openPresetSave(false);
});

$('#lgPresets').addEventListener('click', async (e) => {
  if (e.target.closest('[data-save]')) { openPresetSave($('#presetSave').hidden); return; }
  const del = e.target.closest('[data-del]');
  if (del) {
    const p = state.userPresets.find((x) => x.id === del.dataset.del);
    if (p && await confirmDialog('Удалить пресет?', `Пресет «${p.name}» будет удалён. Уже созданные карты не изменятся.`)) {
      try { await api(`/api/gen/presets/${encodeURIComponent(p.id)}`, { method: 'DELETE' }); await loadUserPresets(); toast('Пресет удалён', { kind: 'info', sign: '•' }); }
      catch (err) { toast(err.message, { kind: 'err', sign: '!' }); }
    }
    return;
  }
  const b = e.target.closest('button[data-p]');
  if (!b) return;
  const p = allPresets().find((x) => x.id === b.dataset.p);
  if (!p) return;
  state.lighten = pickSettings(p.settings);
  saveLighten();
  renderSettings();
});
$('#lgTabs').addEventListener('click', (e) => {
  const b = e.target.closest('button[data-tab]');
  if (!b) return;
  state.genTab = b.dataset.tab;
  saveLighten();
  renderSettings();
});
// Text lists (own blacklist, whitelist): cleaned like the server does, applied when the field loses focus.
$('#lgRows').addEventListener('change', (e) => {
  const ed = e.target.closest('[data-redit]');
  if (ed && (e.target.dataset.rdo != null || e.target.dataset.rdm != null)) {
    const key = ed.dataset.redit, r = ruleOf(key);
    const i = Number(e.target.dataset.rdo ?? e.target.dataset.rdm);
    if (e.target.dataset.rdo != null) r.distances[i] = { ...r.distances[i], other: e.target.value };
    else r.distances[i] = { ...r.distances[i], min: clamp(Math.round(Number(e.target.value) / 50) * 50 || 1000, 50, 3000) };
    setRule(key, r);
    saveLighten();
    refreshSettingsMeta();
    return;
  }
  if (e.target.dataset.text) {
    state.lighten[e.target.dataset.text] = e.target.value.trim().replace(/[^\w\-.{} ]/g, '_').replace(/\.map$/i, '').slice(0, 80);
    e.target.value = state.lighten[e.target.dataset.text];
    saveLighten();
    refreshSettingsMeta();
    return;
  }
  const k = e.target.dataset.list;
  if (!k) return;
  state.lighten[k] = parseList(e.target.value);
  e.target.value = state.lighten[k].join('\n');
  saveLighten();
  // The whitelist note on other tabs and the tab badges depend on it.
  refreshSettingsMeta();
});
// Redraw the tab after a click and keep the focus on the same control.
function rerenderKeepFocus(sel) {
  saveLighten();
  renderSettings();
  if (sel) $(`#lgRows ${sel}`)?.focus();
}
$('#lgRows').addEventListener('click', (e) => {
  const ch = e.target.closest('[data-choice]');
  if (ch) {
    state.lighten[ch.dataset.choice] = JSON.parse(ch.dataset.v);
    rerenderKeepFocus(`[data-choice="${ch.dataset.choice}"][data-v='${ch.dataset.v}']`);
    return;
  }
  const cp = e.target.closest('[data-coplace]');
  if (cp) { setCOpt(cp.dataset.coplace, { placement: cp.dataset.v }); rerenderKeepFocus(`[data-coplace="${cp.dataset.coplace}"][data-v="${cp.dataset.v}"]`); return; }
  const coh = e.target.closest('[data-coheight]');
  if (coh) { setCOpt(coh.dataset.coheight, { heightMode: coh.dataset.v }); rerenderKeepFocus(`[data-coheight="${coh.dataset.coheight}"][data-v="${coh.dataset.v}"]`); return; }
  const ms = e.target.closest('[data-mstate]');
  if (ms) {
    const key = ms.dataset.mstate, v = ms.dataset.v;
    const off = new Set(state.lighten.disabledMonuments || []);
    const rule = ruleOf(key);
    if (v === 'off') { off.add(key); if (state.monEdit === key) state.monEdit = null; } else off.delete(key);
    rule.prefer = v === 'want';
    state.lighten.disabledMonuments = [...off].sort();
    if (v === 'off') { const rules = { ...(state.lighten.monumentRules || {}) }; delete rules[key]; state.lighten.monumentRules = rules; } else setRule(key, rule);
    rerenderKeepFocus(`[data-mstate="${key}"][data-v="${v}"]`);
    return;
  }
  const me = e.target.closest('[data-medit]');
  if (me) {
    state.monEdit = state.monEdit === me.dataset.medit ? null : me.dataset.medit;
    saveLighten();
    renderSettings();
    // The editor opens under the whole list: bring it into view (focus on its first control, without a second jump).
    const ed = state.monEdit && $('#lgRows .redit');
    if (ed) {
      ed.scrollIntoView({ behavior: 'smooth', block: 'start' });
      ed.querySelector('input, button:not([data-rclose])')?.focus({ preventScroll: true });
    } else $(`#lgRows [data-medit="${me.dataset.medit}"]`)?.focus();
    return;
  }
  const ed = e.target.closest('[data-redit]');
  if (ed) {
    const key = ed.dataset.redit;
    const r = ruleOf(key);
    if (e.target.closest('[data-rclose]')) {
      state.monEdit = null;
      rerenderKeepFocus();
      // Back to the monument the editor belonged to.
      const g = $(`#lgRows [data-medit="${key}"]`);
      g?.scrollIntoView({ behavior: 'smooth', block: 'center' });
      g?.focus({ preventScroll: true });
      return;
    }
    if (e.target.closest('[data-rreset]')) { setRule(key, { prefer: r.prefer }); rerenderKeepFocus(); return; }
    const b = e.target.closest('[data-rb]'), t = e.target.closest('[data-rt]');
    if (b) { const set = new Set(r.biomes); set.has(b.dataset.rb) ? set.delete(b.dataset.rb) : set.add(b.dataset.rb); r.biomes = [...set]; setRule(key, r); rerenderKeepFocus(`[data-rb="${b.dataset.rb}"]`); return; }
    if (t) { const n = Number(t.dataset.rt); const set = new Set(r.tiers); set.has(n) ? set.delete(n) : set.add(n); r.tiers = [...set].sort(); setRule(key, r); rerenderKeepFocus(`[data-rt="${n}"]`); return; }
    if (e.target.closest('[data-radd]')) {
      const used = new Set(r.distances.map((d) => d.other));
      const other = state.genMonuments.find((x) => x.rules && x.key !== key && !used.has(x.key));
      if (other) { r.distances = [...r.distances, { other: other.key, min: 1000 }]; setRule(key, r); rerenderKeepFocus(`[data-rdo="${r.distances.length - 1}"]`); }
      return;
    }
    const x = e.target.closest('[data-rdx]');
    if (x) { r.distances = r.distances.filter((_, i) => i !== Number(x.dataset.rdx)); setRule(key, r); rerenderKeepFocus('[data-radd]'); }
    return;
  }
  const r = e.target.closest('[data-reset]');
  if (!r) return;
  GEN_TABS.find((t) => t.id === r.dataset.reset).rows.forEach((row) => { state.lighten[row.k] = structuredClone(GAME_DEFAULTS[row.k]); });  saveLighten();
  renderSettings();
});
$('#lgRows').addEventListener('input', (e) => {
  if (e.target.dataset.list || e.target.dataset.text || e.target.dataset.rdm != null) return; // applied on change
  const ed = e.target.closest('[data-redit]');
  // Custom variants inside the editor are handled below like everywhere else.
  if (ed && (e.target.dataset.rc != null || e.target.dataset.rf)) {
    const key = ed.dataset.redit, r = ruleOf(key);
    if (e.target.dataset.rc != null) { r.center = e.target.checked; setRule(key, r); rerenderKeepFocus('[data-rc]'); return; }
    const f = e.target.dataset.rf;
    r[f] = Number(e.target.value);
    setRule(key, r);
    saveLighten();
    const lbl = e.target.nextElementSibling;
    lbl.textContent = f === 'count' ? (r[f] ? `${r[f]} шт.` : 'как в игре') : r[f] ? `${r[f]} м` : 'нет';
    e.target.closest('.set-row').classList.toggle('off', !r[f]);
    // The gear's badge and the summary follow; the editor stays as it is mid-drag.
    const gear = $(`#lgRows [data-medit="${key}"]`);
    if (gear) { const n = ruleDetails(state.lighten.monumentRules?.[key]) + customsOn(key); gear.classList.toggle('set', !!n); gear.querySelector('i')?.remove(); if (n) gear.insertAdjacentHTML('beforeend', `<i>${n}</i>`); }
    refreshSettingsMeta();
    return;
  }
  const repl = e.target.dataset.cmrepl;
  if (repl) { setCOpt(repl, { replaceOriginal: e.target.checked }); rerenderKeepFocus(`[data-cmrepl="${repl}"]`); return; }
  if (e.target.dataset.comargin) {
    setCOpt(e.target.dataset.comargin, { edgeMargin: Number(e.target.value) });
    e.target.nextElementSibling.textContent = `${e.target.value} м`;
    refreshSettingsMeta();
    return;
  }
  const cmId = e.target.dataset.cm;
  if (cmId) {
    const set = new Set(state.lighten.customMonuments || []);
    if (e.target.checked) set.add(cmId); else set.delete(cmId);
    state.lighten.customMonuments = [...set].sort();
    // The monument's gear counts its chosen variants: redraw, keep the focus.
    rerenderKeepFocus(`[data-cm="${cmId}"]`);
    renderCustomPanel();
    return;
  }
  const mon = e.target.dataset.mon || e.target.dataset.obj;
  if (mon) {
    const key = e.target.dataset.mon ? 'disabledMonuments' : 'disabledObjects';
    const set = new Set(state.lighten[key] || []);
    if (e.target.checked) set.add(mon); else set.delete(mon);
    state.lighten[key] = [...set].sort();
    // Custom variants of a monument show whether it is switched off: redraw the tab, keep the focus.
    if (key === 'disabledMonuments' && state.customMonuments.length) {
      saveLighten();
      renderSettings();
      $(`#lgRows input[data-mon="${mon}"]`)?.focus();
      return;
    }
    e.target.closest('label').classList.toggle('on', e.target.checked);
    saveLighten();
    refreshSettingsMeta();
    return;
  }
  const k = e.target.dataset.lk;
  if (!k) return;
  const row = ALL_ROWS.find((r) => r.k === k);
  // Caps: dragging the slider to its right end means "leave as is".
  state.lighten[k] = row.bool ? e.target.checked : (row.cap && Number(e.target.value) >= row.max ? 100 : Number(e.target.value));
  saveLighten();
  // A switch can enable or disable the options that depend on it: redraw the tab. Sliders update in place (mid-drag).
  if (row.bool) { renderSettings(); $(`#lgRows input[data-lk="${k}"]`)?.focus(); return; }
  e.target.nextElementSibling.textContent = row.fmt(state.lighten[k]);
  e.target.closest('.set-row').classList.toggle('off', isDefault(k, state.lighten[k]));
  // Biome weights change each other's share.
  if (k.startsWith('biome')) $$('#lgRows input[data-lk^="biome"]').forEach((i) => { i.nextElementSibling.textContent = biomeShare(state.lighten[i.dataset.lk]); });
  if (k.startsWith('tier')) $$('#lgRows input[data-lk^="tier"]').forEach((i) => { i.nextElementSibling.textContent = tierShare(state.lighten[i.dataset.lk]); });
  refreshSettingsMeta();
});
renderSettings();

/* ---------- Custom monuments (made in RustEdit around one original monument) ---------- */
async function loadCustomMonuments() {
  try {
    const [list, templates] = await Promise.all([api('/api/custom-monuments'), state.cmTemplates ? null : api('/api/custom-monuments/templates')]);
    state.customMonuments = list;
    if (templates) state.cmTemplates = templates;
    // Selected monuments that were deleted meanwhile drop out of the settings.
    const ids = new Set(list.map((c) => c.id));
    const kept = (state.lighten.customMonuments || []).filter((id) => ids.has(id));
    if (kept.length !== (state.lighten.customMonuments || []).length) { state.lighten.customMonuments = kept; saveLighten(); }
  } catch { /* the panel says so */ }
  renderCustomPanel();
  if (state.page === 'generate') renderSettings();
}

const templateUrl = (key) => `/api/custom-monuments/template/${encodeURIComponent(key)}`;
const cmUsed = (id) => (state.lighten.customMonuments || []).includes(id);
const cmDate = (iso) => (iso ? new Date(iso).toLocaleDateString('ru', { day: 'numeric', month: 'short' }) : '—');

// The "Custom monuments" section: my variants (cards), adding one (3 steps), every monument's template.
function renderCustomPanel() {
  const list = state.customMonuments;
  const tpl = state.cmTemplates || [];
  const hasTpl = new Set(tpl.map((t) => t.key));
  $('#cmSub').textContent = list.length ? `${list.length}` : '';
  $('#cmMineSub').textContent = list.length ? `${list.length}` : '';

  // Step 1: the template select.
  const sel = $('#cmTplKey');
  if (sel.options.length !== tpl.length) {
    const cur = sel.value || 'outpost';
    sel.innerHTML = tpl.map((t) => `<option value="${esc(t.key)}">${esc(t.ru)}</option>`).join('');
    if (tpl.some((t) => t.key === cur)) sel.value = cur;
  }
  $('#cmTplBtn').href = sel.value ? templateUrl(sel.value) : '#';
  $('#cmTplBtn').classList.toggle('disabled', !sel.value);

  // What is being added: a variant of a game monument or an object of its own.
  const kind = state.cmKind || 'variant';
  $$('#cmKind [data-kind]').forEach((b) => { b.classList.toggle('on', b.dataset.kind === kind); b.setAttribute('aria-checked', String(b.dataset.kind === kind)); });
  $$('.cm-flow li[data-for]').forEach((li) => { li.hidden = li.dataset.for !== kind; });
  $('#cmName').placeholder = kind === 'object' ? 'НАПРИМЕР, АРЕНА 1Х1' : 'НАПРИМЕР, МОЙ АВАНПОСТ';

  // The library: what is uploaded. How each is used on a map is set on the generation page.
  $('#cmList').innerHTML = list.length ? list.map(libraryCardHtml).join('') : `<div class="cm-empty">
      <span class="cm-empty-ic">${icon('layers')}</span>
      <h3>Пока ничего не загружено</h3>
      <p>Вариант монумента — ваши постройки вокруг монумента игры (аванпост с вертолётной площадкой, деревня с дрон-станцией). Свой объект — арена или ивент-зона, построенная на пустой карте.</p>
      <p class="muted-p">Загрузите ниже; где и как ставить — в настройках генерации, вкладка «Монументы».</p>
    </div>`;
  // Every monument: its template (if one of our maps has it) and how many variants it has.
  const mons = state.genMonuments;
  $('#cmTplSub').textContent = mons.length ? `доступно ${tpl.length} из ${mons.length}` : '';
  $('#cmTpls').innerHTML = mons.length ? mons.map((m) => {
    const n = list.filter((c) => c.anchorKey === m.key).length;
    const ok = hasTpl.has(m.key);
    return `<div class="cm-tile ${ok ? '' : 'none'} ${sel.value === m.key ? 'sel' : ''}">
      <span class="mico">${monIcon({ prefab: m.prefab || m.key, name: '' }, { zone: true })}</span>
      <div class="t"><b title="${esc(m.ru)}">${esc(m.ru)}</b><small>${n ? `${n} ${plural(n, 'вариант', 'варианта', 'вариантов')}` : ok ? 'вариантов нет' : 'нет шаблона'}</small></div>
      ${ok ? `<a class="icon-btn" href="${templateUrl(m.key)}" download data-cmtpl="${esc(m.key)}" title="Скачать шаблон: ${esc(m.ru)}" aria-label="Скачать шаблон: ${esc(m.ru)}">${icon('download')}</a>`
        : `<span class="icon-btn off" title="Сгенерируйте любую карту, где есть этот монумент">${icon('download')}</span>`}
    </div>`;
  }).join('') : '<p class="hint-p">Список загружается…</p>';
}

// One uploaded custom monument: what it is, its size and date. Nothing to switch here.
function libraryCardHtml(c) {
  const icn = c.standalone ? `<span class="mico obj-ic">${icon('fit')}</span>` : `<span class="mico">${monIcon({ prefab: c.anchorPath, name: '' })}</span>`;
  return `<article class="cm-card ${c.standalone ? 'obj' : ''}">
    <div class="cm-card-top">
      ${icn}
      <div class="t"><b title="${esc(c.name)}">${esc(c.name)}</b><small>${c.standalone ? 'свой объект' : esc(c.anchorRu)}</small></div>
    </div>
    <div class="cm-stats">
      <div><b>${fmt(c.itemCount)}</b><span>${plural(c.itemCount, 'объект', 'объекта', 'объектов')}</span></div>
      <div><b>${Number.isFinite(c.radius) ? Math.round(c.radius) : '—'} м</b><span>радиус</span></div>
      <div><b>${cmDate(c.createdAt)}</b><span>загружен</span></div>
    </div>
    ${c.droppedFar ? `<p class="cm-note">${fmt(c.droppedFar)} ${plural(c.droppedFar, 'объект', 'объекта', 'объектов')} дальше 600 м не вошли.</p>` : ''}
    <div class="cm-card-actions">
      <button type="button" class="btn sm" data-cmopen="${esc(c.standalone ? '' : c.anchorKey || '')}">${icon('gear')}Настроить в генерации</button>
      <button type="button" class="btn sm ghost cm-del" data-cmdel="${esc(c.id)}" title="Удалить" aria-label="Удалить ${esc(c.name)}">${icon('trash')}</button>
    </div>
  </article>`;
}
// Open the generation settings on this monument's editor.
function openMonumentSettings(key) {
  state.genTab = 'mons';
  state.monEdit = key;
  saveLighten();
  go('#/generate');
  renderSettings();
  requestAnimationFrame(() => $('#lgRows .redit')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
}

$('#cmTplKey').addEventListener('change', renderCustomPanel);
$('#cmTplBtn').addEventListener('click', (e) => {
  if (!$('#cmTplKey').value) { e.preventDefault(); return; }
  toast('Готовлю шаблон — первый раз это займёт несколько секунд', { kind: 'info', sign: '↓' });
});
$('#cmTpls').addEventListener('click', (e) => {
  const a = e.target.closest('[data-cmtpl]');
  if (!a) return;
  $('#cmTplKey').value = a.dataset.cmtpl;
  renderCustomPanel();
  toast('Готовлю шаблон — первый раз это займёт несколько секунд', { kind: 'info', sign: '↓' });
});
$('#cmKind').addEventListener('click', (e) => {
  const b = e.target.closest('[data-kind]');
  if (!b) return;
  state.cmKind = b.dataset.kind;
  renderCustomPanel();
});
$('#cmList').addEventListener('click', async (e) => {
  const open = e.target.closest('[data-cmopen]');
  if (open) { openMonumentSettings(open.dataset.cmopen); return; }
  const b = e.target.closest('[data-cmdel]');
  if (!b) return;
  const c = state.customMonuments.find((x) => x.id === b.dataset.cmdel);
  if (!c || !await confirmDialog('Удалить свой монумент?', `«${c.name}» больше не будет ставиться при генерации. Уже созданные карты не изменятся.`)) return;
  try { await api(`/api/custom-monuments/${encodeURIComponent(c.id)}`, { method: 'DELETE' }); toast('Монумент удалён', { kind: 'info', sign: '•' }); }
  catch (err) { toast(err.message, { kind: 'err', sign: '!' }); }
  loadCustomMonuments();
});

let cmFile = null;
function pickCustom(file) {
  if (!file) return;
  if (!/\.map$/i.test(file.name)) { toast('Нужен файл .map', { kind: 'err', sign: '!' }); return; }
  cmFile = file;
  $('#cmDrop').classList.add('has');
  $('#cmDropTitle').textContent = file.name;
  $('#cmDropSub').textContent = `${fmtMB(file.size)} · нажмите, чтобы выбрать другой`;
  $('#cmUpBtn').disabled = false;
}
$('#cmFile').addEventListener('change', (e) => pickCustom(e.target.files[0]));
['dragenter', 'dragover'].forEach((t) => $('#cmDrop').addEventListener(t, (e) => { e.preventDefault(); $('#cmDrop').classList.add('over'); }));
['dragleave', 'drop'].forEach((t) => $('#cmDrop').addEventListener(t, (e) => { e.preventDefault(); $('#cmDrop').classList.remove('over'); }));
$('#cmDrop').addEventListener('drop', (e) => pickCustom(e.dataTransfer.files[0]));
$('#cmUpBtn').addEventListener('click', () => {
  if (!cmFile) return;
  const btn = $('#cmUpBtn'), bar = $('#cmBar');
  btn.disabled = true; bar.hidden = false; bar.querySelector('i').style.width = '0%';
  const xhr = new XMLHttpRequest();
  xhr.open('POST', `/api/custom-monuments/upload?${new URLSearchParams({ name: $('#cmName').value.trim(), kind: state.cmKind || 'variant' })}`);
  xhr.setRequestHeader('X-FlameMaps', '1');
  xhr.setRequestHeader('Content-Type', 'application/octet-stream');
  xhr.upload.onprogress = (e) => {
    if (!e.lengthComputable) return;
    const p = Math.round((e.loaded / e.total) * 100);
    bar.querySelector('i').style.width = `${p}%`;
    btn.textContent = p < 100 ? `Загрузка ${p}%` : 'Разбираю карту…';
  };
  const finish = () => { btn.textContent = 'Загрузить'; bar.hidden = true; };
  xhr.onload = async () => {
    finish();
    let body = null;
    try { body = JSON.parse(xhr.responseText); } catch { /* not json */ }
    if (xhr.status >= 200 && xhr.status < 300) {
      toast(`«${body.name}» загружен: ${fmt(body.itemCount)} ${plural(body.itemCount, 'объект', 'объекта', 'объектов')}${body.standalone ? '' : ` вокруг монумента «${body.anchorRu}»`}. Включается в настройках генерации`,
        { kind: 'ok', sign: '+1', onAction: () => openMonumentSettings(body.standalone ? '' : body.anchorKey), timeout: 7000 });
      cmFile = null; $('#cmFile').value = ''; $('#cmName').value = '';
      $('#cmDrop').classList.remove('has'); $('#cmDropTitle').textContent = 'Карта из RustEdit'; $('#cmDropSub').textContent = 'перетащите .map или нажмите, чтобы выбрать';
      await loadCustomMonuments();
    } else {
      btn.disabled = false;
      toast(body?.error || `Ошибка загрузки (${xhr.status})`, { kind: 'err', sign: '!', timeout: 9000 });
    }
  };
  xhr.onerror = () => { finish(); btn.disabled = false; toast('Связь прервалась', { kind: 'err', sign: '!' }); };
  xhr.send(cmFile);
});

/* ---------- Upload a ready .map ---------- */
let upFile = null;
function pickUpload(file) {
  if (!file) return;
  if (!/\.map$/i.test(file.name)) { toast('Нужен файл .map', { kind: 'err', sign: '!' }); return; }
  upFile = file;
  $('#drop').classList.add('has');
  $('#dropTitle').textContent = file.name;
  $('#dropSub').textContent = `${fmtMB(file.size)} · нажмите, чтобы выбрать другой`;
  if (!$('#upName').value) $('#upName').placeholder = file.name.replace(/\.map$/i, '').toUpperCase();
  $('#upBtn').disabled = false;
}
$('#mapFile').addEventListener('change', (e) => pickUpload(e.target.files[0]));
['dragenter', 'dragover'].forEach((t) => $('#drop').addEventListener(t, (e) => { e.preventDefault(); $('#drop').classList.add('over'); }));
['dragleave', 'drop'].forEach((t) => $('#drop').addEventListener(t, (e) => { e.preventDefault(); $('#drop').classList.remove('over'); }));
$('#drop').addEventListener('drop', (e) => pickUpload(e.dataTransfer.files[0]));

$('#upBtn').addEventListener('click', () => {
  if (!upFile) return;
  const btn = $('#upBtn');
  const bar = $('#upBar');
  btn.disabled = true;
  bar.hidden = false;
  bar.querySelector('i').style.width = '0%';
  const qs = new URLSearchParams({ file: upFile.name, name: $('#upName').value.trim() });
  const xhr = new XMLHttpRequest();
  xhr.open('POST', `/api/maps/upload?${qs}`);
  xhr.setRequestHeader('X-FlameMaps', '1');
  xhr.setRequestHeader('Content-Type', 'application/octet-stream');
  xhr.upload.onprogress = (e) => {
    if (!e.lengthComputable) return;
    const p = Math.round((e.loaded / e.total) * 100);
    bar.querySelector('i').style.width = `${p}%`;
    btn.textContent = p < 100 ? `Загрузка ${p}%` : 'Проверка файла…';
  };
  const finish = () => { btn.textContent = 'Загрузить и обработать'; bar.hidden = true; };
  xhr.onload = async () => {
    finish();
    let body = null;
    try { body = JSON.parse(xhr.responseText); } catch { /* not json */ }
    if (xhr.status >= 200 && xhr.status < 300) {
      if (xhr.status !== 201) toast('Эта карта уже есть — открываю её', { kind: 'info', sign: '•' });
      upFile = null;
      $('#mapFile').value = '';
      $('#upName').value = '';
      $('#upName').placeholder = 'ИЗ ИМЕНИ ФАЙЛА';
      $('#drop').classList.remove('has');
      $('#dropTitle').textContent = 'Перетащите .map сюда';
      $('#dropSub').textContent = 'или нажмите, чтобы выбрать файл';
      const maps = await api('/api/maps');
      await applyMaps(maps, JSON.stringify(maps));
      go(body.status === 'Done' ? `#/map/${body.id}` : `#/build/${body.id}`);
    } else {
      btn.disabled = false;
      toast(body?.error || (xhr.status === 413 ? 'Файл слишком большой' : `Ошибка загрузки (${xhr.status})`), { kind: 'err', sign: '!' });
    }
  };
  xhr.onerror = () => { finish(); btn.disabled = false; toast('Связь прервалась', { kind: 'err', sign: '!' }); };
  xhr.send(upFile);
});

// The generation page is only settings + the button: progress lives on the job's own page (#/build/{id}).
function renderGenerate() {
  // The map and what will be made on top, the settings below. Upload and custom monuments are pages of their own.
  renderGenBanner();
  renderSummary();
}

// What is being made right now, as a clear link above the settings (the top-bar gauges are easy to miss).
function renderGenBanner() {
  const running = state.maps.find((m) => m.status === 'Running');
  const q = queued();
  const box = $('#genBanner');
  box.hidden = !running && !q.length;
  if (box.hidden) { box.innerHTML = ''; return; }
  const main = running || q[0];
  const more = q.filter((m) => m !== main);
  box.innerHTML = `
    <a class="gb-main" href="#/build/${esc(main.id)}">
      <span class="ga-dot ${main.status}"></span>
      <span class="gb-text"><small>${running ? 'Сейчас генерируется' : 'Ждёт очереди'}</small><b>${esc(mapTitle(main))} · ${sizeM(main)}</b></span>
      ${running ? `<span class="gb-bar"><i style="width:${running.progress || 0}%"></i></span><span class="gb-pct">${running.progress || 0}%</span>` : ''}
      <span class="btn green sm">${icon('open')}Открыть</span>
    </a>
    ${more.length ? `<div class="gb-queue"><small>В очереди · ${more.length}</small><div class="gb-chips">${more.slice(0, 4).map((m) => `
      <a class="gb-chip" href="#/build/${esc(m.id)}" title="Открыть"><i>${queuePosition(m)}</i>${esc(mapLabel(m))}</a>`).join('')}${more.length > 4 ? `<span class="gb-more">ещё ${more.length - 4}</span>` : ''}</div></div>` : ''}`;
}

/* ---------- Jobs in progress: a list under the top-bar "Генерация" / "Очередь" gauges ---------- */
function queuePopHtml() {
  const running = state.maps.find((m) => m.status === 'Running');
  const active = [running, ...queued()].filter(Boolean);
  if (!active.length) return '<p class="muted-p">Сейчас ничего не генерируется и очередь пуста.</p>';
  return `<p class="label">${running ? 'Идёт генерация' : 'Очередь'}</p>` + active.map((m) => `
    <a class="gen-active" href="#/build/${esc(m.id)}">
      <span class="ga-dot ${m.status}"></span><b>${esc(mapLabel(m))}</b>
      <span>${m.status === 'Running' ? `${m.progress}%` : `№${queuePosition(m)} в очереди`}</span>${icon('open')}</a>`).join('');
}
function setQueuePop(open) {
  const pop = $('#queuePop');
  pop.hidden = !open;
  ['#vGen', '#vQueue'].forEach((s) => $(s).setAttribute('aria-expanded', String(open)));
  if (open) pop.innerHTML = queuePopHtml();
}
$('#vGen').addEventListener('click', (e) => {
  e.stopPropagation();
  // Something is being made: straight to it. Otherwise show the (maybe empty) list.
  const running = state.maps.find((m) => m.status === 'Running');
  if (running) { setQueuePop(false); go(`#/build/${running.id}`); return; }
  setQueuePop($('#queuePop').hidden);
});
$('#vQueue').addEventListener('click', (e) => { e.stopPropagation(); setQueuePop($('#queuePop').hidden); });
$('#queuePop').addEventListener('click', (e) => { if (e.target.closest('a')) setQueuePop(false); });
document.addEventListener('click', (e) => { if (!$('#queuePop').hidden && !e.target.closest('#queuePop')) setQueuePop(false); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('#queuePop').hidden) setQueuePop(false); });

/* =========================================================================
   Build page (#/build/{id}): one job from the button press to its map page
   ========================================================================= */
const stepsFor = (job) => (job.kind === 'Custom' ? STEPS_LOAD : job.lighten && needsSecondPass(pickSettings(job.lighten)) ? STEPS_TWO_PASS : STEPS);
function stepsHtml(steps, p) {
  return steps.map((s, i) => {
    const from = i ? steps[i - 1].to : 0;
    const cls = p >= s.to ? 'done' : p >= from ? 'now' : '';
    return `<li class="${cls}"><span class="box">${cls === 'done' ? icon('check') : ''}</span>${s.ru}</li>`;
  }).join('');
}
const PREVIEW_NOTES = (job) => {
  const twoPass = job.lighten && needsSecondPass(pickSettings(job.lighten));
  return {
    relief: 'рельеф и биомы', monuments: 'монументы расставлены', roads: 'дороги проложены',
    generated: twoPass ? 'генерация готова, правки ещё впереди' : 'генерация готова',
    'relief-s': 'рельеф, биомы и леса уже по вашим настройкам',
    'monuments-s': 'монументы расставлены · с вашими настройками',
    'roads-s': 'дороги проложены · с вашими настройками',
    'generated-s': 'генерация готова · с вашими настройками',
    edited: 'после правок',
    terrain: twoPass ? 'итоговая карта' : 'карта загружена',
  };
};

function buildSettingsHtml(job) {
  if (isCustom(job)) return `<p class="muted-p">Загруженный файл${job.name ? ` «${esc(job.name)}»` : ''}: сервер откроет его и снимет картинку и статистику.</p>`;
  const chips = job.lighten ? settingChips(pickSettings(job.lighten), job.size) : [];
  return chips.length ? `<ul class="sum-chips">${chips.map((c) => `<li>${esc(c)}</li>`).join('')}</ul>` : '<p class="muted-p">Обычная карта Rust по сиду, без изменений.</p>';
}

// Drawn once per job and status, then updated in place (progress, steps, picture) so nothing flickers.
function renderBuild(force = false) {
  const job = currentMap();
  if (!job) return;
  // Finished: the map page takes over (it shows the result and the report).
  if (job.status === 'Done') { go(`#/map/${job.id}`); return; }
  $('#buildTitle').textContent = `Генерация · ${mapLabel(job)}`;
  $('#buildSub').textContent = job.status === 'Running' ? `${job.progress || 0}%` : STATUS_RU[job.status];

  const shellSig = `${job.id}|${job.status}`;
  if (force || state.buildSig !== shellSig) {
    state.buildSig = shellSig;
    state.buildPreview = -1;
    state.curStepSig = '';
    $('#buildBody').innerHTML = buildBodyHtml(job);
    $('#buildPrev').innerHTML = `<div class="prev-wait"><span class="prev-scan"></span><b>${job.status === 'Queued' ? 'Ждёт очереди' : job.status === 'Failed' ? 'Генерация сорвалась' : 'Карта строится'}</b>
      <small>${job.status === 'Failed' ? 'Подробности справа.' : 'Картинка появится, как только сервер сгенерирует рельеф, — задолго до конца генерации.'}</small></div>`;
    $('#curLog')?.addEventListener('toggle', (e) => { prefs.logOpen = e.target.open; savePrefs(); if (e.target.open) pollLog(true); });
    pollLog(true);
  }

  if (job.status === 'Queued') {
    const n = queuePosition(job);
    const run = state.maps.find((m) => m.status === 'Running');
    $('#bQueue').textContent = `№${n}`;
    $('#bQueueText').textContent = run ? `Сейчас генерируется ${mapLabel(run)} (${run.progress}%).` : 'Сервер вот-вот начнёт.';
  }
  if (job.status === 'Running') {
    const p = job.progress || 0;
    $('#curStage').textContent = job.stage || 'Генерация';
    $('#curBar').style.width = `${p}%`;
    $('#curPct').textContent = `${p}%`;
    const steps = stepsFor(job);
    const stepIdx = steps.findIndex((s) => p < s.to);
    if (state.curStepSig !== `${job.id}|${stepIdx}`) {
      state.curStepSig = `${job.id}|${stepIdx}`;
      $('#curSteps').innerHTML = stepsHtml(steps, p);
      $('#crtStep').textContent = `ЭТАП ${stepIdx < 0 ? steps.length : stepIdx + 1}/${steps.length}`;
    }
  }

  // New picture from the server: load it first, then swap, so the old one stays until the new one is ready.
  const v = job.previewVersion || 0;
  if (v > 0 && v !== state.buildPreview) {
    state.buildPreview = v;
    const url = `${fileUrl(job, 'preview.jpg')}&p=${v}`;
    const img = new Image();
    img.onload = () => {
      if (state.mapId !== job.id || state.buildPreview !== v || state.page !== 'build') return;
      const label = PREVIEW_NOTES(job)[job.previewNote] || 'обновлено';
      $('#buildPrev').innerHTML = `<img src="${url}" alt="Карта ${esc(mapLabel(job))} по ходу генерации"><span class="prev-tag">Предпросмотр · ${label}</span>`;
    };
    img.src = url;
  }
}

function buildBodyHtml(job) {
  const head = `<h2 class="b-title">${esc(mapTitle(job))}</h2><p class="cur-meta">${kindTxt(job)} · ${sizeM(job)}</p>`;
  const settings = `<p class="label" style="margin-top:14px">Настройки</p>${buildSettingsHtml(job)}`;
  if (job.status === 'Failed') {
    return `${head}<div class="error-box">${esc(job.error || 'Сервер завершился с ошибкой.')}</div>
      <div class="actions"><button class="btn green wide" type="button" data-retry="${esc(job.id)}">${icon('refresh')}Повторить</button>
        <a class="btn sm" href="${fileUrl(job, 'server.log')}" target="_blank" rel="noopener">${icon('file')}Лог</a>
        ${isLight(job) && job.mapFile ? `<a class="btn sm" href="${fileUrl(job, 'server-pass1.log')}" target="_blank" rel="noopener">${icon('file')}Лог 1-го прохода</a>` : ''}
        <button class="btn sm red" type="button" data-del="${esc(job.id)}">${icon('trash')}Удалить</button></div>${settings}`;
  }
  if (job.status === 'Queued') {
    return `${head}<div class="b-queue"><b id="bQueue"></b><span><small>в очереди</small><span id="bQueueText"></span></span></div>
      <div class="actions"><button class="btn red wide" type="button" data-cancel="${esc(job.id)}">${icon('x')}Убрать из очереди</button></div>${settings}`;
  }
  return `${head}
    <p class="cur-stage" id="curStage"></p>
    <div class="pbar"><i id="curBar"></i></div>
    <div class="cur-row">
      <div><small>Прогресс</small><b id="curPct">0%</b></div>
      <div><small>Прошло</small><b data-elapsed>—</b></div>
      <div><small>Осталось</small><b data-left>—</b></div>
    </div>
    <ol class="steps" id="curSteps"></ol>
    ${settings}
    <details class="cur-log" id="curLog" ${prefs.logOpen ? 'open' : ''}>
      <summary>Лог сервера</summary>
      <div class="crt" aria-label="Лог сервера"><div class="crt-head"><span>RUSTDEDICATED · ЛОГ</span><span id="crtStep"></span></div><div class="crt-lines" id="crtLines"><div>&gt; подключение…</div></div></div>
    </details>
    <p class="hint-p">Когда карта будет готова, откроется её страница. Можно уйти со страницы — генерация продолжится.</p>`;
}

// Live terminal: tail of the running job's server log (only while the log is unfolded).
let logBusy = false;
async function pollLog(now = false) {
  const job = currentMap();
  if (state.page !== 'build' || !job || job.status !== 'Running' || logBusy || !$('#curLog')?.open) return;
  if (!now && document.hidden) return;
  logBusy = true;
  try {
    const lines = await api(`/api/maps/${encodeURIComponent(job.id)}/log?lines=14`);
    const box = $('#crtLines');
    if (box && lines?.length) box.innerHTML = lines.map((l) => `<div>&gt; ${esc(l)}</div>`).join('');
  } catch { /* next tick */ }
  logBusy = false;
}
setInterval(pollLog, 2000);

$('#buildBody').addEventListener('click', async (e) => {
  const c = e.target.closest('[data-cancel]');
  const r = e.target.closest('[data-retry]');
  const d = e.target.closest('[data-del]');
  if (c) {
    const m = byId(c.dataset.cancel);
    if (m && await confirmDialog('Убрать из очереди?', `Карта ${mapLabel(m)} не будет сгенерирована.`, 'Убрать')) {
      await removeMap(m, 'Карта убрана из очереди');
      go('#/generate');
    }
  }
  if (d) {
    const m = byId(d.dataset.del);
    if (m && await confirmDialog('Удалить карту?', `Задание ${mapLabel(m)} и его файлы будут удалены.`)) { await removeMap(m, 'Карта удалена'); go('#/generate'); }
  }
  if (r) await retryMap(byId(r.dataset.retry));
});

/* =========================================================================
   Map page
   ========================================================================= */
const currentMap = () => byId(state.mapId);

function showEmpty(title, text, note) {
  $('#empty').hidden = false;
  $('#emptyTitle').textContent = title;
  $('#emptyText').textContent = text;
  $('#emptyNote').textContent = note || '';
}

async function renderMapPage(force = false) {
  const job = currentMap();
  if (!job) return;
  $('#mapTitle').textContent = `Карта · ${mapLabel(job)}`;
  const mins = job.startedAt && job.finishedAt ? fmtDur((new Date(job.finishedAt) - new Date(job.startedAt)) / 1000) : '';
  $('#mapSub').textContent = job.status === 'Done' ? [job.summary ? `${fmt1(job.summary.landKm2)} км² суши` : '', mins && `${isCustom(job) ? 'обработка' : 'генерация'} ${mins}`].filter(Boolean).join(' · ') : STATUS_RU[job.status];

  const sig = JSON.stringify(job) + '|' + state.tab;
  if (!force && sig === state.infoSig) return;
  state.infoSig = sig;
  const body = $('#infoBody');

  // Not finished (e.g. "Заново" pressed on this page): the build page shows it.
  if (job.status !== 'Done') { destroyViewer(); go(`#/build/${job.id}`); return; }

  const meta = await loadMeta(job);
  if (state.mapId !== job.id || state.page !== 'map') return;
  if (!meta) { body.innerHTML = '<div class="error-box">Не удалось прочитать map.json</div>'; return; }
  $('#empty').hidden = true;
  if (state.viewerFor !== job.id + job.finishedAt) openViewer(job, meta);
  body.innerHTML = doneInfo(job, meta);
  bindInfo(job, meta);
  if (isLight(job) && state.mode === 'admin' && $('#lgReport')) renderLightenReport(job);
}

// What the generator settings did to this map: generator options (job), edits (lighten.json, written by the plugin
// in pass 1 together with the trees the fresh world had) and the trees of the final map (map.json).
const BIOME_ORDER = ['Temperate', 'Tundra', 'Arctic', 'Jungle', 'Arid'];
async function renderLightenReport(job) {
  const [r, meta, g] = await Promise.all([loadExtra(job, 'lighten.json'), loadMeta(job), loadExtra(job, 'gen-report.json')]);
  const box = $('#lgReport');
  if (!box) return;
  const s = job.lighten || {};
  const row = (k, v, cls = '') => `<div class="${cls}"><span>${k}</span><b>${v}</b></div>`;
  const pct = (a, b) => (a ? `${b >= a ? '+' : '−'}${Math.abs(Math.round((100 * (b - a)) / a))}%` : '');
  const out = [];

  // What the plugin did while the world was generated (gen-report.json).
  if (g?.relief) {
    const rf = g.relief, parts = [];
    if (rf.mountains != null && rf.mountains !== 100) parts.push(`горы ${rf.mountains}%`);
    if (rf.hills != null && rf.hills !== 100) parts.push(`холмы ${rf.hills}%`);
    if (rf.landSize) parts.push(`суша ${rf.landSize}%`);
    if (rf.islandsRemoved) parts.push(`убрано островков: ${rf.islandsRemoved}`);
    if (rf.shallowShore) parts.push('мелководье');
    if (parts.length) out.push(row('Рельеф', parts.join(' · ')));
  }
  if (g?.rivers) out.push(row('Реки', `${g.rivers.now} (игра: ${g.rivers.game})${g.rivers.widthPct !== 100 ? ` · ширина ${g.rivers.widthPct}%` : ''}`));
  if (g?.biomeAngle != null || g?.tierAngle != null) {
    const side = (a) => SIDE_RU[['n', 'ne', 'e', 'se', 's', 'sw', 'w', 'nw'][Math.round(a / 45) % 8]];
    out.push(row('Стороны', [g.biomeAngle != null ? `снег на ${side(g.biomeAngle)}` : '', g.tierAngle != null ? `тир 2 на ${side(g.tierAngle)}` : ''].filter(Boolean).join(' · ')));
  }
  for (const m of g?.monuments || []) {
    const ru = state.genMonuments.find((x) => x.key === m.key)?.ru || m.name || m.key;
    const v = m.placed >= m.want ? `${m.placed} шт.${m.relaxed ? ` · ${m.relaxed} с ослабленными правилами` : ''}`
      : `${m.placed} из ${m.want} — не хватило места`;
    out.push(row(`Монумент «${esc(ru)}»`, v, m.placed < m.want ? 'warn' : ''));
  }

  // Generator (world config).
  if (s.biomeArid != null && (s.biomeArid !== 40 || s.biomeTemperate !== 15 || s.biomeTundra !== 15 || s.biomeArctic !== 30))
    out.push(row('Биомы генератора', `пустыня ${s.biomeArid} · лес ${s.biomeTemperate} · тундра ${s.biomeTundra} · снег ${s.biomeArctic}`));
  const without = [['mainRoads', 'главных дорог'], ['sideRoads', 'второстепенных дорог'], ['trails', 'троп'], ['rivers', 'рек'],
    ['powerlines', 'ЛЭП'], ['aboveGroundRails', 'наземной ж/д'], ['belowGroundRails', 'метро'], ['underwaterLabs', 'подводных лаб']]
    .filter(([k]) => s[k] === false).map(([, ru]) => ru);
  if (without.length) out.push(row('Без', without.join(', ')));
  const mons = (s.disabledMonuments || []).map((k) => state.genMonuments.find((m) => m.key === k)?.ru || k);
  if (mons.length) out.push(row('Не ставились', esc(mons.join(', '))));
  const objs = (s.disabledObjects || []).map((k) => state.genObjects.find((m) => m.key === k)?.ru || k);
  if (objs.length) out.push(row('Без объектов', esc(objs.join(', '))));
  if ((s.extraBlacklist || []).length) out.push(row('Свои префабы (запрет)', esc(s.extraBlacklist.join(', '))));
  if ((s.prefabWhitelist || []).length) out.push(row('Белый список', esc(s.prefabWhitelist.join(', '))));
  if (s.tier0 != null && (s.tier0 !== 30 || s.tier1 !== 30 || s.tier2 !== 40)) {
    const sum = s.tier0 + s.tier1 + s.tier2 || 1;
    out.push(row('Тиры 0 / 1 / 2', `${Math.round((100 * s.tier0) / sum)} / ${Math.round((100 * s.tier1) / sum)} / ${Math.round((100 * s.tier2) / sum)}%`));
  }

  // Trees per biome: the fresh world (pass 1) → the final map.
  const before = r?.before?.vegetation?.trees;
  const after = meta?.entities?.byBiome?.trees;
  if (after) {
    const total = (o) => Object.values(o || {}).reduce((a, b) => a + b, 0);
    out.push(row('Деревья', before ? `${fmt(total(before))} → ${fmt(total(after))} (${pct(total(before), total(after))})` : fmt(total(after))));
    for (const b of BIOME_ORDER) {
      const a = before?.[b] || 0, z = after[b] || 0;
      if (!a && !z) continue;
      out.push(row(`· ${BIOME[b].ru}`, before ? `${fmt(a)} → ${fmt(z)}${a ? ` (${pct(a, z)})` : ''}` : fmt(z), 'sub'));
    }
  }
  const sb = r?.before?.biomes, sa = meta?.biomes?.shares;
  if (sb && sa && r.biomes) out.push(row('Джунгли, % суши', `${fmt1(100 * (sb.Jungle || 0))}% → ${fmt1(100 * (sa.Jungle || 0))}%`));

  // Edits of the .map.
  const p = r?.prefabs || {};
  const pf = (key, ru) => (p[key]?.removed ? row(ru, `−${fmt(p[key].removed)} из ${fmt(p[key].total)}`) : '');
  out.push(pf('smallCliffs', 'Мелкие скалы'), pf('rockFormations', 'Каменные россыпи'), pf('hillCliffs', 'Скалы на холмах'), pf('riverSound', 'Звуки рек'));
  if (r?.forest) {
    const where = { Temperate: 'умеренный лес', Tundra: 'тундра', Arctic: 'снег', Jungle: 'джунгли', Arid: 'пустыня' };
    for (const b of BIOME_ORDER) {
      const f = r.forest[b];
      if (f?.cut) out.push(row(`Вырублено лесов: ${where[b]}`, `−${Math.round((100 * f.cut) / Math.max(1, f.pixels))}% площади`));
    }
  }
  if (r?.vines?.removed) out.push(row('Деревья с лианами вне джунглей', `−${fmt(r.vines.removed)} из ${fmt(r.vines.total)}`));
  for (const c of r?.customMonuments || []) {
    out.push(row(`Свой монумент «${esc(c.name)}»`, c.instances
      ? `${c.instances} шт. · +${fmt(c.added)} ${plural(c.added, 'объект', 'объекта', 'объектов')}`
      : 'такого монумента на карте нет'));
  }
  for (const [k, n] of Object.entries(r?.clearedAroundMonuments || {})) {
    const ru = state.genMonuments.find((x) => x.key === k)?.ru || k;
    out.push(row(`Расчищено вокруг «${esc(ru)}»`, `−${fmt(n)} ${plural(n, 'скала', 'скалы', 'скал')}`));
  }
  if (r?.roadPixelsFreed) out.push(row('Строительство на дорогах', 'разрешено'));
  if (r?.jungleBeachPixels) out.push(row('Спавн на пляжах джунглей', 'разрешён'));
  if (r?.resolution && Object.keys(r.resolution).length) out.push(row('Разрешение слоёв', 'уменьшено'));
  if (r?.pathsRemoved?.rivers) out.push(row('Реки', `засыпаны: ${r.pathsRemoved.rivers}`));
  if (r?.pathsRemoved?.powerlines) out.push(row('ЛЭП', `убраны: ${r.pathsRemoved.powerlines}`));

  const html = out.filter(Boolean).join('');
  box.innerHTML = html ? `<p class="label">Настройки карты</p><div class="lighten-report">${html}</div>` : '';
}

async function loadMeta(job) {
  const key = job.id + job.finishedAt;
  if (state.meta[key]) return state.meta[key];
  try {
    const res = await fetch(fileUrl(job, 'map.json'), { cache: 'no-cache' });
    if (!res.ok) return null;
    return (state.meta[key] = await res.json());
  } catch { return null; }
}
// heat.json / paths.json are optional (maps made by older plugin versions lack them).
async function loadExtra(job, name) {
  const key = job.id + job.finishedAt + name;
  if (key in state.extra) return state.extra[key];
  try {
    const res = await fetch(fileUrl(job, name), { cache: 'no-cache' });
    state.extra[key] = res.ok ? await res.json() : null;
  } catch { state.extra[key] = null; }
  return state.extra[key];
}

function hero(job, desc) {
  return `<div class="hero">${slotHtml(job, { extra: 'sel' })}<div><h2>${esc(mapTitle(job))}</h2><p>${desc}</p></div></div>`;
}

function doneInfo(job, meta) {
  const majors = (meta.monuments || []).filter(isMajor).length;
  const s = job.summary || {};
  const desc = `${kindTxt(job)} ${meta.size} м. Суша ${fmt1(s.landKm2)} км², ${majors} ${plural(majors, 'монумент', 'монумента', 'монументов')}. Создана ${ago(job.finishedAt)}.`;
  const tabs = [['overview', 'Обзор', ''], ['monuments', 'Монументы', majors], ['objects', 'Объекты', '']]
    .map(([id, ru, n]) => `<button type="button" role="tab" data-tab="${id}" aria-selected="${state.tab === id}">${ru}${n !== '' ? `<span class="n">${n}</span>` : ''}</button>`).join('');
  const body = state.tab === 'monuments' ? monumentsTab(meta) : state.tab === 'objects' ? objectsTab(meta) : overviewTab(job, meta);
  return `${hero(job, desc)}<div class="tabs" role="tablist">${tabs}</div><div style="display:flex;flex-direction:column;gap:14px">${body}</div>`;
}

const rocksOf = (meta) => Object.entries(meta.prefabs?.groups || {}).filter(([k]) => HEAVY_PREFAB.test(k)).reduce((a, [, v]) => a + v, 0);

function overviewTab(job, meta) {
  const s = job.summary || {};
  const km2 = s.landKm2 || 1;
  const rocks = rocksOf(meta);
  const w = meta.world || {};
  const ents = meta.entities?.types || {};
  const mons = meta.monuments || [];
  const bar = (v, cap, color) => `<span class="bar"><i style="width:${clamp((v / cap) * 100, 2, 100)}%;background:${color}"></i></span>`;

  let hint = 'деревья + кусты + скалы на км² суши';
  let hintCls = '';
  const others = state.maps.filter((m) => m.status === 'Done' && m.id !== job.id && m.summary?.density);
  if (others.length && s.density) {
    const avg = others.reduce((a, m) => a + m.summary.density, 0) / others.length;
    const diff = Math.round(((s.density - avg) / avg) * 100);
    if (Math.abs(diff) < 3) hint = 'на уровне других ваших карт';
    else if (diff < 0) { hint = `на ${-diff}% легче других ваших карт`; hintCls = 'good'; }
    else { hint = `на ${diff}% тяжелее других ваших карт`; hintCls = 'bad'; }
  }

  const shares = Object.entries(meta.biomes?.shares || {});
  const legend = shares.map(([k, v]) => `<span style="--c:${BIOME[k]?.color || '#888'}">${esc(BIOME[k]?.ru || k)} ${(v * 100).toFixed(0)}%</span>`).join('');
  const d = (k, v) => `<div><span>${k}</span><b>${v}</b></div>`;
  const catCount = (id) => mons.filter((m) => isMajor(m) && catOf(m).id === id).length;

  return `
    <div class="stats">
      <div class="stat"><span class="k">Деревья</span><span class="v">${fmt(s.trees)}</span>${bar(s.trees / km2, 7000, 'var(--cond)')}</div>
      <div class="stat"><span class="k">Кусты</span><span class="v">${fmt(s.bushes)}</span>${bar(s.bushes / km2, 2500, 'var(--cond)')}</div>
      <div class="stat"><span class="k">Скалы и камни</span><span class="v">${fmt(rocks)}</span>${bar(rocks / km2, 4500, 'var(--yellow)')}</div>
      <div class="stat" title="Чем меньше, тем выше FPS у игроков"><span class="k">Нагрузка на FPS</span><span class="v">${fmt(s.density)} / км²</span>${bar(s.density, 14000, 'var(--brand)')}<span class="hint ${hintCls}">${hint}</span></div>
    </div>
    <div><p class="label">Биомы</p>${biomeBar(meta.biomes?.shares, 'lg')}<div class="legend">${legend}</div></div>
    <div><p class="label">Данные карты</p>
      <div class="datalist">
        ${d('Суша', `${((meta.biomes?.landShare || 0) * 100).toFixed(0)}%`)}
        ${d('Монументы', mons.filter(isMajor).length)}
        ${d('Безоп. зоны', catCount('safe'))}
        ${d('Крупные', catCount('big'))}
        ${d('Пещеры', w.caves ?? '—')}
        ${d('Реки', w.rivers ?? '—')}
        ${d('Озёра', w.lakes ?? '—')}
        ${d('Руда', fmt(ents.OreResourceEntity))}
        ${d('Дороги', w.roadsKm != null ? fmt1(w.roadsKm) + ' км' : '—')}
        ${d('Ж/д', w.railsKm == null ? '—' : w.railsKm > 0 ? fmt1(w.railsKm) + ' км' : 'нет')}
      </div>
      ${meta.world ? '' : '<p class="muted-p" style="margin-top:6px">Часть данных появится после повторной генерации карты.</p>'}
    </div>
    ${state.mode === 'viewer' ? `
    <div class="actions">
      <a class="btn sm" href="${fileUrl(job, 'map.jpg')}" target="_blank" rel="noopener">${icon('image')}Картинка</a>
      <button class="btn sm" data-act="link">${icon('link')}Ссылка</button>
    </div>` : `
    ${isLight(job) ? '<div id="lgReport"></div>' : ''}
    ${needsLevelUrl(job)
      ? `<div class="cfg"><b>server.levelurl</b> "${esc(levelUrlOrPlaceholder(job))}"<button type="button" data-act="copycfg" title="Скопировать" aria-label="Скопировать конфиг">${icon('copy')}</button></div>
         <p class="muted-p">${isLight(job) ? 'Карта со своими настройками — отдельный файл' : 'Загруженная карта'}: ставится на сервер через server.levelurl.
           ${levelUrl(job)
             ? 'Ссылка ведёт на этот сайт: по ней карту скачивают игровой сервер и каждый игрок. Не делитесь ею до вайпа. После «Заново» ссылка сменится.'
             : 'Выложите .map на хостинг с прямой ссылкой.'}</p>`
      : `<div class="cfg"><b>server.seed</b> ${meta.seed}\n<b>server.worldsize</b> ${meta.size}<button type="button" data-act="copycfg" title="Скопировать" aria-label="Скопировать конфиг">${icon('copy')}</button></div>`}
    <div class="actions">
      <button class="btn green wide" data-act="share">${icon('link')}Поделиться с игроками</button>
      ${job.mapFile ? `<a class="btn wide" href="${fileUrl(job, job.mapFile)}" download>${icon('download')}Скачать .map · ${fmtMB(job.mapFileBytes)}</a>` : ''}
      ${job.cargoFile ? `<a class="btn sm" href="${fileUrl(job, job.cargoFile)}" download title="Положите в папку server/&lt;identity&gt; рядом с картой: сервер не будет строить путь карго при первом запуске">${icon('route')}Путь карго (.dat)</a>` : ''}
      <a class="btn sm" href="${fileUrl(job, 'map.jpg')}" target="_blank" rel="noopener">${icon('image')}Картинка</a>
      <a class="btn sm" href="${shareUrl(job)}" target="_blank" rel="noopener">${icon('open')}Как видят игроки</a>
      <button class="btn sm" data-act="regen">${icon('refresh')}Заново</button>
      <button class="btn sm red" data-act="delete">${icon('trash')}Удалить</button>
    </div>`}`;
}

function monumentsTab(meta) {
  return `<div id="monCheck">${monumentChecklist(meta)}</div>`;
}

// Which of the game's monuments this map has (with how many) and which it lacks, grouped like the map legend.
function catalogRows(meta) {
  const all = (meta.monuments || []).map((m, idx) => ({ m, idx }));
  return MONUMENT_CATALOG.map((c) => ({ c, hits: all.filter(({ m }) => catalogMatch(c, m)).map((h) => h.idx) }));
}
function monumentChecklist(meta) {
  const rows = catalogRows(meta);
  const have = rows.filter((r) => r.hits.length).length;
  const total = rows.length;
  const f = state.monCheck;
  const filters = [['all', 'Все', total], ['have', 'Есть', have], ['miss', 'Нет', total - have]]
    .map(([id, ru, n]) => `<button type="button" data-moncheck="${id}" class="${f === id ? 'on' : ''}" aria-pressed="${f === id}">${ru}<span class="n">${n}</span></button>`).join('');
  const shown = rows.filter((r) => f === 'all' || (f === 'have') === r.hits.length > 0);
  const name = (c) => state.names[c.en] || c.ru;
  const item = ({ c, hits }) => {
    const has = hits.length > 0;
    const title = has ? `${name(c)}: ${hits.length} на карте${hits.length > 1 ? ' — нажмите ещё раз, чтобы перейти к следующему' : ''}` : `${name(c)}: нет на этой карте`;
    return `<button type="button" class="mck ${has ? 'has' : 'miss'} ${has && hits.includes(state.activeMon) ? 'active' : ''}" ${has ? `data-mck="${c.id}"` : 'aria-disabled="true"'} title="${esc(title)}">
      <span class="mico" style="--c:${c.cat.color}">${monIcon(c.sample)}</span>
      <span class="nm">${esc(name(c))}</span>
      ${hits.length > 1 ? `<span class="cnt">×${hits.length}</span>` : ''}
      <span class="mark" aria-label="${has ? 'есть' : 'нет'}">${icon(has ? 'check' : 'x')}</span>
    </button>`;
  };
  const groups = [...CATS, OTHER]
    .map((cat) => ({ cat, items: shown.filter((r) => r.c.cat.id === cat.id).sort((a, b) => (b.hits.length > 0) - (a.hits.length > 0) || name(a.c).localeCompare(name(b.c), 'ru')) }))
    .filter((g) => g.items.length)
    .map((g) => `
      <div>
        <div class="mon-group-title" style="--c:${g.cat.color}"><i></i>${g.cat.ru} · ${g.items.filter((r) => r.hits.length).length}/${g.items.length}</div>
        <div class="mck-grid">${g.items.map(item).join('')}</div>
      </div>`).join('');
  return `
    <div class="mck-head">
      <div class="mck-score"><b>${have}</b><span>/ ${total}</span></div>
      <div class="mck-meta">
        <span class="k">Монументов Rust на этой карте</span>
        <span class="bar"><i style="width:${(have / total) * 100}%"></i></span>
        <span class="mck-leg"><span><i class="ok"></i>есть ${have}</span><span><i class="no"></i>нет ${total - have}</span></span>
      </div>
    </div>
    <div class="seg mck-filter">${filters}</div>
    <div class="mon-list">${groups || '<p class="muted-p">Таких нет.</p>'}</div>`;
}


function objectsTab(meta) {
  const ents = Object.entries(meta.entities?.types || {}).slice(0, 12);
  const maxE = ents.length ? ents[0][1] : 1;
  const prefabs = Object.entries(meta.prefabs?.groups || {}).slice(0, 12);
  const maxP = prefabs.length ? prefabs[0][1] : 1;
  const row = (name, v, max, heavy, title) => `<div class="stat" title="${esc(title || name)}"><span class="k">${esc(name)}</span><span class="v">${fmt(v)}</span><span class="bar"><i style="width:${(v / max) * 100}%;background:${heavy ? 'var(--brand)' : '#6f6a62'}"></i></span></div>`;
  return `
    ${meta.entities
      ? `<div><p class="label">Сущности сервера · ${fmt(meta.entities.total)}</p><div class="stats">${ents.map(([k, v]) => row(ENTITY_RU[k] || k, v, maxE, HEAVY_ENTITIES.includes(k), k)).join('')}</div></div>`
      : '<p class="muted-p">Карта создана старой версией плагина — пересоздайте её, чтобы увидеть деревья.</p>'}
    <div><p class="label">Префабы в .map · ${fmt(meta.prefabs?.total || 0)}</p><div class="stats">${prefabs.map(([k, v]) => row(k.replace(/^autospawn\//, ''), v, maxP, HEAVY_PREFAB.test(k))).join('')}</div></div>
    <p class="muted-p">Красным отмечено то, что сильнее всего влияет на FPS игроков. Где именно растут деревья — включите тепловую карту в «Слоях».</p>`;
}

async function removeMap(job, msg) {
  try {
    await api(`/api/maps/${encodeURIComponent(job.id)}`, { method: 'DELETE' });
    toast(msg, { kind: 'err', sign: '−1' });
    if (state.lastMapId === job.id) { state.lastMapId = null; savePrefs(); }
    const maps = await api('/api/maps');
    if (state.page === 'map' && state.mapId === job.id) go('#/maps');
    await applyMaps(maps, JSON.stringify(maps));
  } catch (e) { toast(e.message, { kind: 'err', sign: '!' }); }
}
async function retryMap(job) {
  if (!job) return;
  try {
    await api(`/api/maps/${encodeURIComponent(job.id)}/retry`, { method: 'POST' });
    const maps = await api('/api/maps');
    await applyMaps(maps, JSON.stringify(maps));
    toast('Карта в очереди', { kind: 'ok', sign: '+1' });
  } catch (e) { toast(e.message, { kind: 'err', sign: '!' }); }
}

function bindInfo(job, meta) {
  const d = $('#infoBody');
  d.querySelectorAll('[data-tab]').forEach((b) => b.addEventListener('click', () => { state.tab = b.dataset.tab; savePrefs(); renderMapPage(true); }));
  d.querySelector('[data-act=delete]')?.addEventListener('click', async () => {
    const q = job.status === 'Queued';
    if (await confirmDialog(q ? 'Отменить генерацию?' : 'Удалить карту?', `Карта ${mapLabel(job)}${q ? ' будет убрана из очереди.' : ' и все её файлы будут удалены.'}`, q ? 'Отменить' : 'Удалить')) {
      await removeMap(job, q ? 'Генерация отменена' : 'Карта удалена');
    }
  });
  d.querySelector('[data-act=retry]')?.addEventListener('click', () => retryMap(job));
  d.querySelector('[data-act=regen]')?.addEventListener('click', async () => {
    if (await confirmDialog('Создать заново?', 'Текущие файлы карты будут заменены. Это займёт несколько минут.', 'Создать', false)) retryMap(job);
  });
  d.querySelector('[data-act=copycfg]')?.addEventListener('click', () => copy(cfgText(job), 'Конфиг скопирован'));
  d.querySelector('[data-act=link]')?.addEventListener('click', () => copy(location.href, 'Ссылка скопирована'));
  d.querySelector('[data-act=share]')?.addEventListener('click', () => copy(shareUrl(job), 'Ссылка для игроков скопирована'));
  if (!meta) return;
  d.querySelector('#monCheck')?.addEventListener('click', (e) => {
    const fb = e.target.closest('[data-moncheck]');
    if (fb) { state.monCheck = fb.dataset.moncheck; $('#monCheck').innerHTML = monumentChecklist(meta); return; }
    const b = e.target.closest('[data-mck]');
    if (!b) return;
    // Several of a kind (fishing villages, quarries): each click goes to the next one.
    const hits = catalogRows(meta).find((r) => r.c.id === b.dataset.mck)?.hits || [];
    if (!hits.length) return;
    const i = hits.includes(state.activeMon) ? (hits.indexOf(state.activeMon) + 1) % hits.length : 0;
    focusMonument(hits[i]);
  });
}

/* ---------- Map viewer ---------- */
const isMajor = (m) => m.showOnMap && (m.name || '').trim() !== '';
function monName(m) {
  const tr = m.names?.[LANG] || (m.name && state.names[m.name]);
  if (tr) return tr;
  if (m.name && m.name.trim()) return m.name;
  const file = (m.prefab || '').split('/').pop().replace(/\.prefab$/, '');
  return file.replace(/_\d+$/, '').replace(/_/g, ' ');
}

function projection(meta) {
  const { width: W, height: H, mapRes, margin } = meta.image;
  const size = meta.size;
  return {
    W, H, size, mapRes,
    toLatLng: (x, z) => L.latLng(H - (margin + ((size / 2 - z) * mapRes) / size), margin + ((x + size / 2) * mapRes) / size),
    toWorld: (ll) => ({ x: ((ll.lng - margin) * size) / mapRes - size / 2, z: size / 2 - ((H - ll.lat - margin) * size) / mapRes }),
  };
}

const colName = (i) => { const A = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ'; return i < 26 ? A[i] : A[Math.floor(i / 26) - 1] + A[i % 26]; };
// Same grid as the in-game map: ~146.3 m cells fitted to the world size, letters left→right, numbers top→bottom.
function gridSpec(size) { const n = Math.max(1, Math.floor(size / 146.3)); return { n, cell: size / n }; }
function cellOf(x, z, size, n, cell) {
  const col = Math.floor((x + size / 2) / cell);
  const row = Math.floor((size / 2 - z) / cell);
  return col >= 0 && row >= 0 && col < n && row < n ? { col, row } : null;
}
function cellName(x, z, size, n, cell) { const c = cellOf(x, z, size, n, cell); return c ? colName(c.col) + c.row : '—'; }

const GridLayer = L.Layer.extend({
  initialize(proj) { this.proj = proj; this.hover = null; },
  onAdd(map) {
    this._map = map;
    this._canvas = L.DomUtil.create('canvas', 'leaflet-zoom-hide');
    this._canvas.style.pointerEvents = 'none';
    map.getPane('gridPane').appendChild(this._canvas);
    map.on('move zoomend resize viewreset', this._redraw, this);
    map.on('zoomanim', this._animDraw, this);
    this._draw();
  },
  onRemove(map) { map.off('move zoomend resize viewreset', this._redraw, this); map.off('zoomanim', this._animDraw, this); this._canvas.remove(); },
  _redraw() { this._anim = null; this._draw(); },
  // Mid-zoom (smooth zoom) the grid is drawn for the animated view, not the map's stale one.
  _animDraw(e) { this._anim = { center: e.center, zoom: e.zoom }; this._draw(); },
  setHover(c) {
    const same = (!c && !this.hover) || (c && this.hover && c.col === this.hover.col && c.row === this.hover.row);
    if (same) return;
    this.hover = c;
    if (this._map) this._draw();
  },
  _draw() {
    const map = this._map, c = this._canvas, sz = map.getSize(), dpr = window.devicePixelRatio || 1;
    c.width = sz.x * dpr; c.height = sz.y * dpr; c.style.width = sz.x + 'px'; c.style.height = sz.y + 'px';
    L.DomUtil.setPosition(c, map.containerPointToLayerPoint([0, 0]));
    const ctx = c.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    const { size, toLatLng } = this.proj;
    const { n, cell } = gridSpec(size);
    const h = size / 2;
    const anim = this._anim, pane = map._getMapPanePos();
    const pt = anim
      ? (x, z) => map._latLngToNewLayerPoint(toLatLng(x, z), anim.zoom, anim.center).add(pane)
      : (x, z) => map.latLngToContainerPoint(toLatLng(x, z));
    if (this.hover) {
      const a = pt(-h + this.hover.col * cell, h - this.hover.row * cell);
      const b = pt(-h + (this.hover.col + 1) * cell, h - (this.hover.row + 1) * cell);
      ctx.fillStyle = 'rgba(216, 178, 60, 0.18)';
      ctx.fillRect(a.x, a.y, b.x - a.x, b.y - a.y);
      ctx.strokeStyle = 'rgba(216, 178, 60, 0.95)';
      ctx.lineWidth = 2;
      ctx.strokeRect(a.x, a.y, b.x - a.x, b.y - a.y);
    }
    ctx.strokeStyle = 'rgba(0, 0, 0, 0.3)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let i = 0; i <= n; i++) {
      const x = -h + i * cell, z = h - i * cell;
      const a = pt(x, h), b = pt(x, -h), c1 = pt(-h, z), d = pt(h, z);
      ctx.moveTo(Math.round(a.x) + 0.5, a.y); ctx.lineTo(Math.round(b.x) + 0.5, b.y);
      ctx.moveTo(c1.x, Math.round(c1.y) + 0.5); ctx.lineTo(d.x, Math.round(d.y) + 0.5);
    }
    ctx.stroke();
    const cellPx = pt(cell - h, h).x - pt(-h, h).x;
    if (cellPx < 34) return;
    ctx.font = `700 ${Math.round(Math.max(10, Math.min(14, cellPx / 5.5)))}px "Roboto Condensed", "Arial Narrow", sans-serif`;
    ctx.textBaseline = 'top';
    ctx.lineWidth = 3;
    ctx.strokeStyle = 'rgba(0,0,0,0.6)';
    ctx.fillStyle = 'rgba(255,255,255,0.8)';
    for (let col = 0; col < n; col++) for (let row = 0; row < n; row++) {
      const p = pt(-h + col * cell, h - row * cell);
      if (p.x < -cellPx || p.y < -cellPx || p.x > sz.x || p.y > sz.y) continue;
      const label = colName(col) + row;
      ctx.strokeText(label, p.x + 3, p.y + 3);
      ctx.fillText(label, p.x + 3, p.y + 3);
    }
  },
});

function fitView(animate = false) {
  if (!leaflet || !L_.bounds) return;
  leaflet.fitBounds(L_.bounds, { paddingTopLeft: [16, 50], paddingBottomRight: [16, 16], animate });
}

function destroyViewer() {
  if (leaflet) { leaflet.remove(); leaflet = null; }
  $('#map').closest('.map-frame').style.background = '';
  state.viewerFor = null;
  L_.pins.clear();
  L_.cats = {};
  L_.overlays = {};
  L_.heat = null;
  ['#chips', '#mapCtrl', '#coords', '#mapLoading', '#scale', '#heatLegend', '#layersPop'].forEach((s) => { $(s).hidden = true; });
  $('#layersBtn').setAttribute('aria-expanded', 'false');
}

function openViewer(job, meta) {
  destroyViewer();
  state.viewerFor = job.id + job.finishedAt;
  $('#chips').hidden = false;
  $('#mapCtrl').hidden = false;
  $('#scale').hidden = false;

  // Around the picture: the ocean colour the renderer used for this map, so the map seems to go on forever.
  const sea = /^#[0-9a-f]{6}$/i.test(meta.image?.background || '') ? meta.image.background : '#0b3b4a';
  $('#map').closest('.map-frame').style.background = sea;

  const proj = (L_.proj = projection(meta));
  // Wheel and +/− zoom is our own smooth one (SmoothZoom below); double click keeps Leaflet's animation.
  leaflet = L.map('map', { crs: L.CRS.Simple, minZoom: -5, maxZoom: 3, zoomSnap: 0, zoomDelta: 0.5, scrollWheelZoom: false, smoothZoom: true, attributionControl: false, zoomControl: false });
  leaflet.createPane('heatPane').style.zIndex = 420;
  leaflet.createPane('pathPane').style.zIndex = 430;
  // Lines are drawn a whole screen beyond each edge, so zooming out does not show them cut off before the redraw.
  L_.pathRenderer = L.svg({ pane: 'pathPane', padding: 1 });
  leaflet.createPane('gridPane').style.zIndex = 450;
  L_.bounds = L.latLngBounds([[0, 0], [proj.H, proj.W]]);

  $('#mapLoading').hidden = false;
  const overlay = L.imageOverlay(fileUrl(job, 'map.jpg'), L_.bounds).addTo(leaflet);
  overlay.once('load', () => { $('#mapLoading').hidden = true; });
  overlay.once('error', () => { $('#mapLoading').hidden = true; toast('Картинка не загрузилась', { kind: 'err', sign: '!' }); });

  // Max bounds first: set after fitting, Leaflet may re-centre the view.
  leaflet.setMaxBounds(L_.bounds.pad(0.8));
  fitView(false);
  state.fitZoom = leaflet.getZoom();
  leaflet.setMinZoom(state.fitZoom - 1);

  L_.grid = new GridLayer(proj);
  [...CATS, OTHER, { id: 'minor' }].forEach((c) => { L_.cats[c.id] = L.layerGroup(); });
  (meta.monuments || []).forEach((m, idx) => {
    const major = isMajor(m);
    const cat = catOf(m);
    const marker = L.marker(proj.toLatLng(m.x, m.z), {
      icon: L.divIcon({ className: '', html: major
        ? `<div class="pin" style="--c:${cat.color}"><b class="ico">${monIcon(m)}</b><span>${esc(monName(m))}</span></div>`
        : `<div class="pin minor" style="--c:${cat.color}"><i></i><span>${esc(monName(m))}</span></div>`, iconSize: [0, 0] }),
      keyboard: false,
      riseOnHover: true,
    });
    marker.on('click', () => focusMonument(idx, false));
    marker.addTo(major ? L_.cats[cat.id] : L_.cats.minor);
    L_.pins.set(idx, marker);
  });
  applyLayers();
  renderLayersPop(meta);

  const { n, cell } = gridSpec(meta.size);
  leaflet.on('mousemove', (e) => {
    if (leaflet.smoothZoom?.active()) return;   // mid-zoom the map's own view is stale
    const w = proj.toWorld(e.latlng);
    const c = cellOf(w.x, w.z, meta.size, n, cell);
    L_.grid.setHover(state.layers.grid ? c : null);
    const el = $('#coords');
    el.hidden = !c;
    if (c) el.innerHTML = `<b>${colName(c.col)}${c.row}</b>${Math.round(w.x)}, ${Math.round(w.z)}`;
  });
  leaflet.getContainer().addEventListener('mouseleave', () => { L_.grid.setHover(null); $('#coords').hidden = true; });
  leaflet.on('zoomend', () => { updateLabels(); updateScale(); styleCargo(); });
  leaflet.on('move', () => updateScale());
  leaflet.on('zoomanim', (e) => updateScale(e.zoom));
  updateLabels();
  updateScale();

  // Optional data from newer plugin versions: roads/rails/rivers/powerlines and heat grids.
  loadExtra(job, 'paths.json').then((paths) => { if (state.viewerFor === job.id + job.finishedAt) { buildOverlays(paths); renderLayersPop(meta); } });
  loadExtra(job, 'heat.json').then((heat) => { if (state.viewerFor === job.id + job.finishedAt) { L_.heatData = heat; applyHeat(); renderLayersPop(meta); } });
}

// Smooth zoom for the wheel and the +/− buttons, the way RustMaps does it. The latlng under the cursor is pinned
// (each frame the centre is computed from it, so nothing drifts), the zoom eases toward the goal, and while it moves
// the layers only get CSS transforms through 'zoomanim' — Leaflet's own zoom animation, just driven every frame —
// so the big map picture is never re-laid out mid-zoom. The real view is set once, when the zoom settles.
L.Map.SmoothZoom = L.Handler.extend({
  addHooks() {
    const map = this._map, self = this;
    this._frameBound = (t) => this._frame(t);
    // While animating, pixel origins are not rounded: rounding makes the picture wobble by half a pixel per frame.
    this._origin = map._getNewPixelOrigin;
    map._getNewPixelOrigin = function (center, zoom) {
      if (!self.active()) return self._origin.call(this, center, zoom);
      return this.project(center, zoom)._subtract(this.getSize()._divideBy(2))._add(this._getMapPanePos());
    };
    L.DomEvent.on(map._container, 'wheel', this._onWheel, this);
    L.DomEvent.on(map._container, 'mousemove', this._onMouseMove, this);
    L.DomEvent.on(map._container, 'mousedown touchstart', this.finish, this);
    map.on('zoomstart', this._onOtherZoom, this);
  },
  removeHooks() {
    const map = this._map;
    this.finish();
    map._getNewPixelOrigin = this._origin;
    L.DomEvent.off(map._container, 'wheel', this._onWheel, this);
    L.DomEvent.off(map._container, 'mousemove', this._onMouseMove, this);
    L.DomEvent.off(map._container, 'mousedown touchstart', this.finish, this);
    map.off('zoomstart', this._onOtherZoom, this);
  },
  active() { return this._zoom !== undefined; },
  // What is on screen right now: the animated view, or the map's own one.
  _view() { return this.active() ? { center: this._center, zoom: this._zoom } : { center: this._map.getCenter(), zoom: this._map.getZoom() }; },
  _latLngAt(point, v) {
    const map = this._map;
    return map.unproject(map.project(v.center, v.zoom).add(point.subtract(map.getSize().divideBy(2))), v.zoom);
  },
  _onWheel(e) {
    L.DomEvent.stop(e);
    const map = this._map;
    if (!map._loaded) return;
    const sign = -Math.sign(e.deltaY);
    let step;
    if (e.deltaMode === 1) step = sign * 0.5 * Math.max(1, Math.round(Math.abs(e.deltaY) / 3));       // lines
    else if (e.deltaMode === 2) step = sign;                                                         // pages
    else if (Math.abs(e.deltaY) >= 50) step = sign * 0.5 * Math.max(1, Math.round(Math.abs(e.deltaY) / 100)); // mouse notch
    else step = -e.deltaY / 150;                                                                     // trackpad
    this.zoomTo((this.active() ? this._goal : map.getZoom()) + step, map.mouseEventToContainerPoint(e));
  },
  zoomBy(delta, point) { this.zoomTo((this.active() ? this._goal : this._map.getZoom()) + delta, point); },
  zoomTo(goal, point) {
    const map = this._map;
    point = point || map.getSize().divideBy(2);
    goal = clamp(goal, map.getMinZoom(), map.getMaxZoom());
    const v = this._view();
    if (!this.active()) {
      if (Math.abs(goal - v.zoom) < 1e-4) return;
      map._stop();
      this._own = true;
      map._moveStart(true, false);   // zoomstart + movestart
      this._own = false;
      this._center = v.center; this._zoom = v.zoom;
      this._t = performance.now();
      this._raf = requestAnimationFrame(this._frameBound);
    }
    this._goal = goal;
    this._point = point;
    this._anchor = this._latLngAt(point, v);
  },
  // Moving the mouse mid-zoom re-pins the zoom to the new cursor spot.
  _onMouseMove(e) {
    if (!this.active()) return;
    const p = this._map.mouseEventToContainerPoint(e);
    this._anchor = this._latLngAt(p, this._view());
    this._point = p;
  },
  _centerFor(z) {
    const map = this._map;
    let c = map.unproject(map.project(this._anchor, z).subtract(this._point.subtract(map.getSize().divideBy(2))), z);
    // Keep inside the pan limits on every frame, so nothing jumps back after the zoom.
    if (map.options.maxBounds) c = map._limitCenter(c, z, map.options.maxBounds);
    return c;
  },
  // A centre whose pixel origin is whole: the final real view then matches the last animated frame exactly.
  _snap(center, z) {
    const map = this._map, half = map.getSize().divideBy(2), pane = map._getMapPanePos();
    const o = map.project(center, z).subtract(half).add(pane).round();
    return map.unproject(o.add(half).subtract(pane), z);
  },
  _frame(now) {
    const dt = Math.min(64, now - this._t);
    this._t = now;
    let z = this._zoom + (this._goal - this._zoom) * (1 - Math.exp(-dt / 90));
    const done = Math.abs(this._goal - z) < 0.002;
    if (done) z = this._goal;
    let center = this._centerFor(z);
    if (done) center = this._snap(center, z);
    this._zoom = z; this._center = center;
    this._map.fire('zoomanim', { center, zoom: z, noUpdate: true });
    if (done) this._commit();
    else this._raf = requestAnimationFrame(this._frameBound);
  },
  _commit() {
    cancelAnimationFrame(this._raf);
    const map = this._map, center = this._center, zoom = this._zoom;
    this._zoom = this._center = this._goal = undefined;
    map._move(center, zoom);         // zoom + move: layers drop their transforms and sit at the real view
    map._moveEnd(true);              // zoomend + moveend: SVG paths and the grid redraw once
  },
  // A click or drag mid-zoom stops it where it is.
  finish() { if (this.active()) { this._center = this._snap(this._center, this._zoom); this._commit(); } },
  // Someone else (fly-to, double click) started a zoom: let theirs win.
  _onOtherZoom() {
    if (this._own || !this.active()) return;
    cancelAnimationFrame(this._raf);
    this._zoom = this._center = this._goal = undefined;
  },
});
L.Map.addInitHook('addHandler', 'smoothZoom', L.Map.SmoothZoom);

// Screen pixels per world metre at a zoom (CRS.Simple: 2^zoom pixels per image pixel).
function pxPerMetre(z = leaflet.getZoom()) { return leaflet.options.crs.scale(z) * L_.proj.mapRes / L_.proj.size; }

// The cargo loop drawn like RustMaps draws it (and the game): the loop is resampled every 8 m and smoothed, then cut
// into 36 m dashes every ~70 m. The dashes are real geometry, so they stay put on the map while zooming; the line is
// a faint 10.5 m wide band.
const CARGO_DASH = 36, CARGO_PERIOD = 70;
const flatToPts = (pts) => { const p = []; for (let i = 0; i + 1 < pts.length; i += 2) p.push([pts[i], pts[i + 1]]); return p; };

// Points every ~8 m along a polyline (closed: back to the start too), then two passes of a 17-point moving average.
function smoothCargo(p, closed) {
  let r = [];
  const segs = closed ? p.length : p.length - 1;
  for (let i = 0; i < segs; i++) {
    const a = p[i], b = p[(i + 1) % p.length];
    const n = Math.max(1, Math.round(Math.hypot(b[0] - a[0], b[1] - a[1]) / 8));
    for (let k = 0; k < n; k++) r.push([a[0] + ((b[0] - a[0]) * k) / n, a[1] + ((b[1] - a[1]) * k) / n]);
  }
  if (!closed) r.push(p.at(-1));
  for (let pass = 0; pass < 2; pass++) {
    const n = r.length, s = new Array(n);
    for (let i = 0; i < n; i++) {
      if (!closed && (i === 0 || i === n - 1)) { s[i] = r[i]; continue; }   // open paths keep their ends
      let x = 0, z = 0;
      for (let k = -8; k <= 8; k++) { const q = r[closed ? (i + k + n) % n : clamp(i + k, 0, n - 1)]; x += q[0]; z += q[1]; }
      s[i] = [x / 17, z / 17];
    }
    r = s;
  }
  return r;
}

// Cut a smoothed polyline into dashes. A loop gets whole periods all round; an open path (a harbour approach) gets a
// dash at each end, so it meets the loop and the dock cleanly.
function cutDashes(r, closed) {
  const n = r.length, segs = closed ? n : n - 1, acc = [0];
  for (let i = 0; i < segs; i++) { const a = r[i], b = r[(i + 1) % n]; acc.push(acc[i] + Math.hypot(b[0] - a[0], b[1] - a[1])); }
  const total = acc[segs];
  if (!(total >= CARGO_DASH)) return [];
  let count, step, dash;
  if (closed) { count = Math.max(1, Math.round(total / CARGO_PERIOD)); step = total / count; dash = (CARGO_DASH / CARGO_PERIOD) * step; }
  else { count = Math.max(2, Math.round((total - CARGO_DASH) / CARGO_PERIOD) + 1); step = (total - CARGO_DASH) / (count - 1); dash = CARGO_DASH; }
  const ll = (q) => L_.proj.toLatLng(q[0], q[1]);
  const at = (d, j) => {
    const a = r[j % n], b = r[(j + 1) % n], seg = acc[j + 1] - acc[j], t = seg ? (d - acc[j]) / seg : 0;
    return ll([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t]);
  };
  const out = [];
  let j = 0;
  for (let i = 0; i < count; i++) {
    const s = i * step, e = Math.min(total, s + dash);
    while (j < segs - 1 && acc[j + 1] < s) j++;
    let k = j;
    const line = [at(s, k)];
    while (k < segs - 1 && acc[k + 1] < e) { k++; line.push(ll(r[k])); }
    line.push(at(e, k));
    out.push(line);
  }
  return out;
}

// The point on a closed polyline nearest to p.
function nearestOnLoop(p, loop) {
  let best = p, bd = Infinity;
  for (let i = 0; i < loop.length; i++) {
    const a = loop[i], b = loop[(i + 1) % loop.length], dx = b[0] - a[0], dz = b[1] - a[1], l = dx * dx + dz * dz;
    const t = l ? clamp(((p[0] - a[0]) * dx + (p[1] - a[1]) * dz) / l, 0, 1) : 0;
    const q = [a[0] + dx * t, a[1] + dz * t], d = (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2;
    if (d < bd) { bd = d; best = q; }
  }
  return best;
}

// The loop plus the ways into harbours, as dashes. A harbour path starts at the sea end: that end is moved onto the
// smoothed loop, so the approach branches off the loop like in the game.
function cargoDashes(loopPts, harbors) {
  const p = flatToPts(loopPts);
  if (p.length > 2 && p[0][0] === p.at(-1)[0] && p[0][1] === p.at(-1)[1]) p.pop();
  if (p.length < 3) return [];
  const loop = smoothCargo(p, true);
  const out = cutDashes(loop, true);
  for (const h of harbors || []) {
    const hp = flatToPts(h.pts || []);
    if (hp.length < 2) continue;
    hp[0] = nearestOnLoop(hp[0], loop);
    out.push(...cutDashes(smoothCargo(hp, false), false));
  }
  return out;
}

// Like RustMaps: the band is 10.5 m wide on the ground (at least 0.75 px), set when a zoom ends.
function styleCargo() {
  if (!leaflet || !L_.cargoLine || !L_.proj) return;
  L_.cargoLine.setStyle({ weight: Math.max(0.75, 10.5 * pxPerMetre()) });
}

function buildOverlays(paths) {
  if (!paths || !leaflet) return;
  L_.cargoLine = null;
  const renderer = L_.pathRenderer;
  for (const o of OVERLAYS) {
    const group = L.layerGroup();
    for (const p of paths[o.id] || []) {
      const pts = p.pts;
      if (o.id === 'cargo') {
        const dashes = cargoDashes(pts, paths.cargoHarbors);
        if (dashes.length) L_.cargoLine = L.polyline(dashes, { pane: 'pathPane', renderer, color: o.color, interactive: false, ...o.style }).addTo(group);
        continue;
      }
      const ll = [];
      for (let i = 0; i + 1 < pts.length; i += 2) ll.push(L_.proj.toLatLng(pts[i], pts[i + 1]));
      if (o.id === 'rails') L.polyline(ll, { pane: 'pathPane', renderer, color: '#e8e2d6', weight: 5, opacity: 0.55, interactive: false }).addTo(group);
      L.polyline(ll, { pane: 'pathPane', renderer, color: o.color, interactive: false, ...o.style }).addTo(group);
    }
    L_.overlays[o.id] = group;
    (L_.overlayCounts ||= {})[o.id] = o.id === 'cargo'
      ? (paths.cargo?.[0]?.km ? `${fmt1(paths.cargo[0].km)} км` : 0)
      : (paths[o.id] || []).length;
  }
  styleCargo();
  applyLayers();
}

// Heatmap: N×N counts → coloured canvas stretched over the world square (bilinear-smoothed by the browser).
function heatImage(grid, n) {
  const sorted = [...grid].filter((v) => v > 0).sort((a, b) => a - b);
  const cap = sorted.length ? sorted[Math.floor(sorted.length * 0.97)] || sorted[sorted.length - 1] : 1;
  const c = document.createElement('canvas');
  c.width = n; c.height = n;
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(n, n);
  for (let i = 0; i < grid.length; i++) {
    const t = Math.min(1, grid[i] / cap);
    if (t <= 0) continue;
    // transparent → yellow → orange → red
    const r = 255, g = Math.round(230 - 190 * t), b = Math.round(60 * (1 - t));
    img.data.set([r, g, b, Math.round(40 + 190 * Math.sqrt(t))], i * 4);
  }
  ctx.putImageData(img, 0, 0);
  return { url: c.toDataURL(), cap };
}

function applyHeat() {
  if (!leaflet) return;
  if (L_.heat) { L_.heat.remove(); L_.heat = null; }
  const id = state.layers.heat;
  const data = L_.heatData;
  const legend = $('#heatLegend');
  if (!id || !data || !data[id]) { legend.hidden = true; return; }
  const { url, cap } = heatImage(data[id], data.n);
  const h = L_.proj.size / 2;
  const bounds = L.latLngBounds(L_.proj.toLatLng(-h, -h), L_.proj.toLatLng(h, h));
  L_.heat = L.imageOverlay(url, bounds, { pane: 'heatPane', opacity: 0.75, interactive: false, className: 'heat-img' }).addTo(leaflet);
  const cellM = Math.round(L_.proj.size / data.n);
  legend.hidden = false;
  legend.innerHTML = `<span>${HEATS.find((x) => x.id === id).ru} · клетка ${cellM} м</span><span class="ramp" style="background:linear-gradient(90deg,rgba(255,230,60,.25),#ffb43a,#ff3c20)"></span><span class="ends"><span>мало</span><span>${cap}+ шт</span></span>`;
}

function updateLabels() {
  if (!leaflet) return;
  // Only the "Подписи" toggle shows all labels; zooming in never turns them on (hover/click still shows one).
  leaflet.getContainer().classList.toggle('labels-on', !!state.layers.labels);
}

// Scale bar: a round distance that fits in ~120 px at the current zoom.
function updateScale(z) {
  if (!leaflet || !L_.proj) return;
  const pxPerM = pxPerMetre(z ?? leaflet.getZoom());
  const nice = [25, 50, 100, 250, 500, 1000, 2000].reverse().find((m) => m * pxPerM <= 130) || 25;
  $('#scale i').style.width = `${Math.max(20, nice * pxPerM)}px`;
  $('#scale span').textContent = nice >= 1000 ? `${nice / 1000} км` : `${nice} м`;
}

function applyLayers() {
  $$('#chips .tg[data-layer]').forEach((b) => b.setAttribute('aria-pressed', String(!!state.layers[b.dataset.layer])));
  if (!leaflet) return;
  const set = (layer, on) => { if (layer) on ? layer.addTo(leaflet) : layer.remove(); };
  set(L_.grid, state.layers.grid);
  for (const [id, layer] of Object.entries(L_.cats)) set(layer, state.layers.cats[id] !== false && (id !== 'minor' || state.layers.cats.minor));
  for (const [id, layer] of Object.entries(L_.overlays)) set(layer, !!state.layers.overlays[id]);
  updateLabels();
}
function setCat(id, on) { state.layers.cats[id] = on; savePrefs(); applyLayers(); const m = currentMap(); const meta = m && state.meta[m.id + m.finishedAt]; if (meta) renderLayersPop(meta); }

function renderLayersPop(meta) {
  const mons = meta.monuments || [];
  const count = (id) => id === 'minor' ? mons.filter((m) => !isMajor(m)).length : mons.filter((m) => isMajor(m) && catOf(m).id === id).length;
  const toggle = (attrs, on, sw, label, n, radio = false) => `<button type="button" class="ltoggle ${on ? 'on' : ''} ${radio ? 'radio' : ''}" ${attrs}><span class="box">${icon('check')}</span>${sw}${esc(label)}${n !== '' ? `<span class="n">${n}</span>` : ''}</button>`;
  const cats = [...CATS, OTHER].filter((c) => count(c.id)).map((c) => toggle(`data-cat="${c.id}"`, state.layers.cats[c.id] !== false, `<span class="sw dia" style="--c:${c.color}"></span>`, c.ru, count(c.id)))
    .concat(toggle('data-cat="minor"', !!state.layers.cats.minor, '<span class="sw dia" style="--c:#c9ccd1;width:8px;height:8px"></span>', 'Мелкие объекты', count('minor'))).join('');
  const hasPaths = Object.keys(L_.overlays).length > 0;
  const overlays = hasPaths ? OVERLAYS.map((o) => toggle(`data-ov="${o.id}"`, !!state.layers.overlays[o.id], `<span class="sw line" style="--c:${o.color}"></span>`, o.ru, L_.overlayCounts?.[o.id] ? L_.overlayCounts[o.id] : 'нет')).join('') : '<p class="muted-p">Нет данных — пересоздайте карту.</p>';
  const heats = L_.heatData ? [toggle('data-heat=""', !state.layers.heat, '', 'Выключена', '', true)].concat(HEATS.map((hm) => toggle(`data-heat="${hm.id}"`, state.layers.heat === hm.id, '', hm.ru, hm.hint ? '' : '', true))).join('') : '<p class="muted-p">Нет данных — пересоздайте карту.</p>';
  $('#layersPop').innerHTML = `
    <div class="lgroup"><p class="label">Монументы</p>${cats}</div>
    <div class="lgroup"><p class="label">Наложения</p>${overlays}</div>
    <div class="lgroup"><p class="label">Тепловая карта</p>${heats}</div>
    <div class="lgroup"><p class="label">Обводка монументов</p><div class="zone-legend">
      <div><i class="pvp"></i>PvP-зона</div><div><i class="safe"></i>Безопасная зона (город)</div><div><i class="mixed"></i>PvP + безопасная часть</div>
    </div></div>`;
}

$('#layersPop').addEventListener('click', (e) => {
  const b = e.target.closest('.ltoggle');
  if (!b) return;
  if (b.dataset.cat) setCat(b.dataset.cat, !(state.layers.cats[b.dataset.cat] !== false && (b.dataset.cat !== 'minor' || state.layers.cats.minor)));
  else if (b.dataset.ov) { state.layers.overlays[b.dataset.ov] = !state.layers.overlays[b.dataset.ov]; savePrefs(); applyLayers(); }
  else if ('heat' in b.dataset) { state.layers.heat = b.dataset.heat || null; savePrefs(); applyHeat(); }
  const m = currentMap();
  const meta = m && state.meta[m.id + m.finishedAt];
  if (meta) renderLayersPop(meta);
});
$('#layersBtn').addEventListener('click', () => {
  const pop = $('#layersPop');
  pop.hidden = !pop.hidden;
  $('#layersBtn').setAttribute('aria-expanded', String(!pop.hidden));
});
$('#chips').addEventListener('click', (e) => {
  const b = e.target.closest('.tg[data-layer]');
  if (!b) return;
  state.layers[b.dataset.layer] = !state.layers[b.dataset.layer];
  savePrefs();
  applyLayers();
});
$('#mapCtrl').addEventListener('click', (e) => {
  const b = e.target.closest('[data-z]');
  if (!b || !leaflet) return;
  if (b.dataset.z === 'in') leaflet.smoothZoom.zoomBy(1);
  else if (b.dataset.z === 'out') leaflet.smoothZoom.zoomBy(-1);
  else { leaflet.smoothZoom.finish(); fitView(true); }
});

function focusMonument(idx, fly = true) {
  const marker = L_.pins.get(idx);
  if (!marker || !leaflet) return;
  const job = currentMap();
  const m = state.meta[(job?.id || '') + (job?.finishedAt || '')]?.monuments?.[idx];
  if (m && !isMajor(m) && !state.layers.cats.minor) setCat('minor', true);
  if (m && isMajor(m) && state.layers.cats[catOf(m).id] === false) setCat(catOf(m).id, true);
  L_.pins.forEach((mk) => mk.getElement()?.querySelector('.pin')?.classList.remove('active'));
  state.activeMon = idx;
  marker.getElement()?.querySelector('.pin')?.classList.add('active');
  marker.setZIndexOffset(10000);
  if (fly) leaflet.smoothZoom.finish();
  if (fly) leaflet.flyTo(marker.getLatLng(), Math.max(leaflet.getZoom(), state.fitZoom + 2), { duration: 0.6 });
  // The same kind lights up in the checklist (also when the pin itself was clicked on the map).
  const meta = state.meta[(job?.id || '') + (job?.finishedAt || '')];
  if (meta && $('#monCheck')) {
    const id = catalogRows(meta).find((r) => r.hits.includes(idx))?.c.id;
    $$('#monCheck .mck').forEach((b) => b.classList.toggle('active', !!id && b.dataset.mck === id));
  }
}

/* ---------- Notifications, dialog, clipboard ---------- */
function toast(msg, { kind = 'info', sign, onAction, timeout = 4500 } = {}) {
  const box = $('#toasts');
  while (box.children.length >= 4) box.firstElementChild.remove();
  const el = document.createElement('div');
  el.className = `toast ${kind}`;
  const s = sign ?? (kind === 'ok' ? '+' : kind === 'err' ? '!' : '•');
  el.innerHTML = `<span class="sign">${esc(s)}</span><span class="msg">${esc(msg)}</span><span class="ic">${icon(kind === 'ok' ? 'check' : kind === 'err' ? 'x' : 'list')}</span>`;
  if (onAction) { el.dataset.action = '1'; el.title = 'Открыть'; }
  const close = () => { el.classList.add('out'); setTimeout(() => el.remove(), 250); };
  el.addEventListener('click', () => { onAction?.(); close(); });
  box.appendChild(el);
  setTimeout(close, timeout);
}

function confirmDialog(title, text, okLabel = 'Удалить', danger = true) {
  return new Promise((resolve) => {
    const d = $('#confirm');
    $('#confirmTitle').textContent = title;
    $('#confirmText').textContent = text;
    const ok = $('#confirmOk');
    ok.textContent = okLabel;
    ok.className = `btn ${danger ? 'red' : 'green'}`;
    d.returnValue = '';
    d.addEventListener('close', () => resolve(d.returnValue === 'ok'), { once: true });
    d.showModal();
    ok.focus();
  });
}

async function copy(text, done) {
  try { await navigator.clipboard.writeText(text); toast(done, { kind: 'ok', sign: '✓', timeout: 2500 }); }
  catch { toast('Не удалось скопировать', { kind: 'err', sign: '!' }); }
}

/* ---------- Timers ---------- */
setInterval(() => {
  const running = state.maps.find((m) => m.status === 'Running');
  if (!running || !running.startedAt) return;
  const left = remaining(running);
  $$(`[data-eta="${CSS.escape(running.id)}"]`).forEach((el) => { el.textContent = fmtDur(Math.max(0, left)); });
  const el = $('[data-elapsed]');
  if (el) el.textContent = fmtDur((Date.now() - new Date(running.startedAt)) / 1000);
  const l = $('[data-left]');
  if (l) l.textContent = left > 5 ? `≈ ${fmtDur(left)}` : 'почти';
}, 1000);

/* ---------- Keyboard ---------- */
document.addEventListener('keydown', (e) => {
  const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName);
  if (e.key === '/' && !typing && state.page === 'maps') { e.preventDefault(); $('#q').focus(); }
  else if (e.key === 'Escape') { if (typing) document.activeElement.blur(); else if (!$('#layersPop').hidden) $('#layersBtn').click(); }
  else if (!typing && state.page === 'map' && (e.key === 'f' || e.key === 'а')) fitView(true);
});

/* ---------- Boot ---------- */
hydrateIcons();
syncSizeUi();
$$('#fSort button').forEach((b) => b.classList.toggle('on', b.dataset.v === state.sort));
$$('#fView button').forEach((b) => b.classList.toggle('on', b.dataset.v === state.view));

// Keep the map fitted when its panel changes size; keep the user's zoom if they zoomed in.
let resizeTimer = 0;
new ResizeObserver(() => {
  clearTimeout(resizeTimer);
  resizeTimer = setTimeout(() => {
    if (!leaflet) return;
    const wasFitted = Math.abs(leaflet.getZoom() - state.fitZoom) < 0.01;
    leaflet.invalidateSize();
    if (wasFitted) {
      leaflet.setMinZoom(-5);
      fitView(false);
      state.fitZoom = leaflet.getZoom();
      leaflet.setMinZoom(state.fitZoom - 1);
    }
    updateLabels();
    updateScale();
  }, 120);
}).observe($('.map-frame'));

$('#logoutBtn').addEventListener('click', async () => {
  try { await api('/auth/logout', { method: 'POST' }); } catch { /* the cookie is gone either way */ }
  location.href = '/';
});

function showOnly(pageId) {
  $$('.page').forEach((p) => { p.hidden = p.id !== pageId; });
  document.body.classList.remove('booting');
}

function showLocked(title, text) {
  state.mode = 'locked';
  $('#lockedTitle').textContent = title;
  $('#lockedText').textContent = text;
  document.title = 'FlameMaps';
  showOnly('page-locked');
}

// Three ways into the page:
//   /m/{publicId}  — a player with a shared link: read-only map, nothing else
//   admin session  — the full tool (catalogue, generation, management)
//   anyone else    — a neutral "open the link from your admin" screen, no hint of a login
async function boot() {
  const shared = location.pathname.match(/^\/m\/([A-Za-z0-9]{6,32})\/?$/);
  if (shared) {
    state.mode = 'viewer';
    document.body.classList.add('viewer');
    try {
      const job = await api(`/api/public/${shared[1]}`);
      state.maps = [job];
      state.page = 'map';
      state.mapId = job.id;
      await loadNames();
      document.title = `Карта ${job.size} · FlameMaps`;
      $('#viewerTitle').innerHTML = `<b>Карта сервера</b><span>${job.size} м · ${esc(job.summary ? `${fmt1(job.summary.landKm2)} км² суши` : '')}</span>`;
      showOnly('page-map');
      renderMapPage(true);
    } catch {
      document.body.classList.remove('viewer');
      showLocked('Карта не найдена', 'Ссылка устарела или карта была удалена. Попросите у администратора новую.');
    }
    return;
  }

  let me = { admin: false };
  try { me = await api('/api/me'); } catch { /* treat as guest */ }
  if (!me.admin) {
    showLocked('Карты сервера', 'Карта открывается по ссылке от администратора сервера.');
    return;
  }

  state.mode = 'admin';
  document.body.classList.add('admin');
  document.body.classList.remove('booting');
  loadGenMonuments();
  loadUserPresets();
  loadCustomMonuments();
  try {
    const maps = await api('/api/maps');
    state.maps = maps;
    state.sig = JSON.stringify(maps);
    state.statusPrev = Object.fromEntries(maps.map((m) => [m.id, m.status]));
    await loadNames();
  } catch { /* refresh() reports it */ }
  applyRoute();
  refresh();
}
boot();
