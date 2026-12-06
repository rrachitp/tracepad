import { Hct, SchemeTonalSpot, SchemeVibrant, SchemeNeutral, SchemeExpressive, SchemeMonochrome, SchemeFidelity, MaterialDynamicColors, argbFromHex, Blend, TonalPalette } from '@material/material-color-utilities';
const seeds = ['#2563EB','#0EA5E9','#0D9488','#16A34A','#65A30D','#D97706','#EA580C','#DC2626','#DB2777','#7C3AED','#4F46E5','#64748B','#FFFF00','#0000FF','#808080','#7F7F80','#000000','#FFFFFF','#00FF00','#FF00FF','#3D6FB6','#B5A642','#123456','#FEDCBA'];
const schemes = {TonalSpot:SchemeTonalSpot,Vibrant:SchemeVibrant,Neutral:SchemeNeutral,Expressive:SchemeExpressive,Monochrome:SchemeMonochrome,Fidelity:SchemeFidelity};
const mdc = new MaterialDynamicColors();
const roles = ['background','onBackground','surface','surfaceDim','surfaceBright','surfaceContainerLowest','surfaceContainerLow','surfaceContainer','surfaceContainerHigh','surfaceContainerHighest','onSurface','surfaceVariant','onSurfaceVariant','inverseSurface','inverseOnSurface','outline','outlineVariant','shadow','scrim','surfaceTint','primary','onPrimary','primaryContainer','onPrimaryContainer','inversePrimary','secondary','onSecondary','secondaryContainer','onSecondaryContainer','tertiary','onTertiary','tertiaryContainer','onTertiaryContainer','error','onError','errorContainer','onErrorContainer'];
const out = [];
for (const seed of seeds) for (const [v, S] of Object.entries(schemes)) for (const dark of [false,true]) for (const c of [-1,-0.5,0,0.5,1]) {
  const s = new S(Hct.fromInt(argbFromHex(seed)), dark, c);
  const colors = {};
  for (const r of roles) colors[r] = mdc[r]().getArgb(s) >>> 0;
  out.push({seed, variant:v, dark, contrast:c, colors});
}
const harm = seeds.map(s => ({seed:s, green: Blend.harmonize(argbFromHex('#16A34A'), argbFromHex(s))>>>0, amber: Blend.harmonize(argbFromHex('#D97706'), argbFromHex(s))>>>0}));
const pal = seeds.map(s => { const p = TonalPalette.fromInt(argbFromHex(s)); return {seed:s, tones:[0,10,20,30,40,50,60,70,80,90,95,99,100].map(t=>p.tone(t)>>>0)}; });
const hex = (n) => n.toString(16).toUpperCase().padStart(8, '0');
const compact = {
  roles,
  schemes: out.map(s => [s.seed, s.variant, s.dark, s.contrast, roles.map(r => hex(s.colors[r])).join('')]),
  harmonize: harm.map(h => [h.seed, hex(h.green), hex(h.amber)]),
  palettes: pal.map(p => [p.seed, p.tones.map(hex).join('')]),
};
const { gzipSync } = await import('node:zlib');
const { writeFileSync } = await import('node:fs');
writeFileSync(process.argv[2] ?? 'mcu-golden.json.gz', gzipSync(JSON.stringify(compact), { level: 9 }));
