# MCU golden data

`tests/Tracepad.Tests/Data/mcu-golden.json.gz` holds colours produced by Google's official
`@material/material-color-utilities` package (v0.4.0) for 24 seed colours x 6 scheme styles x light/dark x 5 contrast
levels (53,280 role values), plus tonal palettes and harmonised status colours. `McuGoldenTests` checks that the C#
port in `src/Tracepad.Theme/Mcu` produces exactly the same values.

Regenerate (needs Node 20+):

```bash
cd tools/mcu-golden
npm init -y && npm i esbuild @material/material-color-utilities@0.4.0
npx esbuild generate.mjs --bundle --platform=node --format=esm --outfile=generate.bundle.mjs
node generate.bundle.mjs ../../tests/Tracepad.Tests/Data/mcu-golden.json.gz
```
