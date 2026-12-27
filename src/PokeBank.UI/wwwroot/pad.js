// Controle: direcional ou alavanca esquerda move, A escolhe, B volta, L e R trocam de tela, alavanca direita rola.
const A = 0, B = 1, L = 4, R = 5, DIRS = { 12: [0, -1], 13: [0, 1], 14: [-1, 0], 15: [1, 0] };
const FIELDS = 'button, a[href], input, select, textarea, summary, label.button';
const TYPES = ['checkbox', 'radio', 'button', 'submit', 'file'];

const usable = el => {
  if (el.disabled || el.classList.contains('hidden') || el.closest('.brand')) return false;
  const r = el.getBoundingClientRect();
  return r.width > 1 && r.height > 1 && getComputedStyle(el).visibility !== 'hidden';
};
// Uma janela ou o painel de um Pokémon prende o foco; B devolve à tela.
const area = () => { const veils = document.querySelectorAll('.veil'); return veils.length ? veils[veils.length - 1].nextElementSibling : document.querySelector('button.close')?.parentElement.closest('aside, section, .panel') ?? document.body; };
const mid = r => [r.left + r.width / 2, r.top + r.height / 2];
const adjustable = el => el?.tagName === 'SELECT' || ['range', 'number'].includes(el?.type);
let editing = null, origin = null; // de onde se entrou na janela aberta

function focus(el) {
  if (el.tagName === 'LABEL') el.tabIndex = 0;
  el.focus({ preventScroll: true });
  if (!el.closest('.keys')) el.scrollIntoView({ block: 'center', inline: 'nearest' });
}

export function move(dx, dy) {
  document.body.classList.add('pad');
  const root = area(), from = document.activeElement, all = [...root.querySelectorAll(FIELDS)].filter(usable);
  if (editing && editing === from) return step(from, dx || -dy);
  editing = null;
  if (from === document.body || !root.contains(from)) {
    if (root !== document.body && from !== document.body) origin = from;
    const el = root === document.body && origin?.isConnected && usable(origin) ? origin : all.find(e => root !== document.body ? !e.classList.contains('close') : e.closest('main')) ?? all[0];
    if (root === document.body) origin = null;
    if (el) focus(el);
    return;
  }
  const f = from.getBoundingClientRect(), [fx, fy] = mid(f), nav = !!from.closest('.keys');
  let best = null, low = Infinity;
  for (const el of all) {
    if (el === from || from.contains(el)) continue;
    // A barra de baixo é fixa: fica sempre depois de todo o conteúdo, e só se chega nela descendo além do fim.
    const inNav = !!el.closest('.keys');
    if (dx && inNav !== nav) continue;
    const r = el.getBoundingClientRect(), [x, y] = mid(r);
    let along = dx ? (x - fx) * dx : (y - fy) * dy;
    if (dy && inNav !== nav) along = (inNav ? dy > 0 : dy < 0) ? 1e5 - (nav ? y : 0) : -1;
    if (along <= 4) continue;
    const gap = dx ? Math.max(0, r.top - f.bottom, f.top - r.bottom) : Math.max(0, r.left - f.right, f.left - r.right);
    if (dx && gap > 0) continue;
    const score = along + gap * 3 + Math.abs(dx ? y - fy : x - fx) * .3;
    if (score < low) [best, low] = [el, score];
  }
  if (best && !nav && best.closest('.keys')) best = document.querySelector('.keys .active') ?? best;
  if (best) focus(best);
}

function step(el, by) {
  if (el.tagName === 'SELECT') el.selectedIndex = Math.max(0, Math.min(el.options.length - 1, el.selectedIndex + (by > 0 ? -1 : 1)));
  else by > 0 ? el.stepUp() : el.stepDown();
  if (el.tagName !== 'SELECT') el.dispatchEvent(new Event('input', { bubbles: true }));
}

function endEdit() {
  const el = editing;
  editing = null;
  document.body.classList.remove('editing');
  el.dispatchEvent(new Event('change', { bubbles: true }));
}

export function press() {
  const el = document.activeElement;
  if (editing) return endEdit();
  if (el === document.body) return move(0, 1);
  if (adjustable(el)) { editing = el; document.body.classList.add('editing'); return; }
  if (el.tagName === 'TEXTAREA' || (el.tagName === 'INPUT' && !TYPES.includes(el.type))) return;
  el.click();
}

export function back() {
  if (editing) return endEdit();
  const veils = document.querySelectorAll('.veil'), close = document.querySelector('button.close'), hand = document.querySelector('.hand button');
  const out = veils.length ? veils[veils.length - 1] : close ?? hand;
  if (out) {
    if (area() !== document.body && area().contains(document.activeElement)) document.activeElement.blur();
    else origin = document.activeElement;
    out.click();
    return void setTimeout(() => { if (document.activeElement === document.body && area() === document.body && origin) move(0, 0); }, 150);
  }
  const home = document.querySelector('.keys a[href=""]');
  if (!home.classList.contains('active')) return home.click();
  document.querySelector('.keys .leave')?.click();
}

export function turn(by) {
  if (document.querySelector('.veil')) return;
  const tabs = [...document.querySelectorAll('.keys a')], at = tabs.findIndex(t => t.classList.contains('active'));
  tabs[(Math.max(0, at) + by + tabs.length) % tabs.length].click();
}

// Vale ao soltar em A e B: senão o FullDex, ao voltar, veria o botão ainda apertado e agiria também.
const down = {};
let next = 0, first = true;
function read(now) {
  requestAnimationFrame(read);
  const pads = [...navigator.getGamepads()].filter(p => p?.connected);
  if (!pads.length || !document.hasFocus()) { for (const k in down) down[k] = false; first = true; return; }
  const held = i => pads.some(p => p.buttons[i]?.pressed), axis = i => pads.reduce((v, p) => Math.abs(p.axes[i] ?? 0) > Math.abs(v) ? p.axes[i] : v, 0);
  for (const [i, act] of [[A, press], [B, back], [L, () => turn(-1)], [R, () => turn(1)]]) {
    const is = held(i);
    if (first) down[i] = is ? 'antes' : false;
    else if (is && !down[i]) down[i] = true;
    else if (!is && down[i]) { const mine = down[i] === true; down[i] = false; if (mine) act(); }
  }
  first = false;
  let dir = Object.keys(DIRS).find(held), to = dir && DIRS[dir];
  const x = axis(0), y = axis(1);
  if (!to && Math.max(Math.abs(x), Math.abs(y)) > .55) to = Math.abs(x) > Math.abs(y) ? [Math.sign(x), 0] : [0, Math.sign(y)];
  if (!to) next = 0;
  else if (now >= next) { move(...to); next = now + (next ? 110 : 380); }
  if (Math.abs(axis(3)) > .2) window.scrollBy(0, axis(3) * 18);
}
requestAnimationFrame(read);
addEventListener('pointerdown', () => document.body.classList.remove('pad'));
