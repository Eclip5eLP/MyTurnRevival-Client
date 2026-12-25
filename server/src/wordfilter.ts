// The word filter for texts players write (Cfg_NameFilter, content: tools/word_filter.py), the same matching as the port's
// Cfg_NameFilter_JsonReader: a Latin entry is a whole word, `*` at an end lets the word go on there; other scripts match anywhere.
import { table } from './cfg.ts';

const isLatin = (c: string) => c < 'ɐ' && /\p{L}/u.test(c);

/** The text with every listed word covered by stars. */
export function maskWords(text: string): string {
  const low = text.toLowerCase();
  if (low.length !== text.length) return text;
  const out = [...Array(text.length).keys()].map((i) => text[i]);
  for (const r of Object.values(table('Cfg_NameFilter_Json'))) {
    const filter = String(r?.filter ?? '');
    const word = filter.replace(/^\*+|\*+$/g, '').toLowerCase();
    if (!word) continue;
    const openStart = filter.startsWith('*') || !isLatin(word[0]);
    const openEnd = filter.endsWith('*') || !isLatin(word[word.length - 1]);
    for (let i = low.indexOf(word); i >= 0; i = low.indexOf(word, i + 1)) {
      const end = i + word.length;
      if ((!openStart && i > 0 && isLatin(low[i - 1])) || (!openEnd && end < low.length && isLatin(low[end]))) continue;
      out.fill('*', i, end);
    }
  }
  return out.join('');
}
