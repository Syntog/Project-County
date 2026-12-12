// Fictional soil potential. Flood exposure, access and building restrictions
// are independent of this score. The value 255 is reserved for water.
(() => {
  'use strict';

  const fieldCache = new WeakMap();
  const regionalOffset = {PL:10, RV:7, GL:4, RH:3, MT:-2, AR:-3};
  const clamp = n => Math.max(0, Math.min(1, n));

  // Keep parent material fixed when terrain or county controls change.
  function parentMaterial(base, w, h) {
    const cached = fieldCache.get(base);
    if (cached) return cached;
    const noise = CountyModel.noiseField(CountyModel.mix(base.key ^ 0x534f494c));
    const field = new Float32Array(w*h);
    const mean = 55 + (regionalOffset[base.type] || 0);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const u = .8*x - .6*y, v = .6*x + .8*y;
      field[y*w+x] = mean + 26*noise(u/188,v/188,1) + 14*noise(x/61,y/61,2)
        + 6*noise(u/18,v/18,3) + 3*noise(x/5,y/5,4);
    }
    fieldCache.set(base,field);
    return field;
  }

  // Two-pass chamfer distances in thirds of a grid cell. A one-cell border
  // prevents influences wrapping across the left and right map edges.
  function distances(water, w, h, marine) {
    const stride = w+2, d = new Uint8Array((h+2)*stride).fill(255);
    for (let y = 0, i = 0; y < h; y++) {
      let p = (y+1)*stride + 1;
      for (let x = 0; x < w; x++, p++, i++) {
        const k = water[i];
        // Lake banks have a smaller alluvial bonus than river floodplains.
        const source = marine ? (k === 1 ? 0 : 255) : (k === 3 ? 0 : k === 2 ? 24 : 255);
        d[p] = Math.min(source, d[p-1]+3, d[p-stride]+3, d[p-stride-1]+4, d[p-stride+1]+4);
      }
    }
    for (let y = h; y > 0; y--) {
      const end = y*stride;
      for (let p = end+w; p > end; p--)
        d[p] = Math.min(d[p], d[p+1]+3, d[p+stride]+3, d[p+stride-1]+4, d[p+stride+1]+4);
    }
    return d;
  }

  function create(base, {width:w, height:h, elevation:z, water}) {
    const field = parentMaterial(base,w,h);
    const fresh = distances(water,w,h,false);
    const sea = water.includes(1) ? distances(water,w,h,true) : null;
    const scores = new Uint8Array(w*h);
    // The stored elevation under water is the bed. Its depth must not
    // create an artificial ring of steep, infertile soil on a flat bank.
    const land = (i, fallback) => water[i] ? fallback : z[i];
    for (let y = 0, i = 0; y < h; y++) {
      let p = (y+1)*(w+2) + 1;
      const north = Math.min(y,4)*w, south = Math.min(h-y-1,4)*w;
      const dy = Math.min(y,h-y-1,14)*w;
      for (let x = 0; x < w; x++, p++, i++) {
        if (water[i]) { scores[i] = 255; continue; }
        // Measure slope across ~800 m and the valley floor relative to the
        // surrounding ~2.8 km. Steep land retains less river sediment.
        const e = z[i];
        const gx = land(i+Math.min(w-x-1,4),e) - land(i-Math.min(x,4),e);
        const gy = land(i+south,e) - land(i-north,e);
        const steep = clamp(Math.sqrt(gx*gx+gy*gy)/210);
        const dx = Math.min(x,w-x-1,14);
        const valley = (land(i+dx,e)+land(i-dx,e)+land(i+dy,e)+land(i-dy,e))*.25 - e;
        const relief = Math.max(-1, Math.min(1, valley/45));
        const alluvium = clamp(1 - fresh[p]/110);
        const salt = sea ? clamp(1 - sea[p]/55) : 0;
        const altitude = clamp((e-200)/2100);
        const score = field[i] + (23*alluvium*alluvium + 10*relief)*(1-steep)
          - 22*steep - 39*altitude - 30*salt*salt;
        scores[i] = Math.max(0, Math.min(100, Math.round(score)));
      }
    }
    return scores;
  }

  globalThis.CountySoil = {create};
})();
