// Every bonus counts exactly once and at the right moment (audit_bonuses.ts), for the heroes that had it wrong: Priest, Fire Mage (Skyfire Rending), Stormbringer,
// Chain Dance, Challenging Roar, Rune Whisper (Seventh Chant), Iron Anchor, Invincible Warlord, Astral Evoker, Sword of Light, Trial of the King, Life Siphon,
// Fallen Wings, Kylin (live reports 2026-12-26). All heroes, gear and items: npx tsx tools/audit_bonuses.ts
process.argv[2] = '110002,110017,110020,110022,110035,110036,110038,110039,110042,110043,110045,110048,110051';
await import('./audit_bonuses.ts');
export {};
