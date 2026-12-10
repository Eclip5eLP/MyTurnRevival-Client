// Revival economy settings (server/economy.json): where crystals come from, and the function switches (response1616).
// Crystals (120601) are the premium currency. There are no paid products, so they are only earned by playing; every source is
// configurable and starts switched off until it is decided which sources to use.
import fs from 'node:fs';
import { config } from './config.ts';
import { table } from './cfg.ts';
import { log } from './log.ts';
import { grant } from './awards.ts';
import { event } from './admin.ts';
import type { PlayerRecord } from './players.ts';
import { currentChapter } from './career.ts';

export const ITEM_CRYSTAL = 120601;

/** Random crystal drop after a match (Standard, Ranked, Draft): chance and amount range for a win and for a loss. */
interface MatchDrop { modes: number[]; win: { chance: number; min: number; max: number }; loss: { chance: number; min: number; max: number } }

interface Economy {
  crystals: { battleWin: { chance: number; amount: number }; firstWinOfDay: number; matchDrop?: MatchDrop };
  functionSwitches: Record<string, number>;
  welcomeMail?: { items: { itemId: number; num: number }[] };
  crystalsPerUsd?: number;
  glowspar?: { passLevel: number; days: number; maxDays: number };
}
const file = config.economyFile;
let cache: { at: number; eco: Economy } | null = null;

/** The settings, re-read when the file changes (edit and it applies without a restart). */
export function economy(): Economy {
  try {
    const at = fs.statSync(file).mtimeMs;
    if (!cache || cache.at !== at) cache = { at, eco: JSON.parse(fs.readFileSync(file, 'utf-8')) as Economy };
  } catch (err) {
    log.warn(`economy.json unreadable (${err}); all crystal sources off`);
    cache = { at: 0, eco: { crystals: { battleWin: { chance: 0, amount: 0 }, firstWinOfDay: 0 }, functionSwitches: {} } };
  }
  return cache.eco;
}

/** Crystals after a match: the random drop (crystals.matchDrop, Standard/Ranked/Draft, win or loss) plus the old win sources
 *  (battleWin chance, first win of the day; 0 = off). Returns CAwardMsg entries for response1444.awards. */
export function matchCrystals(p: PlayerRecord, battleType: number, won: boolean): Record<string, unknown>[] {
  const c = economy().crystals;
  let amount = 0;
  const d = c.matchDrop;
  if (d && d.modes.includes(battleType)) {
    const r = won ? d.win : d.loss;
    if (r.max > 0 && Math.random() < r.chance) amount += r.min + Math.floor(Math.random() * (r.max - r.min + 1));
  }
  if (won) {
    if (c.battleWin.amount > 0 && Math.random() < c.battleWin.chance) amount += c.battleWin.amount;
    const rec = p as PlayerRecord & { lastWinDay?: string };
    const today = new Date().toISOString().slice(0, 10);
    if (rec.lastWinDay !== today) {
      rec.lastWinDay = today;
      amount += c.firstWinOfDay;
    }
  }
  if (amount > 0) event('crystals', p.userId, { delta: amount, source: 'match' });
  return amount > 0 ? grant(p, [{ itemId: ITEM_CRYSTAL, num: amount }]) : [];
}

/** response1616.unlocks: Cfg_FunctionSwitch states (PlayerModel.GetFunctionState), with economy.json overrides. */
//   For a switch with an activation condition the client wants 2 once the player meets it (MainUIModel.GetMainUIFuncIsUnlock:
//   state == 2): activationCondition 1 = Chronicles chapter >= parameter (peakModSwitch, the Draft mode card: chapter 5).
export function functionSwitches(p?: PlayerRecord): Record<string, number> {
  const out: Record<string, number> = {};
  for (const r of Object.values(table('Cfg_FunctionSwitch_Json'))) {
    let state = Number(r.switchState) || 0;
    if (state === 1 && Number(r.activationCondition) === 1 && p && currentChapter(p) >= Number(r.parameter)) state = 2;
    out[String(r.id)] = state;
  }
  for (const [k, v] of Object.entries(economy().functionSwitches)) if (!k.startsWith('_')) out[k] = v;
  return out;
}
