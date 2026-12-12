// Run node bundle.mjs after editing the source, then open the portable HTML file.
import {readFileSync, writeFileSync} from 'node:fs';
const path = name => new URL(name, import.meta.url);
const source = name => readFileSync(path(name), 'utf8');
const page = source('lab.html')
  .replace('/* styles */', () => source('lab.css'))
  .replace('/* engine */', () => ['model.js','render.js','fertility.js','counties.js','overlays.js'].map(source).join('\n'))
  .replace('/* app */', () => ['icons.js','previews.js','export.js','app.js'].map(source).join('\n'));
writeFileSync(path('../Map Generation Lab.html'), page);
