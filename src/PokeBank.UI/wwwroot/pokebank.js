// Dados locais (IndexedDB), arquivos do aparelho e Google Drive.

const req = r => new Promise((ok, no) => { r.onsuccess = () => ok(r.result); r.onerror = () => no(r.error); });

let opening;
const db = () => opening ??= new Promise((ok, no) => {
  const r = indexedDB.open('pokebank', 1);
  r.onupgradeneeded = () => {
    r.result.createObjectStore('recs', { keyPath: 'key' });
    r.result.createObjectStore('kv');
    r.result.createObjectStore('links');
    r.result.createObjectStore('backups', { keyPath: 'id', autoIncrement: true }).createIndex('save', 'saveId');
  };
  r.onsuccess = () => ok(r.result);
  r.onerror = () => no(r.error);
});

// Resolve só quando a transação inteira foi gravada.
async function tx(stores, mode, work) {
  const t = (await db()).transaction(stores, mode);
  const done = new Promise((ok, no) => { t.oncomplete = ok; t.onerror = t.onabort = () => no(t.error ?? new Error('Falha ao gravar no aparelho')); });
  const result = await work(t);
  await done;
  return result;
}

export const all = () => tx(['recs'], 'readonly', t => req(t.objectStore('recs').getAll()));

export async function put(recs) {
  await tx(['recs'], 'readwrite', t => { for (const r of recs) t.objectStore('recs').put(r); });
  navigator.storage?.persist?.(); // pede para o navegador não apagar os dados sozinho
}

export const sent = marks => tx(['recs'], 'readwrite', async t => {
  const s = t.objectStore('recs');
  for (const m of marks) {
    const r = await req(s.get(m.key));
    if (r && r.updatedAt === m.updatedAt) { r.dirty = false; s.put(r); }
  }
});

export const kvGet = key => tx(['kv'], 'readonly', async t => (await req(t.objectStore('kv').get(key))) ?? null);
export const kvSet = (key, value) => tx(['kv'], 'readwrite', t => { value === null ? t.objectStore('kv').delete(key) : t.objectStore('kv').put(value, key); });

const same = (a, b) => a.length === b.length && a.every((v, i) => v === b[i]);

// Guarda os 15 mais recentes de cada save, e sempre o primeiro (o original).
export const backup = (saveId, reason, bytes) => tx(['backups'], 'readwrite', async t => {
  const s = t.objectStore('backups');
  const old = await req(s.index('save').getAll(saveId));
  if (old.length && same(old.at(-1).bytes, bytes)) return;
  s.add({ saveId, reason, bytes, at: Date.now() });
  for (const b of old.slice(1, Math.max(1, old.length - 14))) s.delete(b.id);
});
export const backups = saveId => tx(['backups'], 'readonly', async t =>
  (await req(t.objectStore('backups').index('save').getAll(saveId))).map(({ id, at, reason }) => ({ id, at, reason })).reverse());
export const backupBytes = id => tx(['backups'], 'readonly', async t => (await req(t.objectStore('backups').get(id))).bytes);

// ── Arquivos ligados: abrir e regravar no mesmo lugar (Chrome e Edge no computador) ──

let picked = [];
const bytesOf = async h => new Uint8Array(await (await h.getFile()).arrayBuffer());
const cancelled = e => { if (e.name === 'AbortError') return null; throw e; };

export const canLink = () => 'showOpenFilePicker' in window;

export async function pickFile() {
  try { picked = await showOpenFilePicker(); return picked[0].name; } catch (e) { return cancelled(e); }
}

export async function pickFolder() {
  let root;
  try { root = await showDirectoryPicker(); } catch (e) { return cancelled(e); }
  picked = [];
  const found = [];
  async function walk(dir, path, depth) {
    for await (const h of dir.values()) {
      if (found.length >= 3000) return;
      if (h.kind === 'directory') { if (depth < 10) await walk(h, path + h.name + '/', depth + 1); continue; }
      let size;
      try { size = (await h.getFile()).size; } catch { continue; } // arquivo em uso ou protegido
      if (size >= 0x2000 && size <= 0x800000) found.push({ index: picked.push(h) - 1, path: path + h.name, size });
    }
  }
  await walk(root, '', 0);
  return found;
}

export const readPicked = index => bytesOf(picked[index]);

const digest = async bytes => Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))).join();

