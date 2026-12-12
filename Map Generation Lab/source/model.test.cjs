const test = require('node:test');
const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
require('./model.js');
const { parse, format, create, generate } = globalThis.CountyModel;

test('short seeds preserve leading zeros and map codes round-trip in slider order', () => {
  const defaults = parse('001234');
  assert.deepEqual(defaults, { seed: '001234', rivers: 50, lakes: 50, hills: 50, ocean: 50 });
  assert.equal(format(defaults), 'PC1-001234-50-50-50-50');
  const custom = { seed: '000000', rivers: 0, lakes: 27, hills: 68, ocean: 100 };
  assert.deepEqual(parse('PC1-000000-0-27-68-100'), custom);
  assert.deepEqual(parse(format(custom)), custom);
});

test('malformed seeds, unknown versions and invalid slider values are rejected', () => {
  for (const code of [
    '', '12345', '1234567', '12a456', 'PC2-123456-50-50-50-50',
    'PC1-123456-50-50-50', 'PC1-123456-50-50-50-50-50',
    'PC1-123456--1-50-50-50', 'PC1-123456-50-1.5-50-50',
    'PC1-123456-50-50-101-50', 'PC1-123456-50-50-50-abc'
  ]) assert.equal(parse(code), null, code);
});

function sample(base, settings) {
  const before = { ...settings };
  const { width, height, elevation, water } = generate(base, settings);
  assert.deepEqual(settings, before);
  assert.ok([width, height].every(n => Number.isInteger(n) && n > 0));
  assert.ok(elevation instanceof Float32Array && water instanceof Uint8Array);
  assert.equal(elevation.length, width * height);
  assert.equal(water.length, width * height);
  assert.ok(elevation.every(Number.isFinite), 'non-finite elevation');
  const counts = [0, 0, 0, 0];
  for (const type of water) counts[type]++;
  assert.equal(counts.length, 4, 'unknown water type');
  const digest = createHash('sha256').update(`${width}x${height}`).update(elevation).update(water).digest('hex');
  // Snapshot the mask even if generate reuses its buffers.
  return { digest, counts, water: water.slice() };
}

test('a shared map code recreates the same terrain and a different seed changes it', () => {
  const settings = parse('PC1-001234-23-76-42-61');
  const original = sample(create(settings.seed), settings);
  const replay = parse(format(settings));
  assert.equal(sample(create(replay.seed), replay).digest, original.digest);
  const changed = { ...settings, seed: '001235' };
  assert.notEqual(sample(create(changed.seed), changed).digest, original.digest);
});

test('sliders preserve the coastline, increase their own coverage and reset exactly', t => {
  const settings = parse('001234');
  const base = create(settings.seed);
  const mid = sample(base, settings);
  for (const [key, type] of Object.entries({ rivers: 3, lakes: 2, ocean: 1, hills: 0 })) {
    const low = sample(base, { ...settings, [key]: 0 });
    const high = sample(base, { ...settings, [key]: 100 });
    assert.notEqual(low.digest, high.digest, `${key} had no effect`);
    if (type) {
      const [a, b, c] = [low, mid, high].map(m => m.counts[type]);
      assert.ok(a < b && b < c, `${key} coverage at 0, 50, 100 was ${a}, ${b}, ${c}`);
      if (key === 'ocean') assert.ok((c-a)/mid.water.length < .086, 'coast moved too far');
    }
    if (key === 'hills') {
      assert.deepEqual(low.water, mid.water);
      assert.deepEqual(high.water, mid.water);
    }
    let displaced = 0;
    for (let i = 0; i < mid.water.length; i++) {
      const ocean = mid.water[i] === 1;
      if (type && (low.water[i] === type && mid.water[i] !== type || mid.water[i] === type && high.water[i] !== type))
        assert.fail(`${key} replaced existing features at pixel ${i}`);
      if (key !== 'ocean' && ((low.water[i] === 1) !== ocean || (high.water[i] === 1) !== ocean))
        assert.fail(`${key} moved the coast at pixel ${i}`);
      if (type && low.water[i] > 1 && low.water[i] !== type && high.water[i] === type) displaced++;
    }
    if (displaced) t.diagnostic(`${key} expanded over ${displaced} cells of other inland water`);
  }
  assert.equal(sample(base, settings).digest, mid.digest);
});
