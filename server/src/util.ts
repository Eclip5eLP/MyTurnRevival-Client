// Small helpers shared by the game modules (they were copied into each file before 2026-12-10).

/** A config / request value as a number, 0 when missing or not a number. */
export const n = (v: unknown) => Number(v) || 0;
/** Unix time in seconds. */
export const nowSec = () => Math.floor(Date.now() / 1000);
/** Next 00:00 UTC, unix seconds. */
export const nextMidnight = () => {
  const d = new Date();
  d.setUTCHours(24, 0, 0, 0);
  return Math.floor(d.getTime() / 1000);
};
/** Monday 00:00 UTC of next week, unix seconds. */
export const nextMonday = () => {
  const d = new Date();
  d.setUTCHours(0, 0, 0, 0);
  d.setUTCDate(d.getUTCDate() + ((8 - d.getUTCDay()) % 7 || 7));
  return Math.floor(d.getTime() / 1000);
};
/** Today's UTC date, "YYYY-MM-DD". */
export const today = () => new Date().toISOString().slice(0, 10);
/** UTC month, "YYYYMM". */
export const monthKey = (d = new Date()) => `${d.getUTCFullYear()}${String(d.getUTCMonth() + 1).padStart(2, '0')}`;
