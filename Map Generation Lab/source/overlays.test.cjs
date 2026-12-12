const test = require('node:test');
const assert = require('node:assert/strict');
const {createHash} = require('node:crypto');
const M = require('./model.js');
require('./counties.js');
require('./fertility.js');
require('./overlays.js');

test('PC2 fertility and survey IDs reproduce independently of the display', () => {
  const s = M.parse('PC2-RV-004812-84-36-67-50-11');
  const base = M.create(s.seed,s.type);
  const original = M.generate(base,{...M.parse(s.seed),type:s.type});
  const map = M.generate(base,s);
  const borders = CountyBorders.create(base,original,s.counties);
  const soil = CountySoil.create(base,map);
  const stats = CountyOverlays.analyze(map,borders,soil);
  const digest = createHash('sha256').update(soil).update(borders.ids).update(borders.names.join('|')).digest('hex');
  assert.equal(digest,'d54c8e47d2c06cde54cfc1519d49fb77b4f6f080b4256b2158d33baef6c4e50c');
  assert.equal(stats.districts.length,s.counties);
  assert.match(stats.path,/^M[0-9]/);
  assert.doesNotMatch(stats.path,/NaN|Infinity/);
  let land = 0, total = 0;
  for (let i=0; i<soil.length; i++) if (!map.water[i]) {land++;total+=soil[i];}
  assert.equal(stats.districts.reduce((n,d)=>n+d.land,0),land);
  assert.equal(stats.average, Math.round(total/land));
  for (const d of stats.districts) {
    const i = d.y*M.width+d.x;
    assert.equal(borders.ids[i],d.id);
    assert.equal(map.water[i],0);
    assert.equal(d.mean,Math.round(d.sum/d.land));
  }
  const other = CountyBorders.create(base,original,6);
  assert.notDeepEqual(other.ids,borders.ids);
  assert.deepEqual(CountySoil.create(base,map),soil);
  assert.equal(CountyOverlays.analyze(map,other,soil).average,stats.average);
  assert.deepEqual(CountyBorders.create(base,original,s.counties),borders);
});

test('tinting preserves water colors and leaves the base view unchanged', () => {
  const pixel = [160,161,162,255];
  const image = new Uint8ClampedArray([...pixel,...pixel,...pixel]);
  const result = CountyOverlays.tint(image,Uint8Array.of(0,255,100),1);
  assert.deepEqual([...result],[158,67,38,255,...pixel,13,86,71,255]);
  assert.deepEqual([...image],[...pixel,...pixel,...pixel]);
});
