// PC1 and PC2 are portable map recipes. Legacy codes keep their original geography.
(() => {
  'use strict';

  const width = 1280, height = 896, size = width * height;
  const keys = ['rivers', 'lakes', 'hills', 'ocean'];
  const types = Object.freeze({
    CO: 'Coastal', PL: 'Plains', MT: 'Mountains', RH: 'Rolling Hills',
    GL: 'Great Lakes', RV: 'River Valley', AR: 'Archipelago', MX: 'Mixed'
  });
  const hasOcean = type => type === undefined || type === 'CO' || type === 'AR' || type === 'MX';
  const clamp = v => Math.max(0, Math.min(1, v));
  const smooth = v => (v = clamp(v), v * v * (3 - 2 * v));

  function parse(code) {
    if (typeof code !== 'string') return null;
    let text = code.trim().toUpperCase();
    if (/^\d{6}$/.test(text)) text = 'PC1-' + text + '-50-50-50-50';
    if (/^PC2-[A-Z]{2}-\d{6}(-(?:\d{1,2}|100)){4}-(?:0[4-9]|1[0-6])$/.test(text)) {
      const [, type, seed, ...values] = text.split('-');
      if (!types[type]) return null;
      const settings = { type, seed };
      keys.forEach((k, i) => settings[k] = Number(values[i]));
      if (!hasOcean(type)) settings.ocean = 50;
      settings.counties = Number(values[4]);
      return settings;
    }
    if (!/^PC1-\d{6}(-(?:\d{1,2}|100)){4}$/.test(text)) return null;
    const [, seed, ...values] = text.split('-');
    const settings = { seed };
    keys.forEach((k, i) => settings[k] = Number(values[i]));
    return settings;
  }

  function format(s) {
    if (s.type !== undefined) {
      const sliders = [s.rivers, s.lakes, s.hills, hasOcean(s.type) ? s.ocean : 50, s.counties ?? 8];
      return ['PC2', s.type, s.seed, ...sliders.map(n => String(n).padStart(2, '0'))].join('-');
    }
    return ['PC1', s.seed, ...keys.map(k => String(s[k]).padStart(2, '0'))].join('-');
  }

  // Only specified JS integer and arithmetic operations. Avoid engine-dependent
  // trigonometry, external randomness, device-dependent resolution and unstable ties.
  function mix(x) {
    x = Math.imul(x ^ (x >>> 16), 0x7feb352d);
    x = Math.imul(x ^ (x >>> 15), 0x846ca68b);
    return (x ^ (x >>> 16)) >>> 0;
  }

  function noiseField(seed) {
    const grid = new Float32Array(512 * 512);
    for (let i = 0; i < grid.length; i++) grid[i] = mix(i ^ seed) / 2147483648 - 1;
    return function noise(x, y, salt) {
      const ix = Math.floor(x), iy = Math.floor(y);
      const u = x - ix, v = y - iy;
      const a = u * u * (3 - 2 * u), b = v * v * (3 - 2 * v);
      const x0 = (ix + salt * 73) & 511, x1 = (x0 + 1) & 511;
      const y0 = ((iy + salt * 41) & 511) << 9, y1 = (y0 + 512) & 262143;
      return (grid[y0 + x0] * (1 - a) + grid[y0 + x1] * a) * (1 - b)
        + (grid[y1 + x0] * (1 - a) + grid[y1 + x1] * a) * b;
    };
  }

  // A glacial basin and an island chain use opposite sides of the same
  // irregular shoreline. Each ellipse is sampled in warped map coordinates.
  function shoreShapes(type, key) {
    const random = n => mix(key + n) / 4294967296;
    const shapes = [];
    if (type === 'AR') {
      // Vary the island sizes and reject centers already inside another island.
      for (let j = 0; shapes.length < 14 && j < 100; j++) {
        const k = 60 + j*5;
        const x = width*(.045 + .91*random(k)), y = height*(.045 + .91*random(k+1));
        const rx = 58 + 124*random(k+2), ry = 58 + 115*random(k+3);
        if (shapes.some(s => (x-s.x)**2 + (y-s.y)**2 < ((rx+ry+s.rx+s.ry)*.425)**2)) continue;
        shapes.push({x,y,rx,ry,skew:1.4*random(k+4)-.7});
      }
    } else if (type === 'GL') {
      const side = random(60) < .5 ? 1 : -1;
      const tilt = random(61)*1.2 - .6;
      shapes.push(
        {x: width*(.5+side*.29), y: height*(.25+random(62)*.5),
          rx: 240+random(63)*75, ry: 193+random(64)*115, skew: tilt},
        {x: width*(.5-side*.23), y: height*(.18+random(65)*.64),
          rx: 145+random(66)*75, ry: 100+random(67)*80, skew: tilt*.5}
      );
    }
    return (x,y) => {
      let distance = 6;
      for (const s of shapes) {
        const u = (x-s.x + (y-s.y)*s.skew)/s.rx, v = (y-s.y)/s.ry;
        distance = Math.min(distance,u*u+v*v);
      }
      return distance;
    };
  }

  // An upstream catchment outside the map supplies the valley's main stem.
  // Limit the lateral step so the channel remains connected across every row.
  function riverProfile(key, noise) {
    const vertical = (key & 1) === 0;
    const length = vertical ? height : width, span = vertical ? width : height;
    const center = new Float64Array(length), radius = new Float64Array(length);
    const drift = mix(key+66)/4294967296 - .5;
    for (let j = 0; j < length; j++) {
      const bend = span*(.5+drift*(j/length-.5)*.75) + 117*noise(j/301,0,50)
        + 43*noise(j/101,0,51) + 14*noise(j/37,0,52) + 3*noise(j/11,0,53);
      center[j] = j ? Math.min(center[j-1]+1.3, Math.max(center[j-1]-1.3,bend)) : bend;
      radius[j] = 3.35 + 1.1*noise(j/50,0,54);
    }
    return {vertical, length, center, radius, trunk: new Uint8Array(size)};
  }

  function landforms(key, type) {
    const noise = noiseField(key);
    const shore = shoreShapes(type, key);
    const valley = type === 'RV' ? riverProfile(key,noise) : null;
    const bed = new Uint16Array(size), cover = new Float32Array(size);
    const dx = (mix(key + 1) & 1) ? 1 : -1;
    const dy = (mix(key + 2) / 2147483648 - 1) * 1.25;
    for (let i = 0; i < size; i++) {
      const x = i % width, y = (i / width) | 0;
      // Warp the survey coordinates. Rotate each octave to avoid axial ridges.
      const a = (x * .8 - y * .6), b = (y * .8 + x * .6);
      const u = x + 96 * noise(a/255,b/255,1) + 21 * noise(x/67,y/67,2) + 5 * noise(a/17,b/17,3);
      const v = y + 96 * noise(a/255,b/255,4) + 21 * noise(x/67,y/67,5) + 5 * noise(a/17,b/17,6);
      const p = .6*u + .8*v, q = .8*u - .6*v;
      const fine = noise(p/29,q/29,14) + .52*noise(u/13,v/13,15)
        + .25*noise(a/6,b/6,16) + .12*noise(x/2.9,y/2.9,17);
      const shelf = dx*(x/width-.5) + dy*(y/height-.5) + .5*noise(p/495,q/495,7)
        + .26*noise(u/226,v/226,8) + .135*noise(p/98,q/98,9) + .065*fine;
      const range = smooth(.22 + .78*shelf + .61*noise(p/260,q/260,10) + .21*noise(u/102,v/102,11));
      let ridge = 0, weight = 1, amp = .53, rx = u/132, ry = v/132;
      for (let j = 0; j < 7; j++) {
        const bump = 1 - Math.abs(noise(rx,ry,20+j));
        const signal = bump * bump * weight;
        ridge += amp * signal;
        weight = clamp(.18 + 1.8 * signal);
        amp *= .55;
        const next = rx*1.64 - ry*1.23;
        ry = rx*1.23 + ry*1.64;
        rx = next;
      }
      let h;
      if (type === 'PL') {
        // A shallow regional grade punctuated by low terraces and kettle ponds.
        const bench = smooth(.46 + .95*noise(p/220,q/220,40));
        h = 154 + 79*shelf + 23*bench + 9*noise(u/86,v/86,41) + 4*fine;
      } else if (type === 'RH') {
        const downs = noise(p/155,q/155,40) + .42*noise(u/63,v/63,41);
        h = 118 + 116*shelf + 196*smooth(.48 + .57*downs) + 238*ridge + 19*fine;
      } else if (type === 'MT') {
        // Broad foothills separate long mountain belts and leave buildable passes.
        const belt = smooth(.49 + .88*noise(p/381,q/183,40) + .31*noise(u/151,v/151,41));
        h = 333 + 277*shelf + (184 + 1930*ridge)*belt + (15+26*belt)*fine;
      } else if (type === 'RV') {
        const j = valley.vertical ? y : x;
        const along = (key & 2) ? j : valley.length-1-j;
        const dist = Math.abs((valley.vertical ? x : y) - valley.center[j]);
        const floodplain = 62 + 32*noise(p/210,q/210,40) + 17*noise(u/85,v/85,41);
        const bluff = smooth((dist-floodplain)/160);
        const datum = 43 + along*.104;
        const channel = dist <= valley.radius[j];
        if (channel) valley.trunk[i] = 1;
        h = channel ? datum : datum + 9 + dist*.087 + 3*fine +
          bluff*(92 + (330+920*range)*ridge + 125*noise(p/105,q/105,42) + 16*fine);
      } else if (type === 'GL') {
        const rim = shore(u,v) - 1 + .42*noise(p/102,q/102,40) + .18*fine
          + .25*noise(u/183,v/183,41);
        // Carve deep freshwater basins into a low, gently rolling plateau.
        h = 154 + Math.min(86,rim*121) +
          smooth(rim/.9)*(52*shelf + 35*ridge + 10*fine + 220*range*range);
      } else if (type === 'AR') {
        const core = 1 - shore(.2*x+.8*u,.2*y+.8*v) +
          .57*noise(p/108,q/108,40) + .35*noise(u/43,v/43,41) + .19*fine;
        h = 103*core + smooth(core)*(55 + 820*ridge*(.35+.65*range));
      } else if (type === 'MX') {
        const foothills = smooth(.31 + .36*shelf + .82*noise(p/350,q/310,40));
        const cliffs = smooth(.41 + .75*noise(u/166,v/166,41));
        h = 181*shelf + (5+12*foothills)*fine + foothills*foothills*
          (127 + 164*ridge + 1970*cliffs*ridge);
      } else {
        h = shelf * 345 + range * range * (200 + 2390 * ridge) + (12 + 40*range)*fine;
      }
      if (!hasOcean(type) && type !== 'GL') h = Math.max(18,h);
      bed[i] = Math.max(1, Math.min(64000, Math.round(16000 + h*16)));
      cover[i] = noise(u/145,v/145,32)*.58 + noise(p/40,q/40,33)*.34
        + noise(x/11,y/11,34)*.18 + noise(a/4,b/4,35)*.10;
      if (type === 'PL') cover[i] -= .20;
    }
    return {bed, cover, trunk:valley?.trunk};
  }

  // A priority flood from the boundary gives each cell a spill height and
  // a path to an outlet. FIFO buckets make ties deterministic on flat basins.
  const offsets = [-width, 1, width, -1, 1-width, width+1, width-1, -width-1];
  function drainage(bed, key, type, trunk) {
    const resistanceNoise = type !== undefined && type !== 'CO' && noiseField(key);
    const lakeSurface = type === 'GL' ? 16000 + 185*16 : 0;
    const head = new Int32Array(65536).fill(-1), tail = new Int32Array(65536);
    const next = new Int32Array(size).fill(-1), order = new Int32Array(size);
    const spill = new Uint16Array(size), downstream = new Int32Array(size).fill(-1);
    function add(i, h) {
      spill[i] = h;
      if (head[h] === -1) head[h] = i;
      else next[tail[h]] = i;
      tail[h] = i;
    }
    for (let i = 0; i < size; i++) {
      // Start inside the deepest, permanent part of each lake so tributaries
      // reach the water even with the Lakes control at its minimum.
      if (bed[i] <= lakeSurface - 56*16) add(i, lakeSurface);
      else if (i < width || i >= size-width || i % width === 0 || i % width === width-1)
        add(i, Math.max(bed[i], lakeSurface));
    }
    let count = 0;
    for (let h = 1; h < head.length; h++) {
      for (let i = head[h]; i !== -1; i = next[i]) {
        order[count++] = i;
        const x = i % width;
        let slope = 0;
        for (let j = 0; j < 8; j++) {
          const n = i + offsets[j];
          if (n < 0 || n >= size || Math.abs(n % width - x) > 1) continue;
          if (!spill[n]) {
            const jitter = mix(n ^ key);
            let step = (j < 4 ? 1 : 2) + (jitter & 3);
            if (resistanceNoise) {
              // Correlated drainage costs keep routes across flats from
              // forming straight spokes in the eight compass directions.
              const resistance = resistanceNoise((n%width)/21,(n/width|0)/21,74);
              step = trunk?.[n] ? 1 : 1 + (jitter & 1) + Math.floor(10*resistance*resistance);
            }
            add(n, Math.min(65535, Math.max(bed[n], h + step)));
            downstream[n] = i;
          } else {
            const drop = (h - spill[n]) * (j < 4 ? 1 : .7071);
            if (drop > slope) { downstream[i] = n; slope = drop; }
          }
        }
      }
    }
    const flow = new Uint32Array(size).fill(1);
    for (let k = size - 1; k >= 0; k--) {
      const i = order[k], d = downstream[i];
      if (d !== -1) flow[d] += flow[i];
    }
    return { spill, order, flow };
  }

  // A fixed depth would flood shallow plains or turn a mountain pass into a
  // giant lake. Sample each region's available depressions once, then adjust
  // their fill threshold without moving the underlying watersheds.
  function lakeLevels(type,key,bed,spill,sea) {
    const share = {PL:.016, MT:.021, RH:.03, AR:.004, RV:.021, MX:.032}[type];
    if (!share) return null;
    const histogram = new Uint32Array(65536);
    for (let i = 0; i < size; i++) {
      if (spill[i] <= sea || bed[i] >= spill[i]) continue;
      const depth = (spill[i]-bed[i]) / (1+3*smooth((spill[i]-16000)/10400));
      histogram[Math.floor(depth)]++;
    }
    const target = size * share * (.67 + .66*mix(key+29)/4294967296);
    const levels = new Float32Array(101);
    let bin = histogram.length-1, count = 0;
    for (let v = 0; v <= 100; v++) {
      while (bin > 16 && count < target*(.3+.014*v)) count += histogram[bin--];
      levels[v] = (bin+1)/16;
    }
    return levels;
  }

  function create(seed, type) {
    if (!/^\d{6}$/.test(seed)) throw new Error('Expected six seed digits.');
    if (type !== undefined && !Object.hasOwn(types,type)) throw new Error('Unknown landscape type.');
    const key = mix(Number(seed) + 1729);
    const {bed, cover, trunk} = landforms(key,type);
    const {spill, order, flow} = drainage(bed,key,type,trunk);
    if (trunk) for (let i=0; i<size; i++) if (trunk[i]) flow[i] += 65000;
    const tide = mix(key + 12) / 4294967296;
    const seaFraction = type === 'AR' ? .54+.08*tide : type === 'MX' ? .1+.12*tide : .14+.26*tide;
    const sea = Uint16Array.from({ length: 101 }, (_, v) =>
      hasOcean(type) ? spill[order[Math.floor(size * (seaFraction + .00085 * (v - 50)))]] : 16000);
    const lakes = lakeLevels(type,key,bed,spill,sea[50]);
    return {seed, type, key, bed, cover, spill, flow, sea, lakes};
  }

  function generate(base, s) {
    if (base.seed !== s.seed || base.type !== s.type) throw new Error('Mismatched region seed or type.');
    const {bed, spill, flow} = base;
    const sea = base.sea[s.ocean];
    const relief = 1 + (s.hills - 50) * .0045;
    const threshold = 550 + (100 - s.rivers) * (100 - s.rivers) * .44;
    const lakeDepth = base.lakes ? base.lakes[s.lakes] : (49 - .32*s.lakes) * (base.type === 'GL' ? .58 : 1);
    const elevation = new Float32Array(size), water = new Uint8Array(size);
    for (let i = 0; i < size; i++) {
      const ground = (spill[i] - sea) / 16;
      const depth = (spill[i] - bed[i]) / 16;
      const ocean = ground <= 0;
      const basin = depth - lakeDepth * (1 + 3*smooth((spill[i]-16000)/10400));
      const lake = !ocean && basin > 0;
      const river = !ocean && !lake && flow[i] >= threshold;
      water[i] = ocean ? 1 : lake ? 2 : river ? 3 : 0;
      const h = ground * relief;
      elevation[i] = ocean ? Math.max(-1024, ground - depth) :
        lake ? h - basin*.65 : river ? h - 2.5 : h;
    }
    // Trunk rivers occupy a wider bed than their tributaries.
    for (let i = 0; i < size; i++) {
      if (water[i] !== 3 || flow[i] < 9800) continue;
      const banks = flow[i] > 32000 ? 8 : 4;
      for (let k = 0; k < banks; k++) {
        const n = i + offsets[k];
        if (water[n] !== 0 || Math.abs(i % width - n % width) > 1) continue;
        water[n] = 3;
        elevation[n] = Math.min(elevation[n], elevation[i]);
      }
    }
    return {width, height, elevation, water};
  }

  globalThis.CountyModel = {parse, format, create, generate, mix, width, height, types, hasOcean, noiseField};
  if (typeof module !== 'undefined' && module.exports) module.exports = globalThis.CountyModel;
})();
