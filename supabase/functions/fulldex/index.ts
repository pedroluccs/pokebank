// Saves do FullDex no Supabase do usuário. O FullDex fala WebDAV simples: GET, PUT e DELETE de "jogo.sav"
// e da descrição "jogo.sav.json". Aqui isso vira uma linha da tabela records, a mesma que o PokeBank sincroniza.
// O login é próprio (usuário e senha do cloud.ini), então "Verify JWT" precisa ficar desligado nesta função.
import { Buffer } from "node:buffer";
import { timingSafeEqual } from "node:crypto";

const MAX = 4 * 1024 * 1024;
const cors = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, content-type, apikey, x-client-info",
  "Access-Control-Allow-Methods": "GET, PUT, DELETE, OPTIONS",
  "Cache-Control": "no-store",
};
const say = (status: number, text = "") => new Response(status === 204 ? null : text, { status, headers: cors });

type Doc = { hash: string; device: string; savedAt: number; bytes: string };
type Row = { data: string; updated_at: number; deleted: boolean };

class Refused extends Error {}

function serverKey(): string {
  const old = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  if (old) return old;
  const all = Object.values(JSON.parse(Deno.env.get("SUPABASE_SECRET_KEYS") ?? "{}")) as string[];
  if (!all.length) throw new Refused("Sem chave do servidor.");
  return all[0];
}

async function records(method: string, query: string, body?: unknown): Promise<Response> {
  const key = serverKey();
  const headers: Record<string, string> = { apikey: key, "Content-Type": "application/json", Prefer: "return=representation" };
  if (key.startsWith("eyJ")) headers.Authorization = `Bearer ${key}`;
  const r = await fetch(`${Deno.env.get("SUPABASE_URL")}/rest/v1/records?${query}`, {
    method, headers, body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!r.ok && r.status !== 409) throw new Refused(`Banco de dados: ${r.status} ${(await r.text()).slice(0, 200)}`);
  return r;
}

const where = (user: string, id: string) => `user_id=eq.${user}&id=eq.${encodeURIComponent(id)}`;

async function read(user: string, id: string): Promise<Row | undefined> {
  return (await (await records("GET", `${where(user, id)}&select=data,updated_at,deleted`)).json())[0];
}

// Grava só se a linha ainda for a que foi lida. A data sempre avança, senão a tabela ignoraria a gravação.
async function write(user: string, id: string, was: Row | undefined, data: string, deleted = false): Promise<boolean> {
  const row = { data, deleted, updated_at: Math.max(Date.now(), (was?.updated_at ?? 0) + 1) };
  const r = was
    ? await records("PATCH", `${where(user, id)}&updated_at=eq.${was.updated_at}&select=id`, row)
    : await records("POST", "select=id", { user_id: user, id, ...row });
  return r.status !== 409 && (await r.json()).length === 1;
}

async function change(user: string, id: string, next: (was: Row | undefined) => { data: string; deleted?: boolean } | null): Promise<Response> {
  for (let i = 0; i < 4; i++) {
    const was = await read(user, id);
    const to = next(was);
    if (!to || await write(user, id, was, to.data, to.deleted)) return say(204);
  }
  return say(503, "Outro aparelho está gravando. Tente de novo.");
}

// A mesma conta do FullDex (CloudSaves::Hash): FNV-1a de 64 bits, com o início dele, e o tamanho.
export function hash(data: Uint8Array): string {
  let hi = 0x14650fb0, lo = 0x739d0383;
  for (const b of data) {
    lo = (lo ^ b) >>> 0;
    const low = lo * 0x1b3;
    hi = (hi * 0x1b3 + lo * 256 + Math.floor(low / 0x100000000)) % 0x100000000;
    lo = low % 0x100000000;
  }
  const hex = (n: number) => n.toString(16).padStart(8, "0");
  return `fnv64-${hex(hi)}${hex(lo)}-${data.length}`;
}

async function login(request: Request): Promise<string | null> {
  const [kind, value] = (request.headers.get("authorization") ?? "").split(" ");
  if (kind !== "Basic" || !value) return null;
  const text = Buffer.from(value, "base64").toString("utf8");
  const user = text.slice(0, text.indexOf(":")), given = Buffer.from(text.slice(text.indexOf(":") + 1));
  if (!/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(user)) return null;
  const row = await read(user, "key:fulldex");
  if (!row || row.deleted) return null;
  const real = Buffer.from(JSON.parse(row.data).key ?? "");
  return real.length >= 20 && real.length === given.length && timingSafeEqual(real, given) ? user : null;
}

export async function handle(request: Request): Promise<Response> {
  if (request.method === "OPTIONS") return say(204);
  try {
    const user = await login(request);
    if (!user) return say(401, "Usuário ou senha do cloud.ini não conferem.");

    const name = decodeURIComponent(new URL(request.url).pathname.replace(/^.*\//, ""));
    if (name === "" || name === "fulldex") return say(200, "ok");
    const about = name.endsWith(".sav.json"), save = about ? name.slice(0, -5) : name;
    // deno-lint-ignore no-control-regex
    if (!save.endsWith(".sav") || save.length > 150 || /[\x00-\x1f\\/]/.test(save)) return say(400, "Nome de save inválido.");
    const id = `fulldex:${save}`;

    if (request.method === "GET") {
      const row = await read(user, id);
      if (!row || row.deleted) return say(404);
      const doc: Doc = JSON.parse(row.data);
      const body = about
        ? JSON.stringify({ hash: doc.hash, device: doc.device, savedAt: `${doc.savedAt}`, size: doc.hash.split("-")[2] })
        : Buffer.from(doc.bytes, "base64");
      return new Response(body, { headers: { ...cors, "Content-Type": about ? "application/json" : "application/octet-stream" } });
    }

    if (request.method === "PUT") {
      const body = new Uint8Array(await request.arrayBuffer());
      if (body.length === 0 || body.length > MAX) return say(413, "Tamanho de save inválido.");
      if (about) {
        const said = JSON.parse(Buffer.from(body).toString("utf8"));
        return await change(user, id, (was) => {
          if (!was || was.deleted) return null;
          const doc: Doc = JSON.parse(was.data);
          if (doc.hash !== said.hash) return null; // descrição de um save que já foi trocado
          const device = `${said.device ?? ""}`.slice(0, 60), savedAt = Number(said.savedAt) || doc.savedAt;
          return doc.device === device && doc.savedAt === savedAt ? null : { data: JSON.stringify({ ...doc, device, savedAt }) };
        });
      }
      const doc: Doc = { hash: hash(body), device: "", savedAt: Math.floor(Date.now() / 1000), bytes: Buffer.from(body).toString("base64") };
      return await change(user, id, () => ({ data: JSON.stringify(doc) }));
    }

    if (request.method === "DELETE") return await change(user, id, (was) => !was || was.deleted ? null : { data: "", deleted: true });
    return say(405);
  } catch (e) {
    console.error(e);
    return say(e instanceof Refused ? 502 : 400, e instanceof Refused ? e.message : "Pedido inválido.");
  }
}

Deno.serve(handle);
