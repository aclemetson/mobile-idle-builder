// UGS Cloud Save admin calls for /code and /claim: private custom items, Basic auth with the ops-redeem-codes
// service account (Worker secrets UGS_REDEEM_KEY_ID / UGS_REDEEM_KEY_SECRET). Same calls as scripts/redeem_codes.py.
// Values are stored as JSON strings, the way the Cloud Code module writes them.

const API = 'https://services.api.unity.com';

export class Conflict extends Error {}

/** The stored value: a JSON string (module / script) or an object (dashboard edit). */
const parseValue = (v) => (typeof v === 'string' ? JSON.parse(v) : v);

export class CloudSave {
  /** <envName>: development | qa | production; ids from the UGS_ENV_IDS var (JSON). */
  constructor(env, envName, fetchImpl = fetch) {
    const ids = JSON.parse(env.UGS_ENV_IDS || '{}');
    if (!ids[envName]) throw new Error(`No environment id for ${envName} (UGS_ENV_IDS).`);
    if (!env.UGS_PROJECT_ID || !env.UGS_REDEEM_KEY_ID || !env.UGS_REDEEM_KEY_SECRET)
      throw new Error('The Worker is missing UGS_PROJECT_ID or the redeem service-account secrets.');
    this.auth = `Basic ${btoa(`${env.UGS_REDEEM_KEY_ID}:${env.UGS_REDEEM_KEY_SECRET}`)}`;
    this.root = `${API}/cloud-save/v1/data/projects/${env.UGS_PROJECT_ID}/environments/${ids[envName]}/custom`;
    // Never call fetch as a method of this object: Workers throw "Illegal invocation" when fetch's `this` isn't the global.
    this.fetch = (url, init) => fetchImpl(url, init);
  }

  async call(method, url, body) {
    for (let i = 0; ; i++) {
      const res = await this.fetch(url, {
        method,
        headers: { Authorization: this.auth, ...(body ? { 'Content-Type': 'application/json' } : {}) },
        body: body ? JSON.stringify(body) : undefined,
      });
      if ((res.status === 429 || res.status >= 500) && i < 1) continue;   // one retry: subrequests are scarce
      return res;
    }
  }

  /** { value, lock } or null when the key does not exist. */
  async get(item, key) {
    const res = await this.call('GET', `${this.root}/${item}/private/items?keys=${encodeURIComponent(key)}`);
    if (res.status === 404) return null;
    if (!res.ok) throw new Error(`Reading ${key} failed: HTTP ${res.status}`);
    const hit = ((await res.json()).results || []).find((r) => r.key === key);
    return hit ? { value: parseValue(hit.value), lock: hit.writeLock } : null;
  }

  /** Every value in <item>, up to <max> keys (one call per 20 or so). */
  async list(item, max = 400) {
    const out = [];
    let after = null;
    while (out.length < max) {
      const res = await this.call('GET', `${this.root}/${item}/private/items${after ? `?after=${encodeURIComponent(after)}` : ''}`);
      if (res.status === 404) return out;
      if (!res.ok) throw new Error(`Listing ${item} failed: HTTP ${res.status}`);
      const data = await res.json();
      const results = data.results || [];
      out.push(...results.map((r) => parseValue(r.value)));
      if (!results.length || !data.links?.next) return out;
      after = results[results.length - 1].key;
    }
    return out;
  }

  /** Writes <value>. With <lock>, only if nobody wrote since the read (else Conflict). */
  async put(item, key, value, lock) {
    const body = { key, value: JSON.stringify(value) };
    if (lock) body.writeLock = lock;
    const res = await this.call('POST', `${this.root}/${item}/private/items`, body);
    if (res.status === 409) throw new Conflict(`${key} changed while editing`);
    if (!res.ok) throw new Error(`Writing ${key} failed: HTTP ${res.status}`);
  }

  /**
   * Read-modify-write under the key's write lock. <change>(value) returns the new value, or null to write nothing.
   * Retries a few times when someone else wrote in between. Returns what <change> returned last.
   */
  async update(item, key, change, attempts = 3) {
    for (let i = 0; ; i++) {
      const cur = await this.get(item, key);
      const next = change(cur ? cur.value : null);
      if (next == null) return null;
      if (!cur?.lock) throw new Error(`${key} has no write lock; refusing an unguarded write.`);
      try {
        await this.put(item, key, next, cur.lock);
        return next;
      } catch (e) {
        if (!(e instanceof Conflict) || i >= attempts - 1) throw e;
      }
    }
  }
}