export async function link(saveId, index, bytes) {
  const entry = { handle: picked[index], digest: await digest(bytes) };
  await tx(['links'], 'readwrite', t => { t.objectStore('links').put(entry, saveId); });
}
const linkOf = saveId => tx(['links'], 'readonly', t => req(t.objectStore('links').get(saveId)));
export const linked = async saveId => (await linkOf(saveId))?.handle.name ?? null;

async function allow(handle, mode) {
  if (await handle.requestPermission({ mode }) !== 'granted') throw new Error('Sem permissão para usar o arquivo.');
}

export async function readLinked(saveId) {
  const entry = await linkOf(saveId);
  await allow(entry.handle, 'read');
  const bytes = await bytesOf(entry.handle);
  entry.digest = await digest(bytes);
  await tx(['links'], 'readwrite', t => { t.objectStore('links').put(entry, saveId); });
  return bytes;
}

export async function writeLinked(saveId, bytes, force) {
  const entry = await linkOf(saveId);
  await allow(entry.handle, 'readwrite');
  const current = await bytesOf(entry.handle);
  // Se o jogo gravou depois da nossa leitura, escrever por cima apagaria esse progresso.
  if (!force && await digest(current) !== entry.digest) return 'changed';
  await backup(saveId, 'Arquivo antes de gravar', current);
  const w = await entry.handle.createWritable();
  await w.write(bytes);
  await w.close();
  entry.digest = await digest(bytes);
  await tx(['links'], 'readwrite', t => { t.objectStore('links').put(entry, saveId); });
  return 'ok';
}

export async function download(name, bytes) {
  const file = new File([bytes], name, { type: 'application/octet-stream' });
  // No iPhone, a folha de compartilhamento permite escolher Arquivos, Delta, RetroArch etc.
  const touch = matchMedia('(pointer: coarse)').matches;
  if (touch && navigator.canShare?.({ files: [file] })) {
    try { await navigator.share({ files: [file] }); return; }
    catch (e) { if (e.name === 'AbortError') return; }
  }
  const a = Object.assign(document.createElement('a'), { href: URL.createObjectURL(file), download: name });
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 60000);
}

export function onShown(app) {
  const tell = () => { if (document.visibilityState === 'visible') app.invokeMethodAsync('Shown'); };
  document.addEventListener('visibilitychange', tell);
  window.addEventListener('focus', tell); // no PC, sair de um jogo em tela cheia não muda a visibilidade
}

export const copy = text => navigator.clipboard.writeText(text);

// ── Google Drive: só enxerga os arquivos que o próprio PokeBank criou ──

let token = { value: '', until: 0 };

async function driveToken(clientId) {
  if (Date.now() < token.until) return token.value;
  if (!window.google?.accounts?.oauth2) await new Promise((ok, no) => {
    const s = Object.assign(document.createElement('script'), { src: 'https://accounts.google.com/gsi/client', onload: ok });
    s.onerror = () => no(new Error('Não consegui carregar o login do Google.'));
    document.head.append(s);
  });
  return new Promise((ok, no) => google.accounts.oauth2.initTokenClient({
    client_id: clientId,
    scope: 'https://www.googleapis.com/auth/drive.file',
    callback: r => {
      if (r.error) return no(new Error('O Google recusou: ' + r.error));
      token = { value: r.access_token, until: Date.now() + (r.expires_in - 60) * 1000 };
      ok(token.value);
    },
    error_callback: e => no(new Error(e.type === 'popup_closed' ? 'Login cancelado.' : 'Não consegui abrir o login do Google.')),
  }).requestAccessToken());
}

async function drive(clientId, url, init = {}) {
  const r = await fetch('https://www.googleapis.com/' + url, { ...init, headers: { ...init.headers, Authorization: 'Bearer ' + await driveToken(clientId) } });
  if (!r.ok) throw new Error(`O Google Drive respondeu com erro ${r.status}.`);
  return r;
}

export async function driveUpload(clientId, name, json) {
  const form = new FormData();
  form.append('metadata', new Blob([JSON.stringify({ name, mimeType: 'application/json' })], { type: 'application/json' }));
  form.append('file', new Blob([json], { type: 'application/json' }));
  await drive(clientId, 'upload/drive/v3/files?uploadType=multipart', { method: 'POST', body: form });
}

export async function driveList(clientId) {
  const r = await drive(clientId, 'drive/v3/files?orderBy=createdTime%20desc&pageSize=20&fields=files(id,name)&q=trashed%3Dfalse');
  return (await r.json()).files;
}

export const driveRead = async (clientId, id) => (await drive(clientId, `drive/v3/files/${encodeURIComponent(id)}?alt=media`)).text();
