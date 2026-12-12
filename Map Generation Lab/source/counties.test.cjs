const test = require('node:test');
const assert = require('node:assert/strict');
const model = require('./model.js');
const { create } = require('./counties.js');
const { width, height } = model;
const size = width * height;

function verify({ ids, names }, water, count) {
  assert.ok(ids instanceof Uint8Array);
  assert.equal(ids.length, size);
  assert.equal(names.length, count + 1);
  assert.equal(new Set(names.slice(1)).size, count);
  for (const name of names.slice(1)) assert.match(name, /^[A-Z][a-z]+$/);
  const area = new Uint32Array(count + 1);
  const remaining = ids.slice(), queue = new Int32Array(size);
  let land = 0;
  for (let id = 1; id <= count; id++) {
    const start = remaining.indexOf(id);
    assert.notEqual(start, -1);
    let tail = 0;
    function visit(i) {
      if (remaining[i] !== id) return;
      remaining[i] = 0;
      queue[tail++] = i;
      if (!water[i]) { area[id]++; land++; }
    }
    visit(start);
    for (let head = 0; head < tail; head++) {
      const i = queue[head];
      if (i % width) visit(i - 1);
      if (i % width < width - 1) visit(i + 1);
      visit(i - width);
      visit(i + width);
    }
  }
  assert.equal(ids.includes(0), false, 'unassigned pixel');
  assert.equal(remaining.some(Boolean), false, 'disconnected county or unknown ID');
  for (const pixels of area.slice(1)) assert.ok(pixels > .25 * land / count, 'insufficient land');
}

test('archipelago counties cover all pixels, remain connected and retain land at high tide', () => {
  const settings = model.parse('PC2-AR-360183-50-50-50-50-16');
  const base = model.create(settings.seed, settings.type);
  const original = model.generate(base, settings);
  const high = model.generate(base, { ...settings, ocean: 100, lakes: 100, rivers: 100 });
  for (const count of [4, 9, 16]) {
    const counties = create(base, original, count);
    verify(counties, high.water, count);
    assert.deepEqual(create(base, original, count), counties);
  }
});

test('a straight plains survey follows a winding trunk river and mountain borders follow ridges', () => {
  const map = { width, height, water: new Uint8Array(size), elevation: new Float32Array(size) };
  const base = { key: 1, type: 'PL', flow: new Uint32Array(size) };
  function centralLine() {
    const { ids } = create(base, map, 4);
    return Array.from({ length: height }, (_, y) =>
      ids.subarray(y * width, (y + 1) * width).findIndex(id => id >= 3));
  }
  const plain = centralLine();
  assert.equal(new Set(plain).size, 1);
  const river = plain.map((x, y) => x + 25 + Math.abs(y % 50 - 25));
  river.forEach((x, y) => {
    map.water[y * width + x] = 3;
    base.flow[y * width + x] = 50000;
  });
  assert.ok(centralLine().filter((x, y) => x === river[y]).length > .9 * height);

  map.water.fill(0);
  base.flow.fill(0);
  base.type = 'MT';
  const crest = plain[0] + 18;
  for (let y = 0; y < height; y++) map.elevation[y * width + crest] = 900;
  assert.ok(centralLine().filter(x => x === crest).length > .9 * height);
});

test('legacy PC1 terrain is supported and invalid counts are rejected', () => {
  const base = model.create('001234');
  const original = model.generate(base, model.parse('001234'));
  verify(create(base, original, 11), original.water, 11);
  for (const count of [3, 5.5, 17]) assert.throws(() => create(base, original, count), RangeError);
});
