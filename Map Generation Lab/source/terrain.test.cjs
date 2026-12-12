const test = require('node:test');
const assert = require('node:assert/strict');
const {createHash} = require('node:crypto');
const M = require('./model.js');

// Keep representative valley, island and freshwater codes reproducible offline.
const fixtures = {
  RV: '40784925f450ca52ccd0196cf13fe9f2dd56eb72270efd6e4c19b9182d565aa5',
  AR: 'a43376e298b433883f34b802d8fb6c49d43f0cf250be0486d4c9c3ba67acc613',
  GL: '8bf874dee9175e9e6a7bcab8f476bd0a264f14ade07824e9298a008d27dbcb8d'
};

test('PC2 carries the landscape, six seed digits, sliders and exact county count', () => {
  assert.deepEqual(M.parse('PC2-CO-360183-50-50-50-50-08'),
    {type:'CO', seed:'360183', rivers:50, lakes:50, hills:50, ocean:50, counties:8});
  for (const type of Object.keys(M.types)) {
    const tidal = ['CO','AR','MX'].includes(type);
    assert.equal(M.hasOcean(type), tidal);
    for (let counties = 4; counties <= 16; counties++) {
      const code = 'PC2-'+type+'-000011-00-100-05-81-'+String(counties).padStart(2,'0');
      const s = M.parse(code);
      assert.equal(s.counties, counties);
      assert.equal(M.format(s), tidal ? code : code.replace('-81-', '-50-'));
      assert.deepEqual(M.parse(M.format(s)), s);
    }
  }
  assert.equal(M.hasOcean(undefined), true);
  for (const bad of ['XX-360183-50-50-50-50-08','GL-360183-50-50-50-50-03',
    'CO-360183-50-50-50-50-17','RV-360183-50-50-50-100-8','AR-360183-50-101-50-50-12'])
    assert.equal(M.parse('PC2-'+bad), null);
  assert.throws(() => M.create('360183','XX'));
});

function hash(map) {
  return createHash('sha256').update(map.width+'x'+map.height)
    .update(map.elevation).update(map.water).digest('hex');
}

test('adding counties to a classic map preserves the exact PC1 landscape', () => {
  const old = M.parse('PC1-001234-23-76-42-61');
  const next = M.parse('PC2-CO-001234-23-76-42-61-16');
  const original = hash(M.generate(M.create(old.seed),old));
  assert.equal(original,'9a263097b0a0fbae5b19f8013705cfa135a423e31fae13a4f7c0c71452934bd1');
  assert.equal(hash(M.generate(M.create(next.seed,next.type),next)),original);
});

// Match the eight-neighbour drainage graph. A river must actually connect
// opposite edges, and an island must be separated from other land by water.
function components({water,width:w,height:h}, kind) {
  const seen = new Uint8Array(water.length);
  const queue = new Int32Array(water.length);
  let large = 0, crosses = false;
  for (let i = 0; i < water.length; i++) {
    if (water[i] !== kind || seen[i]) continue;
    let count = 1, edges = 0;
    queue[0] = i;
    seen[i] = 1;
    for (let j = 0; j < count; j++) {
      const a = queue[j], x = a%w, y = a/w|0;
      edges |= (x === 0 ? 1 : x === w-1 ? 2 : 0) | (y === 0 ? 4 : y === h-1 ? 8 : 0);
      for (const delta of [-w-1,-w,-w+1,-1,1,w-1,w,w+1]) {
        const n = a + delta;
        if (water[n] !== kind || seen[n] || Math.abs(x-n%w)>1) continue;
        queue[count++] = n;
        seen[n] = 1;
      }
    }
    if (count >= 1000) large++;
    if ((edges & 3) === 3 || (edges & 12) === 12) crosses = true;
  }
  return {large,crosses};
}

for (const type of ['PL','RH','MT','GL','RV','AR','MX']) {
  test(M.types[type]+' keeps its defining features and county-independent terrain', () => {
    const s = M.parse('PC2-'+type+'-360183-50-50-50-50-08');
    const base = M.create(s.seed,type);
    const map = M.generate(base,s);
    const counts = [0,0,0,0];
    let peak = 0;
    for (let i = 0; i < map.water.length; i++) {
      counts[map.water[i]]++;
      peak = Math.max(peak,map.elevation[i]);
    }
    assert.ok(Number.isFinite(peak));
    assert.equal(counts[1]>0,M.hasOcean(type));
    assert.ok(counts[0] > .30*map.water.length);
    if (type === 'GL') assert.ok(counts[2] > .12*map.water.length && components(map,2).large >= 2);
    if (type === 'AR') assert.ok(counts[1] > .5*map.water.length && components(map,0).large >= 3);
    if (type === 'RV') assert.ok(components(M.generate(base,{...s,rivers:0,lakes:100}),3).crosses);
    if (type === 'PL') assert.ok(peak < 400 && counts[0] > .9*map.water.length);
    if (type === 'RH') assert.ok(peak > 400 && peak < 1000);
    if (type === 'MT') assert.ok(peak > 2000);
    if (type === 'MX') assert.ok(peak > 1200 && counts[1] < .3*map.water.length);
    const digest = hash(map);
    if (fixtures[type]) assert.equal(digest,fixtures[type]);
    for (const [key,kind] of [['rivers',3],['lakes',2],['ocean',1]]) {
      const more = M.generate(base,{...s,[key]:100});
      if (key === 'ocean' && !M.hasOcean(type)) {
        assert.equal(hash(more),digest);
        continue;
      }
      let added = 0;
      for (let i = 0; i < map.water.length; i++) {
        if (map.water[i] === kind && more.water[i] !== kind) assert.fail(key+' shrank at '+i);
        if (map.water[i] !== kind && more.water[i] === kind) added++;
      }
      assert.ok(added > 0 && added < map.water.length*.08, key+' changed '+added+' samples');
    }
    const low = M.generate(base,{...s,hills:0});
    assert.deepEqual(low.water,map.water);
    assert.notEqual(hash(low),digest);
    assert.equal(hash(M.generate(base,{...s,counties:16})),digest);
    assert.throws(() => M.generate(base,{...s,type:'CO'}));
  });
}
