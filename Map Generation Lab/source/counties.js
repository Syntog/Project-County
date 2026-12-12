// County lines are surveyed on the original landscape, including the ground
// below water. Changing the water level can reveal a border, never move it.
(() => {
  'use strict';
  const {mix} = CountyModel;
  const places = [
    'Ashford', 'Benton', 'Carroll', 'Cedar', 'Clinton', 'Clay', 'Columbia', 'Crawford',
    'Dawson', 'Douglas', 'Elk', 'Fayette', 'Franklin', 'Fulton', 'Grant', 'Greene',
    'Hardin', 'Harrison', 'Hickory', 'Holt', 'Jackson', 'Jasper', 'Jefferson', 'Knox',
    'Laurel', 'Lawrence', 'Lewis', 'Lincoln', 'Logan', 'Madison', 'Marion', 'Mercer',
    'Monroe', 'Morgan', 'Newton', 'Oakland', 'Perry', 'Pike', 'Polk', 'Putnam',
    'Randolph', 'Saline', 'Shelby', 'Summit', 'Union', 'Warren', 'Wayne', 'Wood'
  ];

  function create(base, originalMap, count) {
    if (!Number.isInteger(count) || count < 4 || count > 16) throw new RangeError('Expected 4–16 counties.');
    const {width: w, height: h, water, elevation} = originalMap;
    const {key, type, flow} = base;
    const ids = new Uint8Array(w * h).fill(1);
    const pool = places.slice(), names = [''];
    for (let id = 1; id <= count; id++) names.push(pool.splice(mix(key ^ id) % pool.length, 1)[0]);

    // Balance dry acres, so a large bay or lake does not get a county of its own.
    // Use the middle 90% of the land to choose the long axis, ignoring outlying islands.
    function divide(id, parts, x0, x1, y0, y1) {
      if (parts === 1) return;
      const cols = new Uint32Array(w), rows = new Uint32Array(h);
      let area = 0;
      for (let pass = 0; pass < 2 && !area; pass++) {
        for (let y = y0; y < y1; y += 4) for (let x = x0; x < x1; x += 4) {
          const i = y * w + x;
          if (ids[i] === id && (!water[i] || pass)) { cols[x]++; rows[y]++; area++; }
        }
      }
      function quantile(hist, fraction) {
        let remaining = area * fraction;
        for (let i = 0; i < hist.length; i++) if ((remaining -= hist[i]) < 0) return i;
      }
      const span = hist => quantile(hist, .95) - quantile(hist, .05);
      const seed = mix(key ^ (id * 257 + parts));
      const vertical = span(cols) * (.87 + (seed & 255) / 960) > span(rows);
      const hist = vertical ? cols : rows;
      const left = (parts + ((seed >>> 8) & 1)) >> 1;
      const target = left / parts + (((seed >>> 9) & 255) - 128) / 2600;
      const center = quantile(hist, target);
      const slack = .34 * Math.min(target, 1 - target);
      const lo = Math.max(center - 90, quantile(hist, target - slack));
      const hi = Math.min(center + 90, quantile(hist, target + slack));
      const line = route(vertical, lo, hi, center, seed, vertical ? y0 : x0, vertical ? y1 : x1);
      for (let y = y0; y < y1; y++) {
        const start = vertical ? line[y] : x0;
        for (let x = start; x < x1; x++) {
          const i = y * w + x;
          if (ids[i] === id && (vertical || y >= line[x])) ids[i] = id + left;
        }
      }
      divide(id, left, x0, vertical ? hi : x1, y0, vertical ? y1 : hi);
      divide(id + left, parts - left, vertical ? lo : x0, x1, vertical ? y0 : lo, y1);
    }

    // Find a low-cost path through a narrow band around each surveyed line.
    // Straight runs win on flat land. Following a ridge or large river can
    // justify a detour. Each row keeps its predecessor for a single traceback.
    function route(vertical, lo, hi, center, seed, start, end) {
      const strength = ({PL: 0, MT: 1, RH: .7, RV: .65, GL: .4, CO: .55, AR: .45})[type || 'CO'] ?? .6;
      const line = new Uint16Array(end);
      const span = hi - lo + 1, step = vertical ? 1 : w;
      const moves = new Int8Array(span * end);
      let previous = new Float64Array(span), next = new Float64Array(span);
      const wander = k => mix(seed + k) / 2147483648 - 1;
      const radius = Math.max(8, span * .5);
      const bend = .58 - strength * .34;
      for (let v = start; v < end; v++) {
        const k = v >> 7, t = (v & 127) / 128;
        const aim = center + strength * radius * .62 * (wander(k) * (1 - t) + wander(k + 1) * t);
        let i = vertical ? v * w + lo : lo * w + v;
        for (let j = 0; j < span; j++, i += step) {
          const u = j + lo;
          const reach = Math.min(14, u, (vertical ? w : h) - u - 1) * step;
          const prominence = elevation[i] - .5 * (elevation[i - reach] + elevation[i + reach]);
          const ridge = strength * Math.max(0, Math.min(1.2, prominence / 42));
          // A plains survey stays straight past minor tributaries.
          const trunk = type !== 'PL' || flow[i] >= 16000;
          const river = water[i] === 3 && trunk ? Math.min(6, .55 + flow[i] / 4500) : 0;
          let from = j, cost = previous[j];
          if (j > 0 && previous[j - 1] + bend < cost) { from = j - 1; cost = previous[from] + bend; }
          if (j + 1 < span && previous[j + 1] + bend < cost) { from = j + 1; cost = previous[from] + bend; }
          moves[v * span + j] = from - j;
          next[j] = cost + ((u - aim) / radius) ** 2 - ridge - river;
        }
        [previous, next] = [next, previous];
      }
      let j = 0;
      for (let p = 1; p < span; p++) if (previous[p] < previous[j]) j = p;
      for (let v = end - 1; v >= start; v--) {
        line[v] = lo + j;
        j += moves[v * span + j];
      }
      return line;
    }

    divide(1, count, 0, w, 0, h);
    connect(ids, w, count);
    return {ids, names};
  }

  // Two diagonal borders at a junction can leave slivers connected only at
  // their corners. Keep each county's largest four-connected component, then
  // extend the surrounding counties into any gaps one pixel at a time.
  function connect(ids, w, count) {
    const queue = new Int32Array(ids.length);
    const main = new Int32Array(count + 1), size = new Int32Array(count + 1);
    let head = 0, tail = 0, id;
    function add(i) {
      if (ids[i] === id) {
        ids[i] = 0;
        queue[tail++] = i;
      }
    }
    for (let i = 0; i < ids.length; i++) {
      if (!ids[i]) continue;
      id = ids[i];
      const start = tail;
      add(i);
      while (head < tail) {
        const p = queue[head++], x = p % w;
        if (x) add(p - 1);
        if (x < w - 1) add(p + 1);
        add(p - w);
        add(p + w);
      }
      if (tail - start > size[id]) {
        size[id] = tail - start;
        main[id] = start;
      }
    }
    for (id = 1; id <= count; id++) {
      for (let j = main[id]; j < main[id] + size[id]; j++) ids[queue[j]] = id;
    }
    let remaining = 0;
    for (let i = 0; i < ids.length; i++) if (!ids[i]) queue[remaining++] = i;
    while (remaining) {
      let deferred = 0;
      for (let j = 0; j < remaining; j++) {
        const p = queue[j], x = p % w;
        ids[p] = (x && ids[p - 1]) || (x < w - 1 && ids[p + 1]) || ids[p - w] || ids[p + w] || 0;
        if (!ids[p]) queue[deferred++] = p;
      }
      remaining = deferred;
    }
  }

  globalThis.CountyBorders = {create};
  if (typeof module !== 'undefined' && module.exports) module.exports = globalThis.CountyBorders;
})();
