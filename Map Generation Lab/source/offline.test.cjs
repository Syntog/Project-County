const test = require('node:test');
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const vm = require('node:vm');
const {createHash} = require('node:crypto');

const source = name => readFileSync(join(__dirname,name),'utf8');
const html = source('../Map Generation Lab.html');
const scripts = Array.from(html.matchAll(/<script[^>]*>([\s\S]*?)<\/script>/g), m => m[1]);

test('the portable lab is current and has no external dependencies', () => {
  assert.doesNotMatch(html, /<(?:link|script|img)\b[^>]*(?:href|src)=/i);
  for (const name of ['model.js','render.js','icons.js','previews.js','fertility.js','counties.js','overlays.js','export.js','app.js','lab.css'])
    assert.ok(html.includes(source(name)), 'Run node bundle.mjs after editing '+name);
  assert.equal(scripts.length, 2);
  const swatches = vm.runInNewContext(source('previews.js')+'\npreviews');
  assert.equal(Object.keys(swatches).length,8);
  for (const image of Object.values(swatches)) assert.ok(image.startsWith('data:image/png;base64,'));
  for (const script of scripts) new vm.Script(script);
});

test('the standalone PC1 generator reproduces the original elevation, water and terrain colors', () => {
  // No DOM, network, storage, system time or random numbers in the generator.
  const ctx = vm.createContext({Date:undefined,crypto:undefined});
  vm.runInContext('Math.random = () => { throw new Error("Unexpected random draw"); };',ctx);
  vm.runInContext(scripts[0],ctx);
  const settings = ctx.CountyModel.parse('PC1-001234-23-76-42-61');
  const base = ctx.CountyModel.create(settings.seed);
  const map = ctx.CountyModel.generate(base,settings);
  const {pixels} = ctx.CountyRender.render(base,map);
  // These are compatibility fixtures. Introduce a new prefix for new geography.
  const hash = createHash('sha256').update(map.width+'x'+map.height).update(map.elevation).update(map.water);
  assert.equal(hash.copy().digest('hex'),'9a263097b0a0fbae5b19f8013705cfa135a423e31fae13a4f7c0c71452934bd1');
  assert.equal(hash.update(pixels).digest('hex'),'f026a5c53b6926525bf5f57562be4b3f1b2c555308a3a47c6b0603127307b2a0');
});
