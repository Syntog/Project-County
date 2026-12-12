// Render the same north-up grid for the interactive preview and full-size PNG.
(() => {
  'use strict';
  const {mix} = CountyModel;
  const clamp = x => Math.max(0, Math.min(1, x));

  function render(base, map, layer = 'terrain') {
    const {width: w, height: h, elevation: z, water} = map;
    const {cover, flow, key, spill, bed} = base;
    const pixels = new Uint8ClampedArray(w*h*4);
    const counts = [0, 0, 0, 0];
    let peak = 0, buildable = 0;
    for (let i = 0; i < z.length; i++) {
      const x = i % w, y = (i / w) | 0, e = z[i];
      const kind = water[i];
      counts[kind]++;
      if (e > z[peak]) peak = i;
      const l = i - (x > 0), r = i + (x < w-1);
      const t = i - (y > 0 ? w : 0), b = i + (y < h-1 ? w : 0);
      const grain = mix(key ^ i) / 4294967296 - .5;
      const p = i * 4;
      let red, green, blue;
      if (kind) {
        const edge = !water[l] || !water[r] || !water[t] || !water[b];
        const d = kind === 1 ? -e : Math.min(130,(spill[i] - bed[i]) / 25);
        const shallow = 1 / (1 + d * .022);
        const shelf = clamp(1 - d / 225);
        const light = kind === 3 ? 0 : edge ? 29 : 0;
        const texture = 6*grain + cover[i]*4 + light;
        red = 31 + 75*shallow + 12*shelf + texture;
        green = 78 + 88*shallow + 29*shelf + texture;
        blue = 112 + 61*shallow + 16*shelf + texture;
        if (kind === 3) {
          const brook = 1 / (1 + flow[i]/2500);
          red = 38 + 53*brook;
          green = 116 + 30*brook;
          blue = 151 + 12*brook;
        }
      } else {
        const gx = z[r]-z[l], gy = z[b]-z[t];
        const grade = Math.sqrt(gx*gx + gy*gy) / 201.168;
        const suitable = grade < .08 && e >= 4 && e < 1600;
        if (suitable) buildable++;
        const dx = Math.min(x,w-x-1,4), dy = Math.min(y,h-y-1,4) * w;
        const slope = (gx + gy*.8)*.012 + (z[i+dx]-z[i-dx]+(z[i+dy]-z[i-dy])*.8)*.0035;
        const shade = slope / Math.sqrt(1 + slope*slope);
        const sun = 1 + shade*.36 - clamp(grade)*.1;
        if (layer === 'elevation') {
          const low = clamp(e/450), high = clamp((e-450)/1250), ice = clamp((e-1700)/850);
          red = (104 + low*129 - high*57 + ice*75) * sun;
          green = (159 + low*50 - high*96 + ice*132) * sun;
          blue = (124 + low*21 - high*52 + ice*147) * sun;
        } else if (layer === 'buildable') {
          const k = suitable ? 1 : 0;
          red = (185 - k*84) * sun;
          green = (176 + k*3) * sun;
          blue = (151 - k*43) * sun;
        } else {
          const meadow = clamp(.48 + cover[i]*.83);
          const forest = clamp(.19 + .0016*e + 2.6*cover[i] + .45*grain)
            * clamp((1550-e)/560) * clamp((1.4-grade)*1.4);
          const rock = clamp((e-820)/720 + grade*.48 + cover[i]*.27);
          const snow = clamp((e-1490)/540 - grade*.27 + .18*cover[i]);
          const grit = grain * (11 + 20*forest + 10*rock) - cover[i]*8;
          const tint = (227 - meadow*49 - 106*forest) * (1-rock) + 172*rock;
          red   = ((1-snow)*tint + 248*snow + grit) * sun;
          green = ((1-snow)*((219 - meadow*13 - 85*forest)*(1-rock)+159*rock)+247*snow+grit) * sun;
          blue  = ((1-snow)*((157 - meadow*20 - 49*forest)*(1-rock)+136*rock)+241*snow+grit) * sun;
          blue += Math.max(0, -shade) * (10 + 19*rock);
          if (water[l] === 1 || water[r] === 1 || water[t] === 1 || water[b] === 1) {
            red = 248; green = 239; blue = 191;
          } else if (water[l] === 3 || water[r] === 3 || water[t] === 3 || water[b] === 3) {
            red = red*.74 + 10; green = green*.74 + 34; blue = blue*.74 + 41;
          }
        }
      }
      pixels[p] = red; pixels[p+1] = green; pixels[p+2] = blue; pixels[p+3] = 255;
    }
    return {pixels, counts, peak, buildable};
  }

  // Place landmarks once, using only the base geography. Sample the tidal
  // extremes so names stay anchored while the player adjusts the shoreline.
  function locate({spill,bed,sea,cover,type}) {
    const {width:w, height:h} = CountyModel;
    const points = [];
    let highest = sea[50]+1200*16, summit = -1;
    for (let y = 144; y < h-95; y+=3) for (let x = 130; x < w-130; x+=3) {
      const i = y*w+x;
      if (bed[i] > highest) { highest = bed[i]; summit = i; }
    }
    if (summit >= 0) points.push({x:summit%w, y:(summit/w|0)-14, kind:'summit'});
    for (const kind of [type==='GL'?'lake':'sea','valley','forest']) {
      let best = .56, point;
      for (let y = 154; y < h-118; y+=20) for (let x = 132; x < w-130; x+=20) {
        if (points.some(p => (x-p.x)**2 + (y-p.y)**2*1.9 < 275**2)) continue;
        let score = 0;
        for (let v = -48; v <= 48; v+=16) for (let u = -96; u <= 96; u+=16) {
          const i = (y+v)*w+x+u;
          if (kind === 'sea') score += spill[i] <= sea[0] ? 1 : 0;
          else if (kind==='lake') score += bed[i]<16000+135*16 ? 1:0;
          else if (spill[i] > sea[100] && spill[i]-bed[i] < 17*16) {
            const e = (spill[i]-sea[50])/16;
            const trees = .19 + .0016*e + 2.6*cover[i];
            if (kind === 'valley') score += e < 250 && trees < .53 ? 1 : 0;
            else score += e < 1150 && trees > .73 ? 1 : 0;
          }
        }
        score = score / 91 - .12*((x/w-.5)**2 + (y/h-.5)**2);
        if (score > best) {best = score; point = {x,y,kind};}
      }
      if (point) points.push(point);
    }
    return points;
  }

  globalThis.CountyRender = { render, locate };
})();
