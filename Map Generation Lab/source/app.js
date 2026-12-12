(() => {
  'use strict';
  const $ = id => document.getElementById(id);
  const M = CountyModel;
  const {width: W, height: H} = M;
  const keys = ['rivers', 'lakes', 'hills', 'ocean'];
  const stored = key => {
    try { return localStorage.getItem('pc.lab.'+key); } catch { return null; }
  };
  function store(key, value) {
    try { localStorage.setItem('pc.lab.'+key, value); return true; }
    catch { return false; }
  }
  const first = ['Juniper','Cedar','Willow','Copper','Pine','Sage','Laurel','Silver','Otter','Alder','Fox','Spruce','Aspen','Granite','Cottonwood','Fern'];
  const last = ['Basin','Haven','Coast','Hills','Reach','Valley','County','Sound'];
  const suffixes = {
    PL:['Prairie','Plains','Fields','Flats'], MT:['Range','Peaks','Heights','Ridge'],
    RH:['Hills','Downs','Uplands','Glen'], GL:['Lakes','Shores','Narrows','Haven'],
    RV:['Valley','Crossing','River','Bend'], AR:['Islands','Keys','Strait','Sound'],
    MX:['Basin','Reach','Falls','Haven']
  };
  function names({seed,type}) {
    const k = M.mix(Number(seed) + 1729);
    const ends = suffixes[type] || last;
    return {
      name: first[k%16] + ' ' + ends[M.mix(k+40)%ends.length],
      sea: first[M.mix(k+36)%16] + ' Bay',
      lake: 'Lake ' + first[M.mix(k+36)%16],
      summit: 'Mount ' + ['Whitney','Morrow','Hadley','Finch','Logan','Sterling','Baker','Wyatt'][M.mix(k+3)%8],
      valley: first[M.mix(k+18)%16] + ' Valley',
      forest: first[M.mix(k+5)%16] + ' Woods'
    };
  }

  function region(seed, type, counties = 8) {
    const defaults = M.parse(seed);
    return type ? {...defaults,type,counties} : defaults;
  }
  const randomType = seed => Object.keys(M.types)[M.mix(Number(seed)^0x41544c53)%8];
  let current = M.parse(stored('current')) || region('360183','CO');
  let randomMode = stored('random')==='yes' && current.type===randomType(current.seed);
  let showSoil = stored('fertility')==='yes';
  let showLines = stored('boundaries')===null ? !!current.type : stored('boundaries')==='yes';
  let pinned = null, layer = 'terrain', labels = true;
  const groups = ['current','reference'];
  const views = {};
  let bookmarks = [];
  try {
    bookmarks = JSON.parse(stored('saved') || '[]').filter(b => M.parse(b.code));
  } catch { /* Ignore malformed state from an older session. */ }
  let persistent = true, noticeTimer;
  function notify(message, duration = 3000) {
    clearTimeout(noticeTimer);
    $('notice').textContent = message;
    $('notice').hidden = false;
    noticeTimer = setTimeout(() => $('notice').hidden = true, duration);
  }

  // A Blob worker keeps the complete lab usable from a local file, without a server.
  function createEngine() {
    const cache = new Map();
    return ({code, layer}) => {
      const s = CountyModel.parse(code);
      const key = (s.type || 'PC1') + s.seed;
      if (!cache.has(key)) {
        if (cache.size === 2) cache.delete(cache.keys().next().value);
        const base = CountyModel.create(s.seed,s.type);
        base.places = CountyRender.locate(base);
        cache.set(key, {base});
      }
      const entry = cache.get(key);
      const {base} = entry;
      const count = s.counties || 8;
      if (entry.count !== count) {
        const original = CountyModel.generate(base, {...CountyModel.parse(s.seed),type:s.type});
        entry.borders = CountyBorders.create(base,original,count);
        entry.count = count;
      }
      const map = CountyModel.generate(base,s);
      const scores = CountySoil.create(base,map);
      const analysis = CountyOverlays.analyze(map,entry.borders,scores);
      const result = CountyRender.render(base,map,layer);
      return {...map,...result,...analysis,ids:entry.borders.ids,scores,places:base.places,code,layer};
    };
  }
  const script = $('engine').textContent + '\nconst run = (' + createEngine.toString() + ')();' +
    '\nonmessage = ({data}) => { const m=run(data); postMessage(m,[m.elevation.buffer,m.water.buffer,m.pixels.buffer,m.scores.buffer]); };';
  let worker, fallback, pending = false, timer;
  function switchToLocal() {
    if (worker) worker.terminate();
    worker = null;
    fallback = createEngine();
    pending = false;
    refresh();
  }
  try {
    const url = URL.createObjectURL(new Blob([script], {type:'text/javascript'}));
    worker = new Worker(url);
    URL.revokeObjectURL(url);
    worker.onmessage = ({data}) => receive(data);
    worker.onerror = switchToLocal;
  } catch { fallback = createEngine(); }

  const settings = id => id === 'current' ? current : pinned;
  function ready(id) {
    return !settings(id) || (views[id]?.code === M.format(settings(id)) && views[id].layer === layer);
  }
  function refresh() {
    const target = groups.find(id => !ready(id));
    $('export').disabled = $('save').disabled = !ready('current');
    $('compare').disabled = !pinned && !ready('current');
    $('stage').setAttribute('aria-busy',String(!!target));
    if (!target) {
      clearTimeout(timer);
      $('busy').hidden = true;
      return;
    }
    if (pending) return;  // The next pass always reads the most recent settings.
    pending = true;
    clearTimeout(timer);
    timer = setTimeout(() => $('busy').hidden = false, 220);
    const job = {code:M.format(settings(target)), layer};
    if (worker) worker.postMessage(job);
    else setTimeout(() => receive(fallback(job)), 0);
  }
  function receive(map) {
    pending = false;
    for (const id of groups) {
      if (!settings(id) || map.layer !== layer || map.code !== M.format(settings(id))) continue;
      display(id, map);
    }
    refresh();
  }
  function display(id, map) {
    views[id] = map;
    paint(id);
    if (id === 'current') summary(map);
    camera();
  }
  function paint(id) {
    const map = views[id];
    const canvas = $(id).querySelector('canvas');
    if (canvas.width!==W) {canvas.width = W; canvas.height = H;}
    const pixels = showSoil ? CountyOverlays.tint(map.pixels,map.scores) : map.pixels;
    canvas.getContext('2d').putImageData(new ImageData(pixels,W,H),0,0);
    const layers = [map.layer, showSoil && 'fertility', showLines && 'county boundaries'].filter(Boolean);
    canvas.setAttribute('aria-label', names(M.parse(map.code)).name + ' — ' + layers.join(', ') + ', ' + map.code);
    const svg = $(id).querySelector('.outlines');
    svg.style.display = showLines ? '' : 'none';
    svg.setAttribute('viewBox','0 0 '+W+' '+H);
    if (showLines) for (const path of svg.children) path.setAttribute('d',map.path);
    landmarks(id);
  }
  function summary(map) {
    $('stats').replaceChildren(); $('bar').replaceChildren();
    const colors = ['#89a966','#377b98','#66aeb5','#85c8d7'];
    const pct = x => (100*x/(W*H)).toFixed(1) + '%';
    ['Land','Ocean','Lakes','Rivers'].forEach((name,i) => {
      const part = document.createElement('div');
      part.style.cssText = 'background:'+colors[i]+';flex:'+map.counts[i];
      $('bar').append(part);
      const stat = document.createElement('div');
      stat.className = 'stat';
      stat.innerHTML = '<i style="background:'+colors[i]+'"></i>'+name+'<b>'+pct(map.counts[i])+'</b>';
      $('stats').append(stat);
    });
    $('peak').textContent = Math.round(map.elevation[map.peak]).toLocaleString('en-US')+' m';
    $('average').textContent = map.average+' / 100';
    $('legend').hidden = layer === 'terrain' && !showSoil;
    $('soil-key').hidden = !showSoil;
    $('view-key').hidden = layer === 'terrain' || showSoil;
    $('view-key').innerHTML = layer === 'elevation' ?
      '0 m <i class="gradient"></i> 2,550+ m' :
      '<i class="key" style="background:#65b36c"></i> Buildable '+(pinned?'':pct(map.buildable))+' &nbsp; <i class="key" style="background:#b9b097"></i> Other land';
  }

  // Place names belong to the seed and local geography. Never paint them into the heightmap.
  function landmarks(id) {
    const el = $(id).querySelector('.labels');
    el.replaceChildren();
    if (!labels || !views[id] || (layer !== 'terrain' && !showLines)) return;
    const map = views[id], words = names(M.parse(map.code));
    const places = showLines ? map.districts.filter(d=>d.land).map(d=>({...d,kind:'district'})) : map.places;
    for (const {x,y,kind,name} of places) {
      const span = document.createElement('span');
      span.textContent = name || words[kind];
      span.className = kind;
      span.dataset.x = x;
      span.dataset.y = y;
      el.append(span);
    }
  }

  function toggleOverlays() {
    $('fertility').setAttribute('aria-pressed',String(showSoil));
    $('boundaries').setAttribute('aria-pressed',String(showLines));
    $('names').disabled = layer !== 'terrain' && !showLines;
    $('county-info').hidden = true;
    for (const id of groups) if (views[id]) paint(id);
    if (views.current) summary(views.current);
    camera();
  }
  $('fertility').onclick = () => {
    showSoil = !showSoil; store('fertility',showSoil?'yes':'no'); toggleOverlays();
  };
  $('boundaries').onclick = () => {
    showLines = !showLines; store('boundaries',showLines?'yes':'no'); toggleOverlays();
    if (showLines) notify('Select land to inspect a county.');
  };
  const tips = {
    rivers:'Adjust how many tributaries feed the main rivers.',
    lakes:'Fill fewer or more of the existing basins.',
    hills:'Soften or steepen the hills and mountains.',
    ocean:'Move the coastline in or out around its original position.'
  };
  for (const key of keys) {
    const el = document.createElement('div');
    el.className = 'control '+key;
    el.title = tips[key];
    const name = key[0].toUpperCase()+key.slice(1);
    el.innerHTML = '<div class="row"><label for="'+key+'">'+icon(key)+name+'</label><output for="'+key+'"></output></div>'+
      '<input id="'+key+'" type="range" min="0" max="100" step="1">';
    $('sliders').append(el);
    $(key).oninput = () => change({...current, [key]:Number($(key).value)});
  }
  function updateSaved() {
    const exists = bookmarks.some(b => b.code === M.format(current));
    $('saved-count').textContent = bookmarks.length;
    $('saved-count').hidden = !bookmarks.length;
    $('save').classList.toggle('saved',exists);
    $('save').querySelector('span').textContent = exists ? 'Saved' : 'Save';
    $('save').title = exists ? 'View saved maps' : 'Save this exact seed and its settings';
  }
  function tag(id, s) {
    $(id).querySelector('strong').textContent = names(s).name;
    $(id).querySelector('span').textContent = M.format(s);
  }
  function change(s) {
    const fresh = current.seed !== s.seed || current.type !== s.type;
    current = s;
    $('name').textContent = names(s).name;
    $('type-name').textContent = (randomMode ? 'Random · ' : '') + (M.types[s.type] || 'Classic coast');
    $('type-preview').src = previews[s.type || 'CO'];
    const count = s.counties || 8;
    $('count').value = count;
    $('fewer').disabled = count<=4;
    $('more').disabled = count>=16;
    $('county-info').hidden = true;
    $('code').value = M.format(s);
    $('code').classList.toggle('long', $('code').value.length>29);
    $('code').setAttribute('aria-invalid','false');
    $('help-code').hidden = $('apply').hidden = true;
    $('copy').hidden = false;
    if (pinned) tag('right',current);
    for (const key of keys) {
      const el = $(key);
      el.value = s[key];
      el.style.setProperty('--fill', s[key]+'%');
      el.disabled = key==='ocean' && !M.hasOcean(s.type);
      el.parentElement.querySelector('output').textContent = el.disabled ? 'Inland' : s[key];
      el.parentElement.title = el.disabled ? 'This map type has no ocean.' : tips[key];
    }
    $('inspection').hidden = true;
    menu(false);
    updateSaved();
    store('current', M.format(s));
    store('random',randomMode?'yes':'no');
    if (fresh && !pinned) home(false);
    refresh();
  }
  function countyCount(step) {
    const counties = Math.min(16,Math.max(4,(current.counties || 8)+step));
    if (!showLines) {showLines=true;store('boundaries','yes');toggleOverlays();}
    change({...current,type:current.type||'CO',counties});
  }
  $('fewer').onclick = () => countyCount(-1);
  $('more').onclick = () => countyCount(1);
  for (const [type, title] of Object.entries({...M.types,RN:'Random'})) {
    const option = document.createElement('button');
    option.dataset.type = type;
    const random = type==='RN';
    option.innerHTML = (random ? '<span class="dice">'+icon('shuffle')+'</span>' : '<img alt="">')+
      '<span>'+title+'</span>';
    if (!random) option.querySelector('img').src = previews[type];
    option.onclick = () => {
      $('types').close();
      randomMode = random;
      const target = random ? randomType(current.seed) : type;
      change(target===current.type ? current : region(current.seed,target,current.counties));
    };
    $('choices').append(option);
  }
  $('map-type').onclick = () => {
    $('type-seed').textContent = current.seed;
    for (const el of $('choices').children)
      el.setAttribute('aria-pressed', String(randomMode ? el.dataset.type==='RN' : el.dataset.type===current.type));
    $('types').showModal();
  };
  $('new').onclick = () => {
    let seed;
    do {
      const n = crypto.getRandomValues(new Uint32Array(1))[0];
      seed = String(n%1000000).padStart(6,'0');
    } while (seed === current.seed);
    change(region(seed,randomMode ? randomType(seed) : current.type || 'CO',current.counties));
  };
  $('reset').onclick = () => change(region(current.seed,current.type,current.counties));
  $('code').onfocus = () => $('code').select();
  $('code').oninput = () => {
    $('apply').hidden = $('code').value === M.format(current);
    $('copy').hidden = !$('apply').hidden;
    $('help-code').hidden = true;
    $('code').setAttribute('aria-invalid','false');
  };
  $('code').onkeydown = e => {
    if (e.key === 'Escape') { change(current); $('code').blur(); }
  };
  $('code-form').onsubmit = e => {
    e.preventDefault();
    const text = $('code').value.trim();
    const short = /^\d{6}$/.test(text);
    const s = short ? region(text,randomMode ? randomType(text) : current.type,current.counties) : M.parse(text);
    if (!s) {
      $('code').setAttribute('aria-invalid','true');
      $('help-code').hidden = false;
      $('code').focus();
      return;
    }
    if (!short) randomMode = false;
    change(s);
    $('code').blur();
  };
  $('copy').onclick = async () => {
    try {
      await navigator.clipboard.writeText(M.format(current));
      notify('Map seed copied');
    } catch {
      $('code').focus(); $('code').select();
      notify('Press Ctrl+C to copy the selected map seed.');
    }
  };

  function persist() {
    persistent = store('saved', JSON.stringify(bookmarks));
    updateSaved();
  }
  $('save').onclick = () => {
    if (!ready('current')) return;
    const code = M.format(current);
    if (bookmarks.some(b => b.code === code)) return openSaved();
    const thumb = document.createElement('canvas');
    thumb.width = 160; thumb.height = 112;
    thumb.getContext('2d').drawImage($('current').querySelector('canvas'),0,0,160,112);
    bookmarks.unshift({code, image:thumb.toDataURL('image/jpeg',.78)});
    persist();
    notify(persistent ? 'Map saved in this browser' : 'Session only. Copy the full seed to keep this map.');
  };
  function openSaved() {
    $('storage').textContent = !persistent ? 'Browser storage unavailable. Copy each full code to keep it.' :
      bookmarks.length ? 'Saved in this browser. Select any map to load its exact settings.' : 'Use Save to keep a region and its settings in this browser.';
    $('list').replaceChildren();
    for (const b of bookmarks) {
      const s = M.parse(b.code);
      const row = document.createElement('div');
      row.className = 'saved-row';
      const name = names(s).name;
      row.innerHTML = '<button class="load"><img alt=""><span>'+name+'<small>'+M.format(s)+'</small></span></button>'+
        '<button class="plain remove" title="Remove from saved maps" aria-label="Remove '+name+'">'+icon('close')+'</button>';
      if (b.image?.startsWith('data:image/jpeg;base64,')) row.querySelector('img').src = b.image;
      row.querySelector('.load').onclick = () => { $('saved').close(); randomMode=false; change(s); };
      row.querySelector('.remove').onclick = () => {
        bookmarks = bookmarks.filter(item => item !== b);
        persist(); openSaved();
      };
      $('list').append(row);
    }
    if (!$('saved').open) $('saved').showModal();
  }
  $('library').onclick = openSaved;
  $('about').onclick = () => $('guide').showModal();
  document.querySelectorAll('dialog').forEach(dialog => {
    dialog.querySelector('.close').onclick = () => dialog.close();
    dialog.onclick = e => {
      const r = dialog.getBoundingClientRect();
      if (e.target === dialog && (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom)) dialog.close();
    };
  });

  // View navigation is display-only. Neither window size nor zoom enters generation.
  const viewport = $('viewport');
  let scale = 1, cx = W/2, cy = H/2, fitMode = false, zoom = 1;
  let left = 0, top = 0;
  function camera() {
    const w = viewport.clientWidth, h = viewport.clientHeight;
    if (!w || !h) return;
    const fit = Math.min(w/W,h/H), cover = Math.max(w/W,h/H);
    scale = (fitMode ? fit : Math.min(cover, fit*1.35)) * zoom;
    const bound = (n, max, radius) => radius*2 >= max ? max/2 : Math.min(max-radius,Math.max(radius,n));
    cx = bound(cx,W,w/scale/2); cy = bound(cy,H,h/scale/2);
    left = w/2-cx*scale;
    top = h/2-cy*scale;
    for (const id of groups) {
      if (!views[id]) continue;
      for (const plane of $(id).querySelectorAll('canvas,.outlines'))
        Object.assign(plane.style,{width:W*scale+'px',height:H*scale+'px',left:left+'px',top:top+'px'});
      const placed = [];
      for (const span of $(id).querySelectorAll('.labels span')) {
        let x = left+Number(span.dataset.x)*scale, y = top+Number(span.dataset.y)*scale;
        const topClearance = (w<720?126:96) + (pinned ? 66 : 0);
        const underLegend = (a,b) => !$('legend').hidden && Math.abs(a-w/2)<184 &&
          b > h-(window.innerWidth<=760?110:76);
        // Give edge counties space beneath floating tools, keeping the
        // adjusted label over its own dry land when the camera permits it.
        if (showLines && x>=0 && y>=0 && x<w && y<h) {
          const nx = Math.max(55, Math.min(w-55,x));
          const ny = Math.max(topClearance+3,Math.min(h-52,y));
          const map = views[id], index = Number(span.dataset.y)*W+Number(span.dataset.x);
          const candidates = [[nx,ny],[Math.min(w-119,nx),ny],[nx,ny+22],[nx,ny-42]];
          for (const [a,b] of candidates) {
            if (a<48 || a>w-48 || b<topClearance || b>h-47 || underLegend(a,b) || (a>w-100 && b>h-170)) continue;
            const col = Math.floor((a-left)/scale), row = Math.floor((b-top)/scale);
            const i = row*W+col;
            if (col<0 || col>=W || map.ids[i]!==map.ids[index] || map.water[i]) continue;
            x=a;y=b;break;
          }
        }
        span.hidden = x < 48 || x > w-48 || y < topClearance || y > h-47 || underLegend(x,y) ||
          (x > w-100 && y > h-170) || placed.some(([a,b]) => Math.abs(x-a)<118 && Math.abs(y-b)<34);
        if (!span.hidden) placed.push([x,y]);
        span.style.left = x+'px'; span.style.top = y+'px';
      }
    }
    const mi = [1,2,5,10,20,40].find(n => n*16*scale >= 58) || 40;
    $('scale').querySelector('span').textContent = mi+' mi';
    $('scale').querySelector('div').style.width = mi*16*scale+'px';
    $('out').disabled = fitMode && zoom <= 1;
    $('in').disabled = zoom >= 6;
    $('inspection').hidden = true;
  }
  function home(fit = true) {
    fitMode = fit; zoom = 1; cx = W/2; cy = H/2; camera();
  }
  function magnify(factor, x = viewport.clientWidth/2, y = viewport.clientHeight/2) {
    const px = (x-left)/scale, py = (y-top)/scale;
    if (zoom*factor < 1 && !fitMode) return home();
    zoom = Math.max(1, Math.min(6,zoom*factor));
    camera();
    cx += px - (x-left)/scale; cy += py - (y-top)/scale;
    camera();
  }
  new ResizeObserver(camera).observe(viewport);
  $('fit').onclick = () => home(!fitMode || zoom>1);
  $('in').onclick = () => magnify(1.3);
  $('out').onclick = () => magnify(1/1.3);
  viewport.onwheel = e => {
    e.preventDefault();
    const rect = viewport.getBoundingClientRect();
    magnify(e.deltaY < 0 ? 1.15 : 1/1.15, e.clientX-rect.left,e.clientY-rect.top);
  };
  viewport.onkeydown = e => {
    if (e.key === 'Home') home();
    else if (['+','='].includes(e.key)) magnify(1.3);
    else if (e.key === '-') magnify(1/1.3);
    else if (e.key === 'ArrowUp') cy -= 40/scale;
    else if (e.key === 'ArrowDown') cy += 40/scale;
    else if (e.key === 'ArrowLeft') cx -= 40/scale;
    else if (e.key === 'ArrowRight') cx += 40/scale;
    else return;
    camera(); e.preventDefault();
  };
  let drag;
  viewport.onpointerdown = e => {
    if (e.button !== 0) return;
    drag = {x:e.clientX,y:e.clientY,cx,cy};
    viewport.setPointerCapture(e.pointerId);
    viewport.classList.add('dragging');
  };
  viewport.onlostpointercapture = () => { drag = null; viewport.classList.remove('dragging'); };
  viewport.onpointerleave = () => $('inspection').hidden = true;
  function sample(e) {
    const r = viewport.getBoundingClientRect();
    const x = Math.floor((e.clientX-r.left-left)/scale), y = Math.floor((e.clientY-r.top-top)/scale);
    const id = pinned && (e.clientX-r.left)/r.width < $('split').value/100 ? 'reference' : 'current';
    const map = views[id];
    if (!ready(id) || !map || x<0 || x>=W || y<0 || y>=H) return null;
    const i = y*W+x;
    return {map,i,x,y,county:map.districts[map.ids[i]-1],id};
  }
  function inspectCounty(point) {
    const panel = $('county-info');
    $('inspection').hidden = true;
    $('notice').hidden = true;
    if (!point || point.map.water[point.i]) {panel.hidden=true;return;}
    const {map,county:d,i,id} = point;
    panel.querySelector('h3').textContent = d.name+' County'+(pinned?(id==='reference'?' · Left':' · Right'):'');
    $('county-facts').innerHTML = '<span>Dry land</span><b>'+d.area.toLocaleString('en-US')+' mi²</b>'+
      '<span>Mean fertility</span><b>'+d.mean+' / 100</b>'+
      '<span>Land scoring 70+</span><b>'+d.richPercent+'%</b>'+
      '<span>Fertility here</span><b>'+map.scores[i]+' / 100</b>';
    panel.hidden = false;
  }
  viewport.onpointerup = e => {
    if (drag && Math.abs(e.clientX-drag.x)+Math.abs(e.clientY-drag.y)<5 && (showLines || showSoil))
      inspectCounty(sample(e));
  };
  $('dismiss').onclick = () => $('county-info').hidden=true;
  viewport.onpointermove = e => {
    if (drag) {
      cx = drag.cx + (drag.x-e.clientX)/scale;
      cy = drag.cy + (drag.y-e.clientY)/scale;
      camera();
      return;
    }
    const point = sample(e);
    if (!point || !$('county-info').hidden) { $('inspection').hidden = true; return; }
    const {map,i,x,y,county} = point;
    const type = ['Land','Ocean','Lake','River'][map.water[i]];
    $('inspection').textContent = [
      showLines && !map.water[i] ? county.name+' County' : type,
      showSoil && !map.water[i] && 'Fertility '+map.scores[i]+'/100',
      Math.round(map.elevation[i]).toLocaleString('en-US')+' m'+(map.water[i]?' bed':''),
      !(showLines && showSoil) && (x/16).toFixed(1)+' mi E, '+((H-y)/16).toFixed(1)+' mi N'
    ].filter(Boolean).join('  ·  ');
    $('inspection').hidden = false;
  };
  $('names').onclick = () => {
    labels = !labels;
    $('names').setAttribute('aria-pressed',String(labels));
    for (const id of groups) if (settings(id)) landmarks(id);
    camera();
  };
  document.querySelectorAll('[data-layer]').forEach(el => el.onclick = () => {
    layer = el.dataset.layer;
    document.querySelectorAll('[data-layer]').forEach(item => item.setAttribute('aria-pressed',String(item === el)));
    $('names').disabled = layer !== 'terrain' && !showLines;
    refresh();
  });
  function compare() {
    $('county-info').hidden = true;
    pinned = pinned ? null : {...current};
    $('comparison').hidden = $('reference').hidden = !pinned;
    $('compare').setAttribute('aria-pressed',String(!!pinned));
    $('compare').querySelector('span').textContent = pinned ? 'Exit compare' : 'Compare';
    $('compare').title = pinned ? 'Exit compare' : 'Compare two maps';
    if (pinned) {
      display('reference',views.current);
      tag('left',pinned); tag('right',current);
      $('split').value = 50;
      $('split').oninput();
      notify('Left map pinned. Change the sliders or load another seed on the right.',4800);
    } else {
      delete views.reference;
      $('notice').hidden = true;
    }
    summary(views.current);
    camera(); refresh();
  }
  $('compare').onclick = compare;
  $('split').oninput = () => $('stage').style.setProperty('--split',$('split').value+'%');
  $('split').onpointerdown = e => {
    e.preventDefault();
    $('split').setPointerCapture(e.pointerId);
  };
  $('split').onpointermove = e => {
    if (!$('split').hasPointerCapture(e.pointerId)) return;
    const r = viewport.getBoundingClientRect();
    $('split').value = 100*(e.clientX-r.left)/r.width;
    $('split').oninput();
  };
  $('restore').onclick = () => {randomMode=false; change({...pinned});};

  function menu(open) {
    $('downloads').hidden = !open;
    $('export').setAttribute('aria-expanded',String(open));
  }
  $('export').onclick = () => menu($('downloads').hidden);
  document.addEventListener('click', e => { if (!e.target.closest('.exports')) menu(false); });
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || document.querySelector('dialog[open]')) return;
    if (!$('downloads').hidden) menu(false);
    else if (!$('county-info').hidden) $('county-info').hidden=true;
    else if (pinned && e.target !== $('code')) compare();
  });
  function mapImage(map,kind) {
    const canvas = document.createElement('canvas');
    canvas.width=W;canvas.height=H;
    const ctx = canvas.getContext('2d');
    if (kind==='picture') ctx.drawImage($('current').querySelector('canvas'),0,0);
    if (kind==='soil-image')
      ctx.putImageData(new ImageData(CountyOverlays.tint(map.pixels,map.scores,1),W,H),0,0);
    if (kind==='line-image' || (kind==='picture' && showLines)) {
      const lines = new Path2D(map.path);
      ctx.lineJoin = 'round';
      ctx.lineWidth=4; ctx.strokeStyle='#fffae9'; ctx.stroke(lines);
      ctx.setLineDash([10,5]);
      ctx.lineWidth=2.2; ctx.strokeStyle='#4d303c'; ctx.stroke(lines);
      ctx.font='bold 15px Georgia'; ctx.textAlign='center';
      ctx.fillStyle='#342631';ctx.lineWidth=4;ctx.strokeStyle='#fffbe8';
      ctx.setLineDash([]);
      if (labels || kind==='line-image') for (const d of map.districts) if (d.land) {
        ctx.strokeText(d.name+' County',d.x,d.y);ctx.fillText(d.name+' County',d.x,d.y);
      }
    }
    return new Promise(done=>canvas.toBlob(done,'image/png'));
  }
  async function download(kind) {
    menu(false);
    if (!ready('current')) return;
    const map = views.current;
    const a = document.createElement('a');
    const stem = map.code;
    let blob;
    try {
      if (['picture','soil-image','line-image'].includes(kind)) {
        const layers = map.layer+(showSoil?'-soil':'')+(showLines?'-counties':'');
        a.download = stem+'-'+(kind==='picture'?layers:kind==='soil-image'?'fertility':'boundaries')+'.png';
        blob = await mapImage(map,kind);
      } else if (kind==='county-table') {
        a.download = stem+'-counties.csv';
        const rows = map.districts.map(d => [d.id,d.name+' County',d.area,d.mean,d.richPercent].join(','));
        blob = new Blob([['ID,County,Land (sq mi),Mean fertility,Fertility 70+ (% of land)',...rows].join('\r\n')],{type:'text/csv'});
      } else if (kind === 'recipe') {
        a.download = stem+'.json';
        blob = new Blob([JSON.stringify({code:stem, ...current, width:W, height:H, metersPerSample:100.584},null,2)],{type:'application/json'});
      } else if (kind === 'height') {
        a.download = stem+'-height.png';
        blob = new Blob([await CountyExport.heightPng(map)],{type:'image/png'});
      } else {
        a.download = stem+'-height.raw';
        blob = new Blob([CountyExport.rawHeight(map)],{type:'application/octet-stream'});
      }
      a.href = URL.createObjectURL(blob);
      a.click();
      setTimeout(() => URL.revokeObjectURL(a.href),30000);
    } catch { notify('Export could not finish in this browser. Try the RAW heightmap or copy the seed.'); }
  }
  for (const key of ['picture','recipe','height','raw','soil-image','line-image','county-table']) $(key).onclick = () => download(key);
  toggleOverlays();
  change(current);
})();
