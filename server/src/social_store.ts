// Social data shared by friends.ts / circle.ts / follows: one JSON store per subject in <dataDir>/social/, written atomically like
// comments.json. Relationships live here (not in the player files) so both sides of a friendship or follow change together.
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';

const dir = path.join(config.dataDir, 'social');

/** A lazily loaded JSON document with an atomic save. */
export function jsonStore<T>(name: string, init: () => T) {
  const file = path.join(dir, `${name}.json`);
  let data: T | null = null;
  const get = (): T => {
    if (data) return data;
    try {
      data = { ...init(), ...(JSON.parse(fs.readFileSync(file, 'utf-8')) as T) };
    } catch {
      data = init();
    }
    return data!;
  };
  const save = () => {
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(`${file}.tmp`, JSON.stringify(get()));
    fs.renameSync(`${file}.tmp`, file);
  };
  return { get, save };
}

export { nowSec } from './util.ts';
/** Trim, drop control characters, cap the length. Empty = rejected by callers. */
export const cleanText = (s: unknown, max: number) => String(s ?? '').replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, max);

/** Simple per-user rate limit: true when `key` was used less than `gapMs` ago (and records the use otherwise). */
const lastUse = new Map<string, number>();
export function tooSoon(userId: number, key: string, gapMs: number): boolean {
  const k = `${userId}:${key}`;
  const t = Date.now();
  if (t - (lastUse.get(k) ?? 0) < gapMs) return true;
  lastUse.set(k, t);
  return false;
}
