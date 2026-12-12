// Analysis data is independent of the view. One ID raster drives selection,
// statistics, labels, vector boundaries and export for both comparison panes.
(() => {
  'use strict';

  // Trace each shared edge once. Split at junctions to keep neighboring lines
  // connected when simplifying the stair steps from the survey grid.
  function trace({width:w,height:h,water},ids) {
    const stride = w+1, edges = new Map();
    function link(a,b) {
      if (!edges.has(a)) edges.set(a,[]);
      if (!edges.has(b)) edges.set(b,[]);
      edges.get(a).push(b);
      edges.get(b).push(a);
    }
    for (let y=0,i=0; y<h; y++) for (let x=0; x<w; x++,i++) {
      const p = i+y;
      if (x && ids[i] !== ids[i-1] && !(water[i]===1 && water[i-1]===1)) link(p,p+stride);
      if (y && ids[i] !== ids[i-w] && !(water[i]===1 && water[i-w]===1)) link(p,p+1);
    }
    function reduce(points,a,b,path) {
      const p = points[a], q = points[b];
      const x = p % stride, y = p/stride|0;
      const dx = q%stride-x, dy = (q/stride|0)-y;
      const length2 = dx*dx+dy*dy;
      let split = -1, dist = 1.55;
      for (let i=a+1; i<b; i++) {
        const t = points[i];
        const u = t%stride-x, v = (t/stride|0)-y;
        const r = Math.max(0,Math.min(1,(u*dx+v*dy)/(length2||1)));
        const d = (u-r*dx)**2 + (v-r*dy)**2;
        if (d>dist) {split=i;dist=d;}
      }
      if (split === -1) path.push('L'+q%stride+' '+(q/stride|0));
      else {reduce(points,a,split,path);reduce(points,split,b,path);}
    }
    const path = [];
    function walk(a) {
      const points = [a];
      let p = a;
      do {
        const q = edges.get(p).pop(), remaining = edges.get(q);
        remaining.splice(remaining.indexOf(p),1);
        points.push(q);
        p = q;
      } while (edges.get(p).length===1 && !ends.has(p));
      path.push('M'+a%stride+' '+(a/stride|0));
      reduce(points,0,points.length-1,path);
    }
    const ends = new Set();
    for (const [p,other] of edges) if (other.length !== 2) ends.add(p);
    for (const p of ends) while (edges.get(p).length) walk(p);
    for (const [p,other] of edges) if (other.length) walk(p); // closed loops
    return path.join('');
  }

  function analyze(map,borders,scores) {
    const {width:w,height:h,water} = map;
    const {ids,names} = borders;
    const districts = Array.from({length:names.length-1}, (_,k) =>
      ({id:k+1,name:names[k+1],land:0,rich:0,sum:0,x:0,y:0}));
    let total=0, dry=0;
    for (let i=0; i<water.length; i++) {
      if (water[i]) continue;
      const county = districts[ids[i]-1];
      county.land++;
      county.sum += scores[i];
      if (scores[i]>=70) county.rich++;
      county.x += i%w;
      county.y += i/w|0;
      total += scores[i]; dry++;
    }
    for (const d of districts) {
      const n = d.land || 1;
      d.x /= n; d.y /= n;
      d.mean = d.land ? Math.round(d.sum/n) : null;
      d.area = Math.round(d.land*10/256)/10;
      d.richPercent = Math.round(d.rich*100/n);
    }
    // Pick a label on land near the centroid with space on either side.
    const best = new Float64Array(districts.length).fill(-Infinity);
    const pos = new Int32Array(districts.length);
    for (let i=0; i<water.length; i++) {
      if (water[i]) continue;
      const k=ids[i]-1, d=districts[k], x=i%w, y=i/w|0;
      if (best[k]!==-Infinity && ((x&3) || (y&3))) continue;
      let score = -Math.abs(x-d.x)-Math.abs(y-d.y);
      for (let dx=-64; dx<=64; dx+=16) {
        if (x+dx<0 || x+dx>=w || ids[i+dx]!==d.id) score-=32;
        else if (water[i+dx]===1 || water[i+dx]===2) score-=16;
      }
      if (score>best[k]) {best[k]=score;pos[k]=i;}
    }
    for (const d of districts) {
      const p = pos[d.id-1];
      d.x=p%w; d.y=p/w|0;
    }
    return {districts,average:dry?Math.round(total/dry):null,path:trace(map,ids)};
  }

  const stops = [[158,67,38],[222,146,72],[248,220,129],[166,194,91],[66,150,86],[13,86,71]];
  const ramp = Array.from({length:101},(_,value) => {
    const i = Math.min(4,Math.floor(value/20)), f = value/20-i;
    return stops[i].map((c,j) => c*(1-f)+stops[i+1][j]*f);
  });
  function tint(pixels,scores,amount=.78) {
    const out = pixels.slice();
    for (let i=0; i<scores.length; i++) {
      if (scores[i]===255) continue;
      const c = ramp[scores[i]], p=i*4;
      for (let j=0; j<3; j++) out[p+j] = pixels[p+j]*(1-amount)+c[j]*amount;
    }
    return out;
  }
  globalThis.CountyOverlays = {analyze,tint,stops};
})();
