// Funciona offline: guarda o app na instalação, e as imagens dos Pokémon conforme aparecem.
self.importScripts('./service-worker-assets.js');

const appCache = 'app-' + self.assetsManifest.version;
const spriteCache = 'sprites';
const include = [/\.dll$/, /\.wasm$/, /\.html$/, /\.js$/, /\.css$/, /\.ttf$/, /\.png$/, /\.dat$/, /\.json$/, /\.webmanifest$/];
const scope = self.registration.scope;

self.addEventListener('install', event => event.waitUntil((async () => {
  const files = self.assetsManifest.assets
    .filter(a => include.some(p => p.test(a.url)) && !a.url.startsWith('service-worker'))
    .map(a => new Request(a.url, { integrity: a.hash, cache: 'no-cache' }));
  await (await caches.open(appCache)).addAll(files);
})()));

self.addEventListener('activate', event => event.waitUntil((async () => {
  for (const key of await caches.keys()) if (key.startsWith('app-') && key !== appCache) await caches.delete(key);
})()));

self.addEventListener('fetch', event => {
  const { request } = event;
  if (request.method !== 'GET') return;
  if (/^https:\/\/(raw\.githubusercontent\.com\/(PokeAPI|kwsch)|play\.pokemonshowdown\.com)\//.test(request.url)) event.respondWith(sprite(request));
  else if (request.url.startsWith(scope)) event.respondWith(app(request));
});

async function app(request) {
  const cache = await caches.open(appCache);
  return await cache.match(request.mode === 'navigate' ? 'index.html' : request) ?? fetch(request);
}

async function sprite(request) {
  const cache = await caches.open(spriteCache);
  const hit = await cache.match(request.url);
  if (hit) return hit;
  const response = await fetch(request);
  if (response.ok || response.type === 'opaque') cache.put(request.url, response.clone());
  return response;
}
