const test = require('node:test');
const assert = require('node:assert/strict');
const M = require('./model.js');
require('./fertility.js');
const soil = globalThis.CountySoil.create;

const width = 121, height = 91, mid = 45*width + 60;
const base = {key: M.mix(123456)};
function flat(elevation=100) {
  return {width, height, elevation:new Float32Array(width*height).fill(elevation),
    water:new Uint8Array(width*height)};
}

test('freshwater enriches nearby land, the coast reduces fertility and underwater beds are excluded', () => {
  const reference = soil(base,flat());
  const banks = [1,2,3].map(kind => {
    const m = flat();
    for (let x = 0; x < width; x++) m.water[45*width+x] = kind;
    const result = soil(base,m);
    assert.equal(result[mid],255);
    assert.equal(result[mid+40*width],reference[mid+40*width]);
    for (let x = 0; x < width; x++) m.elevation[45*width+x] = -800;
    assert.deepEqual(soil(base,m),result);
    return result[mid+width];
  });
  assert.ok(banks[0] < reference[mid+width]);
  assert.ok(reference[mid+width] < banks[1] && banks[1] < banks[2]);
  const edge = flat();
  edge.water[44*width-1] = 1;
  assert.equal(soil(base,edge)[44*width],reference[44*width]);
});

test('flat plains and valley floors score higher than uplands and steep slopes', () => {
  const reference = soil(base,flat())[mid];
  const slope = flat();
  for (let i=0; i<slope.elevation.length; i++) slope.elevation[i] += ((i%width)-60)*25;
  const valley = flat();
  for (let i=0; i<valley.elevation.length; i++) valley.elevation[i] += Math.abs((i%width)-60)*6;
  assert.ok(soil(base,slope)[mid] < reference);
  assert.ok(soil(base,flat(2300))[mid] < reference);
  assert.ok(soil(base,valley)[mid] > reference);
  assert.ok(soil({...base,type:'PL'},flat())[mid] > reference);
});

test('soil follows the seed and current water independently of county divisions', () => {
  const m = flat();
  const score = soil(base,m);
  assert.ok(new Set(score).size > 12, 'expected spatial variation on flat ground');
  assert.notDeepEqual(soil({key:base.key+1},m),score);
  m.water[mid]=3;
  assert.equal(soil(base,m)[mid],255);
  m.water[mid]=0;
  assert.deepEqual(soil(base,m),score);
});

test('an actual region produces a full fertility raster and preserves its terrain', () => {
  const settings = M.parse('PC2-CO-360183-50-50-50-50-08'), region = M.create(settings.seed,settings.type);
  const map = M.generate(region,settings), z = map.elevation.slice(), water = map.water.slice();
  const result = soil(region,map);
  assert.ok(result instanceof Uint8Array);
  assert.equal(result.length,M.width*M.height);
  assert.ok(result.every((v,i) => water[i] ? v===255 : v<=100));
  assert.deepEqual(map.elevation,z);
  assert.deepEqual(map.water,water);
  const tuned = soil(region,M.generate(region,{...settings,rivers:100,lakes:100,ocean:100}));
  assert.notDeepEqual(tuned,result);
  assert.deepEqual(soil(region,M.generate(region,{...settings,counties:16})),result);
});
